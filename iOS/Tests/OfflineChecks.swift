import Foundation
import CoreGraphics
#if canImport(NHShelf)
@testable import NHShelf
#endif

/// A synthetic, interruptible source. No network, auth or system reachability.
actor RangeCatalog: Catalog {
    let card = Card(id: .site(107), title: "离线校验卷", cover: .bundled(0), pageCount: 6)
    private(set) var loads = [Int]()
    private(set) var details = 0
    private(set) var lowPriority = true
    var online = true
    var failAt: Int?
    func set(online: Bool = true, failAt: Int? = nil) { self.online = online; self.failAt = failAt }
    func detail(_ id: BookID) async throws -> Book {
        details += 1
        guard online else { throw ShelfError.offline }
        return Book(card: card, pages: (1...card.pageCount).map { n in
            let art = Artwork.remote(path: "range/\(n).png", thumbnail: false)
            return ComicPage(number: n,width: 309,height: 414,image: art,thumbnail: art)
        })
    }
    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart) async throws -> Data {
        try await willSend()
        guard online, let name = path.split(separator: "/").last, let n = Int(name.dropLast(4)),
              n != failAt else { throw ShelfError.offline }
        lowPriority = lowPriority && (Throttle.demand == .maintenance || priority == .maintenance)
        loads.append(n)
        return try SampleArt.bundled.data(n)
    }
    func tags(_ ids: Set<Int>) async throws -> [Tag] { [] }
    func list(_ feed: Feed, page: Int) async throws -> ShelfPage { throw ShelfError.offline }
    func directory(_ group: TagGroup,page: Int) async throws -> TagPage { throw ShelfError.offline }
    func favorite(_ id: BookID,desired: Bool?) async throws -> Bool { throw ShelfError.unavailable }
    func archive(_ id: BookID, to url: URL,progress: @escaping @Sendable (Double) -> Void) async throws {
        throw CheckFailure(description: "range completion must not fetch an identical full CBZ")
    }
}

