import Foundation
import CoreGraphics
#if os(iOS)
import SwiftUI
import UIKit
#endif
#if canImport(NHShelf)
@testable import NHShelf
#endif

/// All requests stay inside this process. Use the real catalog, throttle,
/// disk store, resize pipeline and reader cache, including the CDN lookup.
private actor PageHTTP: HTTPClient {
    let data: Data
    private(set) var hits = [Int: Int]()
    private(set) var sent = [Int]()
    private var blocked = Set<Int>()
    func block(_ pages: Set<Int>) { blocked = pages }
    init(data: Data) { self.data = data }
    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        guard let url = request.url else { throw ShelfError.invalidURL }
        if url.path.hasSuffix("/cdn") {
            return Data(#"{"image_servers":["https://i4.nhentai.net"],"thumb_servers":["https://t2.nhentai.net"]}"#.utf8)
        }
        guard let n = Int(url.deletingPathExtension().lastPathComponent) else { throw ShelfError.invalidURL }
        hits[n, default: 0] += 1
        sent.append(n)
        while blocked.contains(n) { try await Task.sleep(for: .milliseconds(10)) }
        try await Task.sleep(for: .milliseconds(110))
        return data
    }
}

extension Checks {
    @MainActor static func pageCache() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = PageHTTP(data: try SampleArt.bundled.data(2))
        let api = SiteCatalog(http: http)
        let pipeline = ImagePipeline(paths: paths, catalog: api)
        let pages = (1...12).map { i in
            let image = Artwork.remote(path: "galleries/45/\(i).png", thumbnail: false)
            return ComicPage(number: i, width: 800, height: 1200, image: image, thumbnail: image)
        }
        let card = Card(id: .site(45), title: "缓存测试", cover: .bundled(2), pageCount: pages.count)
        let book = Book(card: card, pages: pages)
        let warmup = PageWarmup()
        let pixels = 1536
        let noPreview = await pipeline.preview(for: pages[4])
        try check(noPreview == nil, "a missing preview stays local")
        try check(await http.hits.isEmpty, "placeholder never triggers a fetch")
        func update(_ visible: ClosedRange<Int>, _ n: Int) {
            warmup.update(book: book, visible: visible, distance: n, pixels: pixels, images: pipeline)
        }
        func finish(_ phase: String) async throws {
            let start = ContinuousClock.now
            let deadline = start.advanced(by: .seconds(8))
            while !warmup.idle, ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(10)) }
            let hits = await http.hits
            let elapsed = start.duration(to: .now)
            print("合成书源 \(phase) 等待解码 \(elapsed) · 累计请求页码 \(hits.keys.sorted())")
            try check(warmup.idle, "prefetch queue drains in \(phase), elapsed \(elapsed) hits \(hits)")
        }
        try check(ReadingWindow(visible: 5...6, count: 12, distance: 3).neighbors(forward: true) ==
                  [7,4,8,3,9,2], "pairs use physical pages and fetch nearest first")
        try check(ReadingWindow(visible: 2...4, count: 12, distance: 2).neighbors(forward: false) ==
                  [1,5,6], "look behind the entire visible strip, clamp at the start")
        try check(ReadingWindow(visible: 12...12, count: 12, distance: 1).neighbors(forward: true) == [11], "end of book")
        let pair = ReadingWindow(visible: 5...6, count: 12, distance: 2)
        try check(pair.freeSlots(active: [5, 6]) == 2, "visible pages do not occupy neighbor slots")
        try check(pair.freeSlots(active: [4, 7]) == 0, "two current neighbors are enough for default preloading")
        try check(pair.freeSlots(active: [2, 7]) == 1 && pair.freeSlots(active: [4, 9]) == 1,
                  "a held page cannot stall the next neighbor in either direction")
        try check(pair.freeSlots(active: [2, 7, 8]) == 0, "at most three speculative tasks")
        try check(ReadingWindow(visible: 5...5, count: 12, distance: 3).freeSlots(active: [4, 6]) == 1,
                  "a three-page setting can pipeline the next page before the first two finish")
        try check(ReadingWindow(visible: 5...5, count: 12, distance: 1).freeSlots(active: [3, 4]) == 0,
                  "one-page preloading keeps its original bound")
        try check(ReadingWindow(visible: 5...5, count: 12, distance: 0).freeSlots(active: []) == 0, "no work when off")
        update(5...5, 0)
        try check(warmup.idle, "disabled means no speculation")
        let first = try await pipeline.picture(pages[4].image, pixels: pixels, intent: .reader)
        try check(await pipeline.preview(for: pages[4]) === first, "reuse the previous size during a resize")
        for distance in 1...3 {
            update(5...5, distance)
            try await finish("前后各 \(distance) 页")
            let wanted = Set((5 - distance)...(5 + distance))
            let hits = await http.hits
            try check(Set(hits.keys) == wanted && hits.values.allSatisfy { $0 == 1 }, "exact prefetch radius \(distance)")
            try check(wanted.allSatisfy { pipeline.cachedPage(pages[$0 - 1].image, pixels: pixels, visible: false) != nil },
                      "decode before the page is exposed")
        }
        for number in [6,7,8,7,6,5] {
            update(number...number, 3)
            _ = try await pipeline.picture(pages[number - 1].image, pixels: pixels, intent: .reader)
        }
        try await finish("5→8→5")
        let seen = await http.hits
        try check(seen.values.allSatisfy { $0 == 1 }, "no repeated page requests when reversing quickly")
        try check(pipeline.cachedPage(pages[4].image, pixels: pixels, visible: true) === first, "return reuses exact decoded image")
        let budget = ReaderCache(byteLimit: first.bytesPerRow * first.height * 2, countLimit: 4)
        let requests = pages.map { ImagePipeline.Request(artwork: $0.image, pixels: pixels) }
        for i in 0...2 { budget.insert(first, for: requests[i], visible: i == 0) }
        try check(budget.picture(requests[0], visible: false) != nil && budget.picture(requests[1], visible: false) == nil &&
                  budget.picture(requests[2], visible: false) != nil, "protect viewed image and enforce decoded byte budget")
        budget.prioritize(visible: [requests[0]], neighbors: [requests[3], requests[2]])
        budget.insert(first, for: requests[3], visible: false)
        budget.insert(first, for: requests[9], visible: false)
        try check(budget.picture(requests[0], visible: false) != nil && budget.picture(requests[3], visible: false) != nil,
                  "reserve space for nearest future page even on a two-bitmap budget")
        warmup.stop()
        await pipeline.memoryWarning()
        try check(pipeline.cachedPage(pages[4].image, pixels: pixels, visible: false) == nil, "memory pressure releases bitmaps")
        let thumbnail = try await pipeline.picture(pages[4].thumbnail, pixels: 216)
        try check(await pipeline.preview(for: pages[4]) === thumbnail, "filmstrip can provide a temporary image")
        _ = try await pipeline.picture(pages[4].image, pixels: pixels, intent: .reader)
        try check(await http.hits[5] == 1, "disk survives memory pressure")
        let usage = try await paths.storageUsage()
        try check(usage.cache > 0 && usage.localBooks == 0, "storage distinguishes caches from local books")
        let canceled = Task { try await pipeline.picture(pages[11].image, pixels: pixels, intent: .reader) }
        let deadline = ContinuousClock.now.advanced(by: .seconds(5))
        while await http.hits[12] == nil && ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(5))
        }
        canceled.cancel()
        _ = await canceled.result
        try await Task.sleep(for: .milliseconds(25))
        _ = try await pipeline.picture(pages[11].image, pixels: pixels, intent: .reader)
        try check(await http.hits[12] == 1, "a view leaving and immediately returning rejoins a running request")
        try await pipeline.clear()
        try check(try await paths.storageUsage().cache == 0, "cache purge covers disk")
        try check(pipeline.cachedPage(pages[11].image, pixels: pixels, visible: false) == nil, "cache purge covers decoded pages")
        await pipeline.stop()
        try await diskEvictions(at: paths.images)
        try await activeTurn(book, paths: paths)
        print("合成在线漫画 / 前后各 1、2、3 页准确预载 · 5→8→5 复用同一位图 · 回翻、内存回收后均无重复请求")
    }

    /// Exercise the distinction between a transfer on the wire and a page
    /// that was only queued. Don't pay for an extra GET in either case.
    @MainActor static func slowPages() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = PageHTTP(data: try SampleArt.bundled.data(1))
        let pipeline = ImagePipeline(paths: paths, catalog: SiteCatalog(http: http))
        func image(_ n: Int) -> Artwork { .remote(path: "galleries/71/\(n).png", thumbnail: false) }
        func load(_ n: Int) -> Task<Data, Error> {
            Task { try await pipeline.original(image(n)) }
        }
        func waitForHits(_ pages: Set<Int>) async throws {
            let deadline = ContinuousClock.now.advanced(by: .seconds(6))
            while !pages.isSubset(of: await http.hits.keys), ContinuousClock.now < deadline {
                try await Task.sleep(for: .milliseconds(10))
            }
            try check(pages.isSubset(of: await http.hits.keys), "test transfers must start")
        }
        // Hold all five transfer slots until after the user has moved on.
        let expected = try await pipeline.original(image(8))
        await http.block(Set(1...5))
        let requests = (1...5).map(load)
        try await waitForHits(Set(1...5))
        var fromDisk: Data?
        let cached = Task { @MainActor in fromDisk = try? await pipeline.original(image(8)) }
        let deadline = ContinuousClock.now.advanced(by: .seconds(4))
        while fromDisk == nil && ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(10)) }
        guard fromDisk == expected else {
            cached.cancel()
            await http.block([])
            await pipeline.stop()
            try check(false, "disk hit must bypass a saturated network queue")
            return
        }
        requests[0].cancel()
        _ = await requests[0].result
        await pipeline.memoryWarning()
        try await Task.sleep(for: .milliseconds(720))
        let returning = load(1)
        let skipped = load(6)
        try await Task.sleep(for: .milliseconds(65))
        skipped.cancel()
        _ = await skipped.result
        // A single released slot should deliver the joined page, its
        // neighbor, a cover, and only then an unrelated background transfer.
        let download = Task {
            try await Throttle.$demand.withValue(.maintenance) {
                try await pipeline.original(image(9), intent: .download)
            }
        }
        let idleDownload = Task { try await pipeline.original(image(12), intent: .download) }
        let cover = Task {
            try await pipeline.picture(.remote(path:"galleries/71/10.png", thumbnail: true),
                                       pixels: 216, intent: .artwork)
        }
        let neighbor = Task { try await pipeline.picture(image(11), pixels: 512, intent: .prefetch) }
        try await Task.sleep(for: .milliseconds(170))
        let reader = Task { try await pipeline.picture(image(9), pixels: 512, intent: .reader) }
        try await Task.sleep(for: .milliseconds(55))
        await http.block(Set(2...5))
        do { try await waitForHits([9,10,11,12]) }
        catch { await http.block([]); await pipeline.stop(); throw error }
        await http.block([])
        _ = try await reader.value
        _ = try await cover.value
        _ = try await neighbor.value
        try check(try await download.value == expected, "joined reader reuses the download's bytes")
        _ = try await idleDownload.value
        let sent = await http.sent.filter { $0 >= 9 }
        try check(sent == [9,11,10,12], "merged visible, nearby, cover, background. Got \(sent)")
        print("合成慢网 · 五槽占满后放开一个 · 发送顺序 \(sent) · 书页 9 与下载共用原图")
        _ = try await returning.value
        for request in requests.dropFirst() { _ = try await request.value }
        for n in 1...5 { _ = try await pipeline.original(image(n)) }
        let hits = await http.hits
        try check(Set(hits.keys) == Set(1...5).union(8...12) && hits.values.allSatisfy { $0 == 1 },
                  "rejoin slow request, never send abandoned queue entry, retain disk cache under memory pressure \(hits)")

        // Explicit cache clearing, unlike a memory warning, invalidates old writers.
        await http.block([7])
        let delayed = load(7)
        try await waitForHits([7])
        try await pipeline.clear()
        await http.block([])
        _ = try await delayed.value
        try check(try await paths.storageUsage().cache == 0, "late network result must not undo clear")
        await pipeline.stop()
    }

    @MainActor private static func activeTurn(_ book: Book, paths: Paths) async throws {
        let http = PageHTTP(data: try SampleArt.bundled.data(1))
        let pipeline = ImagePipeline(paths: paths, catalog: SiteCatalog(http: http))
        let warmup = PageWarmup()
        let pixels = 1536
        _ = try await pipeline.picture(book.pages[4].image, pixels: pixels, intent: .reader)
        await http.block([4, 6])
        warmup.update(book: book, visible: 5...5, distance: 1, pixels: pixels, images: pipeline)
        let deadline = ContinuousClock.now.advanced(by: .seconds(6))
        while await http.hits.count < 3, ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(15))
        }
        // A swipe to 6 should let 7 start even while 4 and 6 are still in flight.
        warmup.update(book: book, visible: 6...6, distance: 1, pixels: pixels, images: pipeline)
        let visible = Task { try await pipeline.picture(book.pages[5].image, pixels: pixels, intent: .reader) }
        while await http.hits[7] == nil, ContinuousClock.now < deadline {
            try await Task.sleep(for: .milliseconds(15))
        }
        let hits = await http.hits
        await http.block([])
        _ = try await visible.value
        warmup.stop()
        await pipeline.stop()
        try check(hits[4] == 1 && hits[6] == 1 && hits[7] == 1, "in-flight page becomes visible without blocking the next page")
    }

    private static func diskEvictions(at root: URL) async throws {
        let fm = FileManager.default
        let files = (1...3).map { root.appendingPathComponent("test-\($0)") }
        for (index, url) in files.enumerated() {
            try Data(repeating: 0x11, count: 128).write(to: url)
            try fm.setAttributes([.modificationDate: Date(timeIntervalSince1970: Double(100 + index))], ofItemAtPath: url.path)
        }
        let stale = await CacheFile.evictions(in: root, limit: 128)
        try check(stale.map(\.name) == ["test-1", "test-2"], "disk eviction is oldest first")
        try fm.setAttributes([.modificationDate: Date()], ofItemAtPath: files[0].path)
        for file in stale { file.removeIfUnchanged(in: root) }
        try check(fm.fileExists(atPath: files[0].path) && !fm.fileExists(atPath: files[1].path) &&
                  fm.fileExists(atPath: files[2].path), "concurrent re-read protects file during background trimming")
    }

    @concurrent private static func oversizedPage() async throws -> Data {
        let w = 2400, h = 3584
        guard let context = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8,
                                      bytesPerRow: 4 * w, space: CGColorSpaceCreateDeviceRGB(),
                                      bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else {
            throw ShelfError.invalidImage
        }
        context.setFillColor(red: 0.7, green: 0.2, blue: 0.3, alpha: 1)
        context.fill(CGRect(x: 0, y: 0, width: w, height: h))
        guard let sample = context.makeImage() else { throw ShelfError.invalidImage }
        return try PictureCodec.png(sample)
    }

    /// Eight full-resolution images of this size require over 260 MiB. Exercise
    /// both ends of a spread and verify zoom doesn't displace the fitted pages.
    @MainActor static func largePages() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = PageHTTP(data: try await oversizedPage())
        let pipeline = ImagePipeline(paths: paths, catalog: SiteCatalog(http: http))
        let pages = (1...8).map { n in
            let image = Artwork.remote(path: "galleries/411/\(n).png", thumbnail: false)
            return ComicPage(number: n, width: 2400, height: 3584, image: image, thumbnail: image)
        }
        let book = Book(card: Card(id: .site(411), title: "大图缓存", cover: .bundled(0), pageCount: 8), pages: pages)
        let limit = ReaderSizing.pixelBudget(width: 440, height: 956, scale: 3)
        let fitted = ReaderSizing.fittedPixels(for: pages[3], limit: limit)
        let tablet = ReaderSizing.pixelBudget(width: 820, height: 1180, scale: 2)
        try check(fitted < limit && fitted >= 2360 && fitted == ReaderSizing.fittedPixels(for: pages[3], limit: tablet),
                  "portrait artwork fits both screens at native resolution")
        let warmup = PageWarmup()
        defer { warmup.stop() }
        for page in pages[3...4] { _ = try await pipeline.picture(page.image, pixels: fitted, intent: .reader) }
        warmup.update(book: book, visible: 4...5, distance: 3, pixels: limit, images: pipeline)
        let deadline = ContinuousClock.now.advanced(by: .seconds(10))
        while !warmup.idle, ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(20)) }
        func cached() -> [CGImage] {
            pages.compactMap { pipeline.cachedPage($0.image, pixels: fitted, visible: false) }
        }
        let ready = cached()
        try check(ready.count == 8, "both visible pages and all six neighbors remain decoded")
        let cost = ready.reduce(0) { $0 + $1.bytesPerRow * $1.height }
        try check(cost <= 168 * 1_048_576, "large-page memory budget")
        #if os(iOS)
        let tile = ReaderTile(page: pages[3], images: pipeline, pixels: limit)
        defer { tile.stop() }
        tile.frame = CGRect(x: 0, y: 0, width: 440, height: 657)
        tile.layoutIfNeeded()
        let imageView = tile.subviews.compactMap { $0 as? UIImageView }.first
        try check(imageView?.image?.cgImage === ready[3], "turning a page shows the cached image immediately")
        tile.setVisibleScale(3)
        let end = ContinuousClock.now.advanced(by: .seconds(6))
        while imageView?.image?.cgImage?.height != limit, ContinuousClock.now < end {
            try await Task.sleep(for: .milliseconds(15))
        }
        try check(imageView?.image?.cgImage?.height == limit, "zoom upgrades to full detail")
        tile.setVisibleScale(1)
        try check(imageView?.image?.cgImage === ready[3], "zoom out releases the high detail image")
        #else
        let detail = try await pipeline.picture(pages[3].image, pixels: limit, intent: .magnified)
        try check(detail.height == limit, "zoom upgrades to full detail")
        #endif
        try check(zip(ready, cached()).allSatisfy { $0 === $1 } && cached().count == 8, "zoom keeps all cached neighbors")
        let hits = await http.hits
        try check(hits.count == 8 && hits.values.allSatisfy { $0 == 1 }, "no network round trip on zoom")
        print("合成大图 2400×3584 · 双页与前后各 3 页共 \(cost / 1_048_576) MiB · 放大后无重复请求")
        await pipeline.stop()
    }

    #if os(iOS)
    /// Exercise the UIKit viewports too. A correct scheduler alone doesn't
    /// guarantee that the view feeds it the true set of visible pages.
    @MainActor static func viewports() async throws {
        let pages = (1...12).map { n in
            let image = Artwork.remote(path: "galleries/43/\(n).png", thumbnail: false)
            return ComicPage(number: n, width: 800, height: 1200, image: image, thumbnail: image)
        }
        let card = Card(id: .site(43), title: "预载", cover: .bundled(0), pageCount: pages.count)
        let book = Book(card: card, pages: pages)
        let pixels = 1600
        let cases = [
            ("single", 1, 5...7, CGSize(width: 440, height: 956)),
            ("rtl", 2, 4...9, CGSize(width: 1180, height: 820)),
            ("strip", 3, 3...9, CGSize(width: 820, height: 1180))
        ]
        for (mode, distance, expected, size) in cases {
            let frame = CGRect(origin: .zero, size: size)
            let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            defer { try? FileManager.default.removeItem(at: root) }
            let paths = Paths(profile: .guest, sandbox: root)
            try paths.prepare()
            let http = PageHTTP(data: try SampleArt.bundled.data(1))
            let pipeline = ImagePipeline(paths: paths, catalog: SiteCatalog(http: http))
            let strip = StripScroller(frame: frame)
            let paged = PageScroller(frame: frame)
            defer { strip.discard(); paged.discard() }
            if mode == "strip" {
                strip.configure(StripSurface(book: book, images: pipeline, pixels: pixels, current: .constant(6),
                                             tap: { _, _ in }, preloadDistance: distance))
                strip.layoutIfNeeded()
            } else {
                let plan = PagePlan(pages: pages, paired: mode == "rtl", order: mode == "rtl" ? .backward : .forward)
                paged.configure(PagedSurface(book: book, plan: plan, images: pipeline, pixels: pixels, fitWidth: false,
                                             current: .constant(6), tap: { _, _ in }, preloadDistance: distance))
                paged.layoutIfNeeded()
            }
            let deadline = ContinuousClock.now.advanced(by: .seconds(10))
            func ready() -> Bool {
                expected.allSatisfy { pipeline.cachedPage(pages[$0 - 1].image, pixels: pixels, visible: false) != nil }
            }
            while !ready(), ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(15)) }
            let hits = await http.hits
            try check(ready() && Set(hits.keys) == Set(expected) && hits.values.allSatisfy { $0 == 1 },
                      "\(mode) viewport should decode \(expected), got \(hits)")
            await pipeline.stop()
        }
    }
    #endif
}

