import Foundation
import Observation
import Synchronization
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    @MainActor static func favoriteOrder() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .account(999), sandbox: root)
        try paths.prepare()
        func card(_ i: Int) -> Card {
            Card(id: .site(i), title: "旧标题 \(i)", cover: .bundled(1), pageCount: 24)
        }
        func page(_ numbers: [Int]) -> String {
            let rows = numbers.map { i in
                #"{"id":\#(i),"english_title":"作品 \#(i)","num_pages":24,"thumbnail":"galleries/\#(i)/t.webp"}"#
            }
            return #"{"result":[\#(rows.joined(separator: ","))],"num_pages":3,"total":105}"#
        }
        var shelf = Library()
        let now = Date().addingTimeInterval(-8 * 86_400)
        // A snapshot held 90 books. A previous partial sync missed some older
        // pages, and the server since received five real additions.
        for id in 1...90 { shelf.markFavorite(card(id), true, now: now.addingTimeInterval(Double(id))) }
        let first = Array((1...90).reversed())
        try check(shelf.items(.favorites).compactMap(\.card.id.remote) == first, "legacy order")
        let actual = Array((101...105).reversed()) + first + Array((91...100).reversed())
        let http = ScriptedHTTP([page(Array(actual.prefix(35))), page(Array(actual[35..<70])), page(Array(actual.suffix(35)))])
        let service = SiteCatalog(key: try AccessKey(UUID().uuidString), http: http)
        shelf.shelfSection = .favorites
        shelf.lastTab = HomeTab.shelf.rawValue
        let store = ShelfStore(profile: .account(999), service: service, disk: DiskShelf(paths: paths), library: shelf)
        func visible(_ query: String = "") -> [Int] {
            store.library.shelf(.favorites, folder: nil, query: query, sort: .recent,
                                pinnedFavorites: store.favoriteVisitOrder).compactMap(\.card.id.remote)
        }
        // Freezing a still-current list while a drag is in progress must
        // leave the visible grid alone. A later reordering still invalidates it.
        let changed = Mutex(false)
        withObservationTracking { _ = store.favoriteVisitOrder } onChange: {
            changed.withLock { $0 = true }
        }
        store.keepFavoriteOrder() // simulate scrolling away from the top
        try check(!changed.withLock { $0 }, "freezing the current order invalidates the whole grid during a drag")
        try check(store.favoriteVisitOrder == shelf.currentFavoriteOrder, "snapshot keeps the date order")
        await store.syncFavorites()
        try check(visible().prefix(90).elementsEqual(first) && visible().count == 105, "background sync keeps every visible row")
        try check(visible()[46] == 44 && visible().last == 91, "mid-list and tail stay in place")
        try check(visible("作品 4") == Array((40...49).reversed()) + [4], "filtering preserves the visit order")
        try check(store.library[.site(91)]?.savedAt == nil, "late page cannot impersonate a recent heart")
        store.select(.discover)
        try check(changed.withLock { $0 }, "releasing a snapshot has to refresh the grid")
        store.select(.shelf)
        try check(visible() == actual, "use verified service order only on next visit")
        store.library.record(card(10), page: 18)
        store.library.markFavorite(card(50), true, discovered: true)
        store.library.markFavorite(card(106), true, discovered: true)
        try check(visible() == actual + [106], "detail lookup and progress do not promote old favorites")
        store.library.markFavorite(card(10), false)
        store.library.markFavorite(card(10), true)
        try check(visible().first == 10 && visible().count == 106, "intentional re-add goes to the top once")
        let expected = visible()
        try await store.flush()
        let reopened = try await store.disk.open(demo: false)
        try check(reopened.items(.favorites).compactMap(\.card.id.remote) == expected, "order survives relaunch")
        for sort in [ShelfSort.pages, .progress] {
            let a = store.library.shelf(.favorites, folder: nil, query: "", sort: sort)
            let b = reopened.shelf(.favorites, folder: nil, query: "", sort: sort)
            try check(a.map(\.card.id) == b.map(\.card.id), "ties survive dictionary rehash")
        }
        let local = DemoCatalog.card(0)
        var mixed = reopened
        mixed.markFavorite(local, true)
        mixed.reconcileFavorites([.site(8), .site(1)])
        try check(mixed.items(.favorites).map(\.card.id) == [local.id, .site(8), .site(1)], "keep local favorites")
        await store.deactivate()

        // A legacy shelf can contain every server member in a different order.
        // No newly discovered title will trigger creation of an explicit order.
        var legacy = shelf
        for id in 91...105 { legacy.markFavorite(card(id), true, now: now.addingTimeInterval(Double(id))) }
        let before = legacy.items(.favorites).compactMap(\.card.id.remote)
        try check(before != actual && legacy.favoriteOrder == nil, "legacy migration fixture")
        let migration = ScriptedHTTP([page(Array(actual.prefix(35))), page(Array(actual[35..<70])), page(Array(actual.suffix(35)))])
        let legacyPaths = Paths(profile: .account(998), sandbox: root)
        try legacyPaths.prepare()
        let upgrading = ShelfStore(profile: .account(998),
            service: SiteCatalog(key: try AccessKey(UUID().uuidString), http: migration),
            disk: DiskShelf(paths: legacyPaths), library: legacy)
        await upgrading.syncFavorites()
        let after = upgrading.library.shelf(.favorites, folder: nil, query: "", sort: .recent,
                                             pinnedFavorites: upgrading.favoriteVisitOrder)
        try check(after.compactMap(\.card.id.remote) == actual, "at the top, automatic sync must immediately show newest-first service order")
        try check(upgrading.library.items(.favorites).compactMap(\.card.id.remote) == actual, "migration saves the server order")
        await upgrading.syncFavorites(manual: true)
        try check(upgrading.favoriteVisitOrder == nil, "manual refresh releases the snapshot even during cooldown")
        await upgrading.deactivate()
    }

    /// Exercise a large legacy shelf with equal timestamps, imports between
    /// remote titles, membership churn, and a different server order each time.
    static func repeatedFavoriteSync() throws {
        struct Generator: RandomNumberGenerator {
            var state: UInt64 = 0x4982_5132_DC85_BD3C
            mutating func next() -> UInt64 {
                state = state &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
                return state
            }
        }
        func card(_ id: BookID, revision: Int = 0) -> Card {
            Card(id: id, title: "作品 \(id.key) \(revision)", cover: .bundled(1), pageCount: 50)
        }
        var random = Generator()
        var shelf = Library()
        let clock = Date(timeIntervalSinceReferenceDate: 10_000)
        for i in 1...5_000 {
            let stamp = clock.addingTimeInterval(Double(i / 3))
            shelf.markFavorite(card(.site(i)), true, now: stamp)
            if i.isMultiple(of: 250) {
                let uuid = UUID(uuid: (1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, UInt8(i / 250)))
                shelf.markFavorite(card(.local(uuid)), true, now: stamp)
            }
        }
        let local = shelf.items(.favorites).map(\.card.id).filter(\.isImport)
        try check(local.count == 20, "local test titles")
        for round in 1...20 {
            let prior = shelf.items(.favorites).map(\.card.id)
            let remote = prior.filter { $0.remote != nil }.shuffled(using: &random)
            let removed = Set(remote.prefix(33))
            let incoming = (1...33).map { BookID.site(5_000 + (round - 1) * 33 + $0) }
            let service = (Array(remote.dropFirst(33)) + incoming).shuffled(using: &random)
            for id in service { shelf.markFavorite(card(id, revision: round), true, discovered: true) }
            let pinned = shelf.currentFavoriteOrder
            shelf.reconcileFavorites(service)
            let displayed = shelf.shelf(.favorites, folder: nil, query: "", sort: .recent, pinnedFavorites: pinned)
            let newIDs = Set(incoming)
            let expected = prior.filter { !removed.contains($0) } + service.filter(newIDs.contains)
            try check(displayed.count == 5_020 && displayed.map(\.card.id) == expected, "visit order at round \(round)")
            let committed = shelf.items(.favorites).map(\.card.id)
            try check(committed.filter { $0.remote != nil } == service && committed.filter(\.isImport) == local,
                      "remote and local order at round \(round)")
            let again = service[100]
            shelf.markFavorite(card(again), false)
            shelf.markFavorite(card(again), true)
            if round.isMultiple(of: 5) {
                shelf = try JSONDecoder().decode(Library.self, from: JSONEncoder().encode(shelf))
            }
            try check(shelf.items(.favorites).map(\.card.id) == [again] + committed.filter { $0 != again },
                      "intentional heart at round \(round)")
        }
    }
}