extension Checks {
    @MainActor static func offlineRanges() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let profile = Profile.account(120)
        let paths = Paths(profile: profile, sandbox: root)
        let source = RangeCatalog()
        let card = source.card, id = card.id
        let disk = DiskShelf(paths: paths)
        let first = ShelfStore(profile: profile,service: source,disk: disk,library: try await disk.open(demo: false))
        first.library.record(card, page: 4)
        first.library[id]?.bookmarks = [4]
        await source.set(failAt: 5)
        first.enqueue(card, from: 3)
        await first.queueTask?.value
        try check(first.library.transfers.first?.state == .failed && first.library.transfers.first?.saved == 2,
                  "two pages survive a network interruption")
        await source.set()
        first.retryFailures()
        await first.queueTask?.value
        try check(first.library.transfers.isEmpty && first.library[id]?.offline?.label == "第 3–6 页" &&
                  first.library[id]?.downloaded == false, "partial is not full")
        try check(await source.loads == [3,4,5,6], "resume skips all pages already kept")
        try check(await source.lowPriority, "downloading at maintenance priority")
        // Keep the original interrupted-transfer fixture intact. Check the
        // more fragile case separately, with no bookmark retaining the entry.
        let independent = Paths(profile: profile, sandbox: root.appendingPathComponent("privacy"))
        let maintenance = DiskShelf(paths: independent)
        _ = try await maintenance.open(demo: false)
        try FileManager.default.copyItem(at: paths.book(id), to: independent.book(id))
        let privateShelf = ShelfStore(profile: profile, service: source, disk: maintenance, library: first.library)
        privateShelf.library[id]?.bookmarks.removeAll()
        privateShelf.clearReadingActivity()
        try check(privateShelf.library[id]?.offline == first.library[id]?.offline && privateShelf.library[id]?.page == 0,
                  "clearing reading history must retain partial downloads without other shelf references")
        await privateShelf.deactivate()
        await first.clearCache()
        try await first.flush()
        await first.deactivate()
        await source.set(online: false)
        let detailCount = await source.details
        let reopened = DiskShelf(paths: independent)
        let cleared = ShelfStore(profile: profile,service: source,disk: reopened,library: try await reopened.open(demo: false))
        let afterClear = try await cleared.book(id)
        try check(cleared.library[id]?.page == 0 && cleared.library[id]?.offline?.saved == [3,4,5,6] &&
                  afterClear.pages[1].offlineMissing == true, "offline ranges survive clearing history and restarting")
        let lastPage = try await cleared.images.original(afterClear.pages[5].image)
        try check(try lastPage == SampleArt.bundled.data(6), "page data unchanged after clearing history")
        await cleared.deactivate()
        let fresh = DiskShelf(paths: paths)
        let second = ShelfStore(profile: profile,service: source,disk: fresh,library: try await fresh.open(demo: false))
        let opened = try await second.book(id)
        try check(opened.pages[1].offlineMissing == true && opened.pages[2].image == .stored(id,3) &&
                  opened.pages[5].image == .stored(id,6), "hybrid source uses saved pages")
        for i in 3...6 {
            let data = try await second.images.original(opened.pages[i-1].image)
            try check(data == (try SampleArt.bundled.data(i)), "offline data \(i)")
        }
        try check(await source.details == detailCount, "no metadata download during offline reopen")
        do {
            _ = try await second.images.original(opened.pages[0].image)
            throw CheckFailure(description: "unsaved page should not exist offline")
        } catch ShelfError.offline {}
        await source.set()
        second.enqueue(card)
        await second.queueTask?.value
        try check(second.library[id]?.downloaded == true && second.library[id]?.offline == nil, "filled the complete book")
        try check(await source.loads == [3,4,5,6,1,2], "reuse four pages when filling")
        await second.clearCache()
        try FileManager.default.removeItem(at: paths.page(id,2))
        try SampleArt.bundled.data(11).write(to: paths.page(id,6), options: .atomic)
        let damaged = try await second.inspectCopy(id)
        try check(damaged.missing == [2,6] && second.library[id]?.downloaded == false, "missing and replaced valid image detected")
        second.enqueue(card)
        await second.queueTask?.value
        let checked = try await second.inspectCopy(id)
        try check(checked.complete && second.library[id]?.bookmarks == [4] && second.library[id]?.page == 4,
                  "repair keeps progress and bookmarks")
        try check(await source.loads == [3,4,5,6,1,2,2,6], "fetch just the damaged pages")
        let archive = try ComicArchive(url: await second.books.export(id))
        try check(archive.entries.count == 6 && (try archive.contents(at: 5)) == SampleArt.bundled.data(6), "repaired CBZ")
        // A modern book cannot silently fall back to the unchecked 1.4 format.
        try FileManager.default.removeItem(at: paths.digests(id))
        let unverified = try? await second.images.original(.stored(id,4))
        let badIndex = try await second.inspectCopy(id)
        try check(unverified == nil && !badIndex.complete && second.library[id]?.downloaded == false,
                  "missing index cannot downgrade a fingerprinted book")
        let beforeRebuild = await source.details
        await source.set(online: false)
        second.enqueue(card)
        await second.queueTask?.value
        try check(await source.details == beforeRebuild, "rebuilding a local index needs no network request")
        try check(await source.loads == [3,4,5,6,1,2,2,6] && second.library[id]?.downloaded == true,
                  "the full fingerprint can restore a lost index without downloading any intact pages again")
        try check(try await second.images.original(.stored(id,4)) == SampleArt.bundled.data(4),"restored index readable")
        second.library[id]?.continuationImage = .stored(id,4)
        await second.removeCopy(id)
        try check(second.library[id]?.continuationImage == nil, "fall back to cover when a stored page is removed")
        try check(second.library[id]?.offline == nil && second.library[id]?.page == 4 && !FileManager.default.fileExists(atPath: paths.book(id).path),
                  "remove only the offline files")
        await second.deactivate()
    }

    @MainActor static func recoverImports() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: root) }
        let paths = Paths(profile: .guest,sandbox: root)
        let disk = DiskShelf(paths: paths)
        var shelf = try await disk.open(demo: false)
        let file = root.appendingPathComponent("清晨.cbz")
        try ComicArchive.write(to: file,count: 4) { (try paths.samples.data($0+3),"png") }
        let item = try await LocalBooks(paths: paths).installArchive(file)
        let id = item.id
        let copy = paths.imports.appendingPathComponent(Paths.copyName(item.card))
        let original = try Data(contentsOf: copy)
        shelf.update(item.card) { $0.downloaded = true; $0.bookmarks = [1,3] }
        shelf.record(item.card,page: 3)
        shelf.bookLists = [BookList(title: "海边",items: [id])]
        try await disk.save(shelf,revision: 1)
        // Only the private reader copy disappeared. No deletion was requested.
        try fm.removeItem(at: paths.book(id))
        let other = DiskShelf(paths: paths)
        let loaded = try await other.open(demo: false)
        try check(loaded[id]?.page == 3 && loaded[id]?.bookmarks == [1,3] &&
                  loaded[id]?.downloaded == false && loaded[id]?.offline?.missing == [1,2,3,4] &&
                  loaded.lists.first?.items == [id] && loaded.backupImports.count == 1,
                  "a missing private import must retain its progress, list and repair entry")
        let store = ShelfStore(profile: .guest,service: DemoCatalog(),disk: other,library: loaded)
        let swapped = root.appendingPathComponent("不同作品.cbz")
        try ComicArchive.write(to: swapped,count: 4) { (try paths.samples.data($0+6),"png") }
        try Data(contentsOf: swapped).write(to: copy,options: .atomic)
        do {
            _ = try await store.inspectCopy(id,repair: true)
            throw CheckFailure(description: "same page count, wrong book")
        } catch ShelfError.differentEdition {}
        try check(!fm.fileExists(atPath: paths.book(id).path),"wrong CBZ installed before identity check")
        try original.write(to: copy, options: .atomic)
        let repaired = try await store.inspectCopy(id,repair: true)
        try check(try repaired.complete && store.library[id]?.downloaded == true &&
                  paths.localBook(id).card.contentKey == item.card.contentKey,"rebuilt original private copy")
        try paths.samples.data(10).write(to: paths.page(id,4),options: .atomic)
        let replaced = try await store.book(id).pages[3]
        let staleBytes = try? await store.images.original(replaced.image)
        let staleCBZ = try? await store.books.export(id)
        try check(staleBytes == nil && staleCBZ == nil,"a different but decodable page must not be read or exported")
        try fm.removeItem(at: paths.page(id,2))
        let missing = try await store.inspectCopy(id)
        try check(missing.missing == [2,4],"import check catches absent and decodable altered pages")
        let partial = try await store.book(id)
        let wrongPage = try? await store.images.picture(partial.pages[3].image,pixels: 320,intent: .reader)
        let wrongThumb = try? await store.images.picture(partial.pages[3].thumbnail,pixels: 256)
        try check(partial.pages[3].offlineMissing == true && wrongPage == nil && wrongThumb == nil,
                  "excluded pages may not reappear in a grid or count as successful reading")
        try check(try await store.images.original(partial.pages[2].image) == paths.samples.data(6),
                  "unaffected page still readable")
        _ = try await store.inspectCopy(id, repair: true)
        try check(try Data(contentsOf: paths.page(id,4)) == paths.samples.data(7),"targeted import repair")
        try check(try await store.images.original(replaced.image) == paths.samples.data(7),"reader sees correct repaired bytes")
        let fixed = try ComicArchive(url: await store.books.export(id))
        try check(try fixed.contents(at: 3) == paths.samples.data(7),"repaired export contains verified original")

        try fm.removeItem(at: paths.book(id).appendingPathComponent("Book.json"))
        try fm.removeItem(at: paths.digests(id))
        _ = try await store.inspectCopy(id)
        try check(store.library[id]?.downloaded == false,"cannot certify pages without their manifest")
        _ = try await store.inspectCopy(id,repair: true)
        await store.deactivate()
        let reopened = try await DiskShelf(paths: paths).open(demo: false)
        try check(try paths.localBook(id).card.contentKey == item.card.contentKey && reopened[id]?.downloaded == true &&
                  reopened[id]?.page == 3 && reopened[id]?.bookmarks == [1,3] &&
                  Data(contentsOf: copy) == original && Data(contentsOf: file) == original,
                  "repairing a missing index keeps originals, progress and bookmarks across restart")
    }

    @MainActor static func downloadPriorities() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .demo,sandbox: root)
        try paths.prepare()
        let sample = ShelfStore(profile: .demo,service: DemoCatalog(),disk: DiskShelf(paths: paths),library: Library())
        sample.inBackground = true
        let cards = (0..<4).map(DemoCatalog.card)
        cards.forEach { sample.enqueue($0) }
        sample.prioritize(cards[2].id)
        sample.moveTransfer(cards[3].id, offset: -1)
        try check(sample.library.transfers.map(\.id) == [2,0,3,1].map { cards[$0].id }, "reorder then prioritize")
        sample.pauseAll()
        sample.library.transfers[1].state = .failed
        sample.retryFailures()
        try check(sample.library.transfers.map(\.state) == [.paused,.queued,.paused,.paused], "retry only failed items")
        sample.resumeAll()
        try check(sample.library.transfers.allSatisfy { $0.state == .queued }, "resume remaining")
        sample.cancel(cards[0].id)
        try check(sample.library.transfers.count == 3, "cancel selected")
        do {
            try OfflineCapacity.check(available: 1024, bytes: 8192)
            throw CheckFailure(description: "low capacity should fail before transfer")
        } catch ShelfError.insufficientSpace {}
        try OfflineCapacity.check(available: 1_000_000_000, bytes: 8192)
        let request = URLRequest(url: URL(string:"https://example.invalid/page")!)
        let limited = DownloadPolicy.$onlyWiFi.withValue(true) { DownloadPolicy.prepare(request) }
        try check(!limited.allowsCellularAccess && DownloadPolicy.prepare(request).allowsCellularAccess,
                  "Wi-Fi restriction does not spill into reading requests")
        sample.options.downloadWiFi = true
        sample.updateWiFi(false)
        try check(sample.waitsForWiFi(.site(84)) && !sample.waitsForWiFi(.sample(0)), "offline samples do not require Wi-Fi")
        sample.updateWiFi(true)
        try check(!sample.waitsForWiFi(.site(84)), "queue can continue on Wi-Fi")
        await sample.deactivate()
    }
}
