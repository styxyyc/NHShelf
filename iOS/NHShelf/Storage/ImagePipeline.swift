import Foundation
import CoreGraphics

/// A poster stays mounted when it moves from a preloaded slot to the
/// center. Let the pending load follow it without restarting a transfer.
struct ExploreCoverRequest: Sendable {
    private let demand = SharedPriority()
    private let ticket = UUID()

    init(visible: Bool) { setVisible(visible) }

    func setVisible(_ visible: Bool) {
        demand.register(ticket, priority: visible ? .thumbnail : .speculative)
    }

    func picture(_ source: Artwork, pixels: Int, in images: ImagePipeline) async throws -> CGImage {
        try await SharedPriority.$current.withValue(demand) {
            try await images.picture(source, pixels: pixels, intent: .artwork)
        }
    }
}

actor ImagePipeline {
    nonisolated let privacy = CachePrivacy()
    enum Intent: Sendable {
        case artwork, reader, prefetch, magnified, download

        var priority: Throttle.MediaPriority {
            switch self {
            case .reader, .magnified: .visible
            case .prefetch: .nearby
            case .artwork: .thumbnail
            case .download: .maintenance
            }
        }
    }
    struct Request: Hashable, Sendable {
        let artwork: Artwork
        let pixels: Int
        var key: NSString { "\(artwork)-\(pixels)" as NSString }
    }

    private let files: Paths
    private let api: any Catalog
    private let mounted: MountedBooks
    private let bitmapCache = NSCache<NSString, CGImage>()
    private nonisolated let readerCache = ReaderCache()
    private let raw = SharedLoads<Artwork, Data>()
    private let variants = SharedLoads<Request, CGImage>()
    private let mountedCovers = SharedLoads<Request, CGImage>()
    private let networkLimit = WorkLimit(5)
    private let thumbnailLimit = WorkLimit(2)
    private let browseLimit = WorkLimit(1)
    private let decodeLimit = WorkLimit(2)
    private var cachedAtlas: CGImage?
    private var storedPages = StoredPageReader()
    private var epoch = 0
    private var diskEpoch = 0
    private var bytesSinceTrim = 0
    private var cacheMB: Int
    private var maintenance: Task<Void, Never>?
    private var checkedDisk = false

    init(paths: Paths, catalog: any Catalog, cacheMB: Int = 384, mounted: MountedBooks = MountedBooks()) {
        files = paths
        self.mounted = mounted
        api = catalog
        self.cacheMB = min(2048, max(64, cacheMB))
        bitmapCache.totalCostLimit = 44 * 1024 * 1024
        bitmapCache.countLimit = 96
    }

    nonisolated func cachedPage(_ artwork: Artwork, pixels: Int, visible: Bool) -> CGImage? {
        readerCache.picture(Request(artwork: artwork, pixels: pixels), visible: visible)
    }

    nonisolated func prioritizePages(visible: [Request], neighbors: [Request]) {
        readerCache.prioritize(visible: visible, neighbors: neighbors)
    }

    /// Never fetch an extra file to fill a placeholder. During a resize reuse
    /// the old full-size bitmap, otherwise try the grid and filmstrip sizes.
    func preview(for page: ComicPage) -> CGImage? {
        if let old = readerCache.preview(of: page.image) { return old }
        for pixels in [384, 216] {
            let key = Request(artwork: page.thumbnail, pixels: pixels).key
            if let image = bitmapCache.object(forKey: key) { return image }
        }
        return nil
    }

    func picture(_ artwork: Artwork, pixels: Int, intent: Intent = .artwork) async throws -> CGImage {
        try Task.checkCancellation()
        let request = Request(artwork: artwork, pixels: pixels)
        let cachePage = intent == .reader || intent == .prefetch
        if intent != .artwork, let ready = readerCache.picture(request, visible: intent == .reader) { return ready }
        if case .bundled(let index) = artwork, index < 12 {
            let atlas = try cachedAtlas ?? files.samples.atlas()
            cachedAtlas = atlas
            let tile = try SampleArt.tile(index, atlas: atlas)
            if cachePage { readerCache.insert(tile, for: request, visible: intent == .reader) }
            return tile
        }
        if intent == .artwork, let existing = bitmapCache.object(forKey: request.key) { return existing }
        let token = epoch
        // A reader must not inherit the failure of a simultaneous local-only cover probe.
        let loads: SharedLoads<Request, CGImage>
        if intent == .artwork, case .mounted = artwork { loads = mountedCovers }
        else { loads = variants }
        let bitmap = try await loads.get(request, priority: intent.priority) { [self] in
            let data = try await original(artwork, intent: intent)
            try Task.checkCancellation()
            return try await decodeLimit.run { try PictureCodec.decode(data, pixels: pixels) }
        }
        try Task.checkCancellation()
        if token == epoch {
            if intent == .artwork {
                bitmapCache.setObject(bitmap, forKey: request.key, cost: bitmap.bytesPerRow * bitmap.height)
            } else if cachePage {
                readerCache.insert(bitmap, for: request, visible: intent == .reader)
            }
            // The tile owns its high-resolution zoom image only while enlarged.
            // It must not evict the normal-size pages needed on the next swipe.
        }
        return bitmap
    }

    /// Use the same disk cache and in-flight request as the displayed page.
    /// A page export must never include the UI or the reader's dimming layer.
    func original(_ artwork: Artwork, intent: Intent = .reader) async throws -> Data {
        if intent == .artwork, case .mounted(let source, let number) = artwork {
            return try await mounted.data(source, number: number, allowDownload: false)
        }
        let token = diskEpoch
        let permission = privacy.ticket
        let fullPage: Bool = if case .remote(_, false) = artwork { true } else { false }
        // Only full pages already on the wire may finish after a fast swipe.
        // An abandoned page still waiting for I/O or pacing drops immediately.
        return try await raw.get(artwork, priority: intent.priority, keepAfterStart: fullPage ? .milliseconds(1500) : nil) { willSend in
            try await self.data(artwork, epoch: token, permission: permission, intent: intent, willSend: willSend)
        }
    }

    private func data(_ image: Artwork, epoch: Int, permission: Int?, intent: Intent, willSend: LoadStart) async throws -> Data {
        try Task.checkCancellation()
        switch image {
        case .bundled(let tile): return try files.samples.data(tile)
        case .stored(let id, let number):
            return try storedPages.read(files.book(id),number: number)
        case .mounted(let source, let number):
            return try await mounted.data(source, number: number, allowDownload: intent != .artwork)
        case .remote(let path, let isThumb):
            if !checkedDisk { scheduleTrim() }
            let file = files.images.appendingPathComponent((path + (isThumb ? ".thumb" : "")).cacheID)
            if let existing = try? Data(contentsOf: file, options: .mappedIfSafe),
               (try? PictureCodec.info(existing)) != nil {
                // Evict by recent use, not by the date the file was downloaded.
                let modified = try? file.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate
                if privacy.permits(permission), (modified ?? .distantPast).timeIntervalSinceNow < -90 {
                    try? FileManager.default.setAttributes([.modificationDate: Date()], ofItemAtPath: file.path)
                }
                return existing
            }
            // Read disk before acquiring a transfer slot. Even when all five
            // transfers are busy, a previously read page can decode at once.
            let bytes: Data
            if isThumb {
                // Visible cells debounce fast flings. The browsing window already
                // debounced its queue once, so don't add 95 ms to every item.
                if Throttle.demand != .speculative {
                    let offscreen = SharedPriority.current?.level() == Throttle.MediaPriority.speculative.rawValue
                    try await Task.sleep(for: .milliseconds(offscreen ? 145 : 95))
                }
                bytes = try await thumbnailLimit.run { [networkLimit, api] in
                    try await networkLimit.run(priority: Throttle.demand ?? .thumbnail) {
                        try await api.image(path, priority: .thumbnail, willSend: willSend)
                    }
                }
            } else {
                let priority: Throttle.MediaPriority = intent == .download ? .maintenance : (intent == .prefetch ? .nearby : .visible)
                bytes = try await networkLimit.run(priority: Throttle.demand ?? priority) { [api] in
                    try await api.image(path, priority: priority, willSend: willSend)
                }
            }
            try Task.checkCancellation()
            _ = try PictureCodec.info(bytes)
            if epoch == diskEpoch && privacy.permits(permission) {
                try? bytes.write(to: file, options: .atomic)
                bytesSinceTrim += bytes.count
                if bytesSinceTrim >= trimInterval { scheduleTrim() }
            }
            return bytes
        }
    }

    func setCacheLimit(megabytes: Int) {
        let next = min(2048, max(64, megabytes))
        guard cacheMB != next else { return }
        cacheMB = next
        cancelTrim()
        scheduleTrim()
    }

    private var trimInterval: Int { min(12, cacheMB / 8) * 1_048_576 }

    private func cancelTrim() {
        maintenance?.cancel()
        maintenance = nil
    }

    /// Directory enumeration and sorting can take longer than a page turn.
    /// Only serialize the short recheck and delete operations with cache writes.
    private func scheduleTrim() {
        guard maintenance == nil else { return }
        checkedDisk = true
        bytesSinceTrim = 0
        let folder = files.images
        let limit = cacheMB * 1_048_576
        maintenance = Task(priority: .background) { [weak self] in
            let stale = await CacheFile.evictions(in: folder, limit: limit)
            await self?.applyTrim(stale)
        }
    }

    private func applyTrim(_ stale: [CacheFile]) async {
        for (index, file) in stale.enumerated() {
            if index.isMultiple(of: 8) { await Task.yield() }
            guard !Task.isCancelled else { return }
            file.removeIfUnchanged(in: files.images)
        }
        guard !Task.isCancelled else { return }
        maintenance = nil
        if bytesSinceTrim >= trimInterval { scheduleTrim() }
    }

    func cachedCover(_ source: Artwork, pixels: Int) -> CGImage? {
        bitmapCache.object(forKey: Request(artwork: source, pixels: pixels).key)
    }

    func prefetch(_ artwork: [Artwork], pixels: Int) async {
        for item in artwork {
            if Task.isCancelled { return }
            guard case .remote(_, true) = item, cachedCover(item, pixels: pixels) == nil else { continue }
            try? await Throttle.$demand.withValue(.speculative) {
                try await browseLimit.run(priority: .speculative) { [self] in
                    _ = try await picture(item, pixels: pixels)
                }
            }
        }
    }

    func releaseCovers(_ artwork: Set<Artwork>, pixels: Int) {
        for image in artwork {
            bitmapCache.removeObject(forKey: Request(artwork: image, pixels: pixels).key)
        }
    }

    func memoryWarning() {
        epoch += 1
        cachedAtlas = nil
        storedPages = StoredPageReader()
        bitmapCache.removeAllObjects()
        readerCache.clear()
    }

    func stop() async {
        epoch += 1
        diskEpoch += 1
        cancelTrim()
        await raw.cancelAll()
        await variants.cancelAll()
        await mountedCovers.cancelAll()
        memoryWarning()
    }

    func clear() throws {
        diskEpoch += 1
        cancelTrim()
        bytesSinceTrim = 0
        memoryWarning()
        let fm = FileManager.default
        if fm.fileExists(atPath: files.images.path) { try fm.removeItem(at: files.images) }
        try fm.createDirectory(at: files.images, withIntermediateDirectories: true)
    }
}