extension Checks {
    // Two occupied thumbnail slots. The outgoing card was enqueued first.
    // Drag to the other one and back before letting a single slot go.
    @MainActor private static func exploringCovers() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = PageHTTP(data: try SampleArt.bundled.data(2))
        let images = ImagePipeline(paths: paths, catalog: SiteCatalog(http: http))
        func load(_ n: Int, _ request: ExploreCoverRequest? = nil) -> Task<Void, Error> {
            let artwork = Artwork.remote(path: "galleries/71/\(n).png", thumbnail: true)
            return Task {
                if let request { _ = try await request.picture(artwork, pixels: 1100, in: images) }
                else { _ = try await images.picture(artwork, pixels: 1100) }
            }
        }
        await http.block([91,92])
        let occupied = [load(91),load(92)]
        do {
            let deadline = ContinuousClock.now.advanced(by: .seconds(5))
            while await http.hits.count < 2 && ContinuousClock.now < deadline {
                try await Task.sleep(for: .milliseconds(10))
            }
            try check(await http.hits.count == 2, "two thumbnails occupy the slots")
            let a = ExploreCoverRequest(visible: true)
            let b = ExploreCoverRequest(visible: false)
            let first = load(93,a)
            try await Task.sleep(for: .milliseconds(190))
            let next = load(94,b)
            try await Task.sleep(for: .milliseconds(190))
            for visible in [true, false, true] {
                a.setVisible(!visible)
                b.setVisible(visible)
            }
            try check(await http.hits.count == 2, "speculation stays behind the transfer bound")
            await http.block([92])
            try await next.value
            try await first.value
            await http.block([])
            for task in occupied { try await task.value }
            let seen = await http.sent.filter { $0 > 92 }
            try check(seen == [94,93], "current cover must overtake the outgoing one: \(seen)")
            a.setVisible(true)
            try await load(93,a).value
            try check(await http.hits == [91:1,92:1,93:1,94:1], "reversal must not fetch a cover twice")
        } catch {
            await http.block([])
            await images.stop()
            throw error
        }
        await images.stop()
    }

    @MainActor static func discoveryCovers() async throws {
        try await exploringCovers()
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = PageHTTP(data: try SampleArt.bundled.data(2))
        let store = ShelfStore(profile: .guest, service: SiteCatalog(http: http), disk: DiskShelf(paths: paths), library: Library())
        let cards = (1...24).map { i in
            Card(id: .site(i), title: "作品 \(i)", cover: .remote(path: "galleries/45/\(i).png", thumbnail: true), pageCount: 2)
        }
        let results = Results()
        results.cards = cards
        results.page = 1
        results.pages = 2
        _ = try await store.images.picture(cards[0].cover, pixels: 640)
        try check(!results.shouldLoadMore(at: 0, auto: true) && results.shouldLoadMore(at: 15, auto: true) &&
                  !results.shouldLoadMore(at: 15, auto: false), "load the next page before reaching the end, only when enabled")
        results.filter.keyword = "作品"
        try check(!results.shouldLoadMore(at: 20, auto: true), "do not auto-page filtered results")
        results.warmCovers(cards.dropFirst(), pixels: 640, in: store)
        for _ in 0..<300 {
            if await http.hits[3] != nil { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        let early = await http.hits
        _ = try await store.images.picture(cards[1].cover, pixels: 640)
        let shown = await http.hits
        results.stopCovers()
        await store.deactivate()
        try check(early[2] == 1 && early[24] == nil && shown[2] == 1, "load upcoming discovery thumbnails before scrolling, once: \(early)")
    }
}

#if os(iOS) && targetEnvironment(simulator) && canImport(NHShelf)
import XCTest

private actor BrowseHTTP: HTTPClient {
    let cover: Data
    private(set) var pages = [Int]()
    private(set) var requests = [Int]()
    private(set) var cancelled = [Int]()
    private(set) var finished = [Int]()
    private(set) var speculative = [Int]()
    init(_ data: Data) { cover = data }

    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        guard let url = request.url else { throw ShelfError.invalidURL }
        func rows(_ ids: ClosedRange<Int>) -> String {
            ids.map { n in
                #"{"id":\#(n),"english_title":"Synthetic \#(n)","thumbnail":"galleries/45/\#(n).png","num_pages":1}"#
            }.joined(separator: ",")
        }
        if url.path.hasSuffix("/cdn") {
            return Data(#"{"image_servers":["https://i4.nhentai.net"],"thumb_servers":["https://t2.nhentai.net"]}"#.utf8)
        }
        if url.path.hasSuffix("/search") {
            return Data(#"{"result":[\#(rows(51...70))],"num_pages":1,"per_page":25,"total":20}"#.utf8)
        }
        if url.path.hasSuffix("/galleries") {
            let page = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first { $0.name == "page" }?.value
            let n = Int(page ?? "") ?? 1
            pages.append(n)
            let start = (n - 1) * 24 + 1
            return Data(#"{"result":[\#(rows(start...(start+23)))],"num_pages":3,"total":72}"#.utf8)
        }
        guard let n = Int(url.deletingPathExtension().lastPathComponent) else { throw ShelfError.invalidURL }
        if url.pathExtension.isEmpty {
            return Data(#"{"id":\#(n),"title":{"pretty":"Synthetic"},"cover":{"path":"galleries/45/\#(n).png"},"num_pages":1,"tags":[],"pages":[{"number":1,"width":72,"height":100,"path":"galleries/45/99.png"}],"related":[\#(rows(81...90))]}"#.utf8)
        }
        requests.append(n)
        if Throttle.demand == .speculative { speculative.append(n) }
        do { try await Task.sleep(for: .milliseconds(95)) }
        catch { cancelled.append(n); throw error }
        finished.append(n)
        return cover
    }
}

final class BrowseWindowTests: XCTestCase {
    @MainActor func testExploreAhead() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let http = BrowseHTTP(try SampleArt.bundled.data(2))
        var library = Library()
        let cards = (1...12).map { i in
            Card(id: .site(i), title: "Synthetic", cover: .remote(path: "galleries/45/\(i).png", thumbnail: true), pageCount: 1)
        }
        library.lastTab = HomeTab.explore.rawValue
        library.explore.deck = Deck(cards: cards, batch: 1, furthest: -1, issuedDay: Exploration.localDay(.now))
        let store = ShelfStore(profile: .guest, service: SiteCatalog(http: http), disk: DiskShelf(paths: paths), library: library)
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.first as? UIWindowScene)
        let screen = UIWindow(windowScene: scene)
        defer { screen.isHidden = true; screen.rootViewController = nil }
        screen.rootViewController = UIHostingController(rootView: ExploreScreen().environment(store).environment(BookNavigation()).environment(\.scenePhase, .active))
        screen.isHidden = false
        for _ in 0..<140 {
            if await store.images.cachedCover(cards[4].cover, pixels: 1100) != nil { break }
            try await Task.sleep(for: .milliseconds(50))
        }
        let first = await http.finished
        print("EXPLORE decoded before turn", first, "visits", store.library.exploreVisits?.count ?? 0)
        XCTAssertEqual(first.first, 1)
        XCTAssertTrue(first.contains(5))
        let ahead = await store.images.cachedCover(cards[4].cover, pixels: 1100)
        XCTAssertNotNil(ahead)
        XCTAssertEqual(store.library.exploreVisits?.map(\.card.id), [.site(1)])
        store.moveRecommendation(1)
        try await Task.sleep(for: .milliseconds(450))
        XCTAssertEqual(store.library.explore.deck.current?.id, .site(2))
        XCTAssertEqual(store.library.exploreVisits?.map(\.card.id), [.site(2), .site(1)])
        store.moveRecommendation(-1)
        try await Task.sleep(for: .milliseconds(300))
        XCTAssertEqual(store.library.explore.deck.current?.id, .site(1))
        let requests = await http.requests
        XCTAssertEqual(requests.filter { $0 == 2 }.count, 1)
        store.updateExploration { $0.deck.move(7) }
        for _ in 0..<120 where store.exploration.ready == nil {
            try await Task.sleep(for: .milliseconds(50))
        }
        let future = try XCTUnwrap(store.exploration.ready?.choices.first)
        XCTAssertFalse(store.library.explore.hasDisplayed(future.card.id, day: Exploration.localDay(.now)))
        XCTAssertTrue(store.library.items(.history).isEmpty)
        XCTAssertTrue(store.library.explore.feedback.isEmpty)
        #if DEBUG && NHSHELF_DISCOVERY
        XCTAssertTrue(store.exploration.prefetch.usedCore)
        #endif
        print("EXPLORE prepared", store.exploration.ready?.choices.count ?? 0, "current", store.library.explore.deck.index)
        await store.deactivate()
    }

    @MainActor func testContinuousBrowsing() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let art = UIGraphicsImageRenderer(size: CGSize(width: 72, height: 100)).pngData { ctx in
            UIColor.magenta.setFill()
            ctx.fill(CGRect(x: 0, y: 0, width: 72, height: 100))
        }
        let http = BrowseHTTP(art)
        let store = ShelfStore(profile: .guest, service: SiteCatalog(http: http), disk: DiskShelf(paths: paths), library: Library())
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.first as? UIWindowScene)
        let screen = UIWindow(windowScene: scene)
        defer { screen.isHidden = true; screen.rootViewController = nil }
        let navigation = BookNavigation()
        let result = Results()
        let host = UIHostingController(rootView: ResultsView(feed: .latest, result: result) { EmptyView() }
            .environment(store).environment(navigation))
        screen.rootViewController = host
        screen.isHidden = false
        func scroll(_ view: UIView) -> UIScrollView? {
            if let s = view as? UIScrollView, s.contentSize.height > s.bounds.height { return s }
            for child in view.subviews { if let s = scroll(child) { return s } }
            return nil
        }
        func waitUntil(_ condition: () async -> Bool) async throws {
            for _ in 0..<160 {
                if await condition() { return }
                try await Task.sleep(for: .milliseconds(50))
            }
            print("BROWSE timeout", result.window as Any, result.page, result.error as Any, store.canWarmBrowse,
                  await http.pages, await http.requests, await http.speculative)
            throw ShelfError.timeout
        }
        func displayed() -> Bool {
            let image = UIGraphicsImageRenderer(bounds: screen.bounds).image { _ in
                screen.drawHierarchy(in: screen.bounds, afterScreenUpdates: true)
            }
            guard let cg = image.cgImage else { return false }
            var pixels = [UInt8](repeating: 0, count: 32 * 32 * 4)
            return pixels.withUnsafeMutableBytes { bytes in
                guard let context = CGContext(data: bytes.baseAddress, width: 32, height: 32, bitsPerComponent: 8,
                    bytesPerRow: 128, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
                else { return false }
                context.draw(cg, in: CGRect(x: 0, y: 0, width: 32, height: 32))
                return stride(from: 0, to: bytes.count, by: 4).filter {
                    bytes[$0] > 200 && bytes[$0+1] < 60 && bytes[$0+2] > 200
                }.count > 12
            }
        }
        try await waitUntil { result.window != nil && result.cards.count >= 24 }
        let window = try XCTUnwrap(result.window)
        let list = try XCTUnwrap(scroll(host.view))
        let ahead = window.upperBound + 2
        try await waitUntil { await store.images.cachedCover(result.cards[ahead-1].cover, pixels: 640) != nil }
        let finished = await http.finished
        XCTAssertTrue(finished.contains(ahead))
        XCTAssertTrue(displayed())
        print("BROWSE initial", window, "decoded", ahead, "speculative", await http.speculative)
        list.setContentOffset(CGPoint(x: 0, y: 390), animated: true)
        try await waitUntil { result.page >= 2 && (result.window?.upperBound ?? 0) > window.upperBound }
        let nextWindow = try XCTUnwrap(result.window)
        #if DEBUG && NHSHELF_DISCOVERY
        XCTAssertTrue(result.prefetch.usedCore)
        #endif
        print("BROWSE advance", nextWindow, await http.pages)
        XCTAssertLessThan(nextWindow.upperBound, 23)
        let hits = await http.requests.filter { $0 == ahead }.count
        XCTAssertEqual(hits, 1)
        list.setContentOffset(CGPoint(x: 0, y: min(1700, list.contentSize.height - list.bounds.height)), animated: false)
        try await Task.sleep(for: .milliseconds(220))
        list.setContentOffset(CGPoint(x: 0, y: 200), animated: false)
        try await waitUntil { (result.window?.lowerBound ?? 100) < 5 }
        print("BROWSE reverse", result.window as Any, "cancelled", await http.cancelled)
        let offset = list.contentOffset.y
        let detail = UIHostingController(rootView: NavigationStack { DetailScreen(card: result.cards[0]) }
            .environment(store).environment(navigation))
        detail.modalPresentationStyle = .fullScreen
        host.present(detail, animated: false)
        try await waitUntil { await store.images.cachedCover(.remote(path: "galleries/45/81.png", thumbnail: true), pixels: 640) != nil }
        XCTAssertTrue(displayed())
        detail.dismiss(animated: false)
        try await Task.sleep(for: .milliseconds(350))
        XCTAssertEqual(list.contentOffset.y, offset, accuracy: 2)
        XCTAssertTrue(displayed())
        let reloads = await http.requests.filter { $0 == 1 }.count
        XCTAssertEqual(reloads, 1)
        XCTAssertNil(store.library.exploreVisits)
        XCTAssertTrue(store.library.items(.history).isEmpty)
        result.stopCovers()
        await store.deactivate()
    }
}
#endif