struct CacheFile: Sendable {
    let name: String
    let modified: Date
    let bytes: Int

    @concurrent static func evictions(in directory: URL, limit: Int) async -> [CacheFile] {
        let keys: Set<URLResourceKey> = [.contentModificationDateKey, .fileSizeKey, .isRegularFileKey, .isSymbolicLinkKey]
        guard let entries = try? FileManager.default.contentsOfDirectory(at: directory,
             includingPropertiesForKeys: Array(keys), options: [.skipsHiddenFiles]) else { return [] }
        var items = [CacheFile]()
        var total = 0
        for url in entries {
            if Task.isCancelled { return [] }
            guard let info = try? url.resourceValues(forKeys: keys), info.isRegularFile == true,
                  info.isSymbolicLink != true, let size = info.fileSize, let date = info.contentModificationDate else { continue }
            total += size
            items.append(CacheFile(name: url.lastPathComponent, modified: date, bytes: size))
        }
        guard total > limit, !Task.isCancelled else { return [] }
        items.sort { $0.modified < $1.modified }
        var count = 0
        for file in items {
            guard total > limit else { break }
            total -= file.bytes
            count += 1
        }
        return Array(items.prefix(count))
    }

    func removeIfUnchanged(in directory: URL) {
        let url = directory.appendingPathComponent(name)
        guard let info = try? url.resourceValues(forKeys: [.contentModificationDateKey, .fileSizeKey]),
              info.fileSize == bytes, info.contentModificationDate == modified else { return }
        try? FileManager.default.removeItem(at: url)
    }
}
