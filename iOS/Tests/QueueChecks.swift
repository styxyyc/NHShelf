import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

private actor QueueCatalog: Catalog {
    var calls: [RecommendationSource] = []
    var requestedTags: [Set<Int>] = []
    var deliberatePause: Int?
    var pending: CheckedContinuation<Void, Never>?
    private var feedSample: Card?
    private var feedFault = false
    func pauseFeed(_ sample: Card, id: Int, fail: Bool = false) {
        feedSample = sample
        deliberatePause = id
        feedFault = fail
    }
    var searchHit: Card?
    func setSearchHit(_ card: Card?) { searchHit = card }
    var weeklyOnly = false
    func useWeeklyOnly() { weeklyOnly = true }
    var empty = false
    var offline = false

    func hold(_ id: Int) { deliberatePause = id }
    func held() -> Bool { pending != nil }
    func release() { pending?.resume(); pending = nil }
    func exhaust() { empty = true }
    func disconnect() { offline = true }
    func list(_ feed: Feed, page: Int) async throws -> ShelfPage {
        calls.append(RecommendationSource(feed: feed, page: page))
        if offline { throw ShelfError.offline }
        if empty { return ShelfPage(items: [], pageCount: 0) }
        if let card = feedSample {
            let id: Int
            if case .tagged(let tag) = feed { id = tag.id }
            else if feed == .latest { id = 0 }
            else { throw ShelfError.invalidQuery }
            let fail = feedFault
            if id == deliberatePause {
                deliberatePause = nil
                await withCheckedContinuation { pending = $0 }
            }
            if fail { throw ShelfError.offline }
            var book = card
            if case .tagged(let tag) = feed { book.tags = [tag]; book.tagIDs = [tag.id] }
            return ShelfPage(items:[book], pageCount:3)
        }
        var start: Int
        var count = 20, theme: Int?
        switch feed {
        case .search:
            return ShelfPage(items: [searchHit].compactMap { $0 }, pageCount: 1)
        case .related(let n):
            if n == deliberatePause { await withCheckedContinuation { pending = $0 } }
            start = 70_000 + n * 20
            count = 6
            theme = n % 4
        case .chart(let chart, _):
            if weeklyOnly && chart != .week { return ShelfPage(items: [], pageCount: 1) }
            start = (chart == .today ? 1_000 : chart == .week ? 2_000 : 3_000) + 30 * page
        case .topic(let id, _):
            start = 4_000 + (id % 100) * 400 + 30 * page
            theme = id % 4
        case .favorites:
            if deliberatePause == -1 {
                if page == 1 { return ShelfPage(items: [RecommendationSamples.card(1)], pageCount: 2, total: 2) }
                await withCheckedContinuation { pending = $0 }
                return ShelfPage(items: [RecommendationSamples.card(2)], pageCount: 2, total: 2)
            }
            return ShelfPage(items: [RecommendationSamples.card(1)], pageCount: 1, total: 1)
        default: throw ShelfError.invalidQuery
        }
        let cards = (start..<(start + count)).map { RecommendationSamples.card($0, topic: theme) }
        return ShelfPage(items: cards, pageCount: 10, total: 200)
    }
    func tags(_ ids: Set<Int>) async throws -> [Tag] { requestedTags.append(ids); return [] }
    func detail(_ id: BookID) async throws -> Book { throw ShelfError.offline }
    func directory(_ group: TagGroup, page: Int) async throws -> TagPage { throw ShelfError.offline }
    func favorite(_ id: BookID, desired: Bool?) async throws -> Bool { desired ?? false }
    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart) async throws -> Data { throw ShelfError.offline }
    func archive(_ id: BookID, to url: URL, progress: @escaping @Sendable (Double) -> Void) async throws { throw ShelfError.offline }
}

extension Checks {
    @MainActor static func firstFavoritePage() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .account(18), sandbox: root)
        try paths.prepare()
        let api = QueueCatalog()
        await api.hold(-1)
        let store = ShelfStore(profile: .account(18), service: api, disk: DiskShelf(paths: paths), library: Library())
        store.select(.explore)
        store.chooseSource(.favorites)
        for _ in 0..<2500 {
            if await api.held(), store.library.explore.deck.current != nil { break }
            try await Task.sleep(for: .milliseconds(1))
        }
        let provisional = store.library.explore.deck.current
        let preview = store.syncing && store.isFavorite(.site(1)) && !store.isFavorite(.site(2))
        await api.release()
        for _ in 0..<1500 {
            if !store.syncing { break }
            try await Task.sleep(for: .milliseconds(1))
        }
        await store.exploration.rerank?.value
        try check(preview && provisional != nil, "large collection starts generating before page two")
        try check(store.library.explore.deck.current == provisional && store.isFavorite(.site(2)), "later sync retains the displayed card")
        try check(await api.calls.filter { $0.feed == .favorites }.count == 2, "cold start does not reload page one")
        store.select(.shelf)
        store.library.shelfSection = .favorites
        store.library.markFavorite(RecommendationSamples.card(2), false)
        store.library.markFavorite(RecommendationSamples.card(2), true)
        store.library.lastFavoriteSync = nil
        let manual = Task { await store.syncFavorites(manual: true) }
        for _ in 0..<1500 {
            if await api.held() { break }
            try await Task.sleep(for: .milliseconds(1))
        }
        let refreshing = store.syncing
        store.keepFavoriteOrder()  // continued browsing during a slow pull-to-refresh
        await api.release()
        await manual.value
        let pinned = store.library.shelf(.favorites, folder: nil, query: "", sort: .recent,
                                         pinnedFavorites: store.favoriteVisitOrder)
        try check(refreshing && pinned.compactMap(\.card.id.remote) == [2, 1] &&
                  store.library.items(.favorites).compactMap(\.card.id.remote) == [1, 2],
                  "new scrolling during a slow manual refresh takes precedence over reordering")
        store.library.markFavorite(RecommendationSamples.card(1), false)
        store.library.lastFavoriteSync = nil
        let addition = Task { await store.syncFavorites(manual: true) }
        for _ in 0..<1500 {
            if await api.held() { break }
            try await Task.sleep(for: .milliseconds(1))
        }
        let latest = store.library.items(.favorites).first?.card.id
        await api.release()
        await addition.value
        try check(latest == .site(1), "new first-page favorite must lead even while page two is pending")
        await store.deactivate()
    }

    @MainActor static func sourceRaces() async throws {
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: temp) }
        let paths = Paths(profile: .account(78), sandbox: temp)
        try paths.prepare()
        let api = QueueCatalog()
        let store = ShelfStore(profile: .account(78), service: api, disk: DiskShelf(paths: paths),
                               library: RecommendationSamples.shelf())
        await api.hold(33)
        store.exploreSimilar(to: RecommendationSamples.card(33))
        let inactive = store.exploration.work
        for _ in 0..<2000 {
            if await api.held() { break }
            try await Task.sleep(for: .milliseconds(1))
        }
        try check(await api.held(), "first seed suspended")
        store.exploreSimilar(to: RecommendationSamples.card(34))
        await store.exploration.work?.value
        let latest = store.library.explore.deck
        try check(latest.current != nil && store.library.explore.seed?.id == .site(34), "second seed visible immediately")
        await api.release()
        await inactive?.value
        try check(store.library.explore.deck == latest && !store.exploration.loading, "discard late first seed")
        let calls = await api.calls
        try check(calls.filter { $0.feed == .related(33) }.count == 1 &&
                  calls.filter { $0.feed == .related(34) }.count == 1, "correct seed endpoint")
        let selected = RecommendationSamples.card(42)
        let first = RecommendationSamples.card(4_442)
        store.exploreSimilar(to: selected, related: [first])
        await store.exploration.work?.value
        try check(await !api.calls.contains { $0.feed == .related(42) }, "reuse detail response for the matching seed")
        try check(store.library.explore.deck.cards.contains { $0.id == first.id }, "embedded related rows reach scoring")
        let n = await api.calls.count
        var localTitle = Card(id: .local(UUID()), title: "本地起点", cover: .bundled(0), pageCount: 12)
        let author = Tag(id: -41, type: "artist", name: "本地作者")
        localTitle.tags = [author]
        let other = Card(id: .local(UUID()), title: "本地候选", cover: .bundled(1), pageCount: 20, tags: [author])
        store.library.update(localTitle) { $0.downloaded = true }
        store.library.update(other) { $0.downloaded = true }
        store.exploreSimilar(to: localTitle)
        await store.exploration.work?.value
        try check(store.library.explore.deck.current?.id == other.id && store.library.explore.deck.cards.count == 1,
                  "local seed uses local metadata")
        let expected = RecommendationSource(feed: .search("artist:\"本地作者\""))
        try check(await Array(api.calls.dropFirst(n)) == [expected], "send only a typed author query")
        let afterSearch = await api.calls.count
        var localBooks = Library()
        localBooks.update(localTitle) { $0.downloaded = true }
        localBooks.update(other) { $0.downloaded = true }
        localBooks.markFavorite(localTitle, true)
        localBooks.explore.select(.favorites)
        let matches = try await store.recommendations.prepare(localBooks)
        try check(matches.pool.localOnly && matches.choices.map(\.card.id) == [other.id],
                  "local-only favorites can suggest from the device")
        for index in 1...950 {
            let filler = Card(id: .local(UUID()), title: "A \(index)", cover: .bundled(1), pageCount: 28)
            localBooks.update(filler) { $0.downloaded = true; $0.lastRead = .now }
        }
        let large = try await store.recommendations.prepare(localBooks)
        try check(large.choices.first?.card.id == other.id, "favorite matches beyond 420 recent imports")
        try check(await api.calls.count == afterSearch, "favorites cannot publish local data")
        localBooks.explore.select(.similar, seed: localTitle)
        await api.setSearchHit(first)
        let mixed = try await store.recommendations.prepare(localBooks)
        try check(!mixed.pool.localOnly && Set(mixed.choices.map(\.card.id)) == [first.id, other.id],
                  "remote and local results coexist even on a large device shelf")
        await api.setSearchHit(nil)
        await api.disconnect()
        let distant = try await store.recommendations.prepare(localBooks)
        try check(distant.choices.map(\.card.id) == [other.id], "a local seed searches the entire available shelf")

        store.showRecommendation(other.id)
        let current = store.library.explore.deck
        store.moveRecommendation(1)
        await store.exploration.work?.value
        try check(store.library.explore.deck == current && store.exploration.message != nil, "explicit exhaustion, no recycled queue")
        store.library.forgetCopy(localTitle.id)
        try check(store.library.explore.seed == nil && store.library.explore.deck.current == nil,
                  "removed local books leave no dangling starting point")
        await store.deactivate()
    }

    static func recommendationCache() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let disk = DiskShelf(paths: paths)
        let service = QueueCatalog()
        let engine = RecommendationEngine(profile: .guest, api: service, disk: disk)
        let shelf = RecommendationSamples.shelf()
        let now = Date()
        let fresh = try await engine.prepare(shelf, now: now)
        try check(!fresh.pool.stale && fresh.choices.count == 6, "live complete data")
        try check(await service.calls.count == 3, "three daily charts, no topic or per-title detail")
        await service.disconnect()
        let reused = try await engine.prepare(shelf, now: now.addingTimeInterval(3))
        try check(reused.choices.map(\.card.id) == fresh.choices.map(\.card.id), "reusing chart data retains stable order")
        try check(await service.calls.count == 3, "disk hit skips all calls")
        let later = try await engine.prepare(shelf, now: now.addingTimeInterval(25 * 3600))
        try check(later.pool.stale && later.pool.candidates.allSatisfy { $0.today == 0 && $0.week == 0 && $0.total == 0 },
                  "offline fallback gets no stale chart bonus")
        try await disk.clearLists()
        do {
            _ = try await engine.prepare(shelf, now: now)
            throw CheckFailure(description: "missing offline failure after cache removal")
        } catch ShelfError.offline {}
        let noResults = QueueCatalog()
        await noResults.exhaust()
        let empty = try await RecommendationEngine(profile: .guest, api: noResults, disk: disk).prepare(shelf, now: now)
        try check(empty.choices.isEmpty && empty.message == ExploreIssue.exhausted.errorDescription,
                  "a successful but empty server response is distinct from an offline error")
    }

    @MainActor static func queueFlow() async throws {
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: temp) }
        let paths = Paths(profile: .account(12), sandbox: temp)
        try paths.prepare()
        let api = QueueCatalog()
        let store = ShelfStore(profile: .account(12), service: api, disk: DiskShelf(paths: paths),
                               library: RecommendationSamples.shelf())
        var deck: Deck { store.library.explore.deck }
        func show() throws {
            guard let card = deck.current else { throw CheckFailure(description: "empty after load") }
            store.showRecommendation(card.id)
        }
        store.chooseSource(.favorites)
        for _ in 1...20 { store.requestBatch() }
        await store.exploration.work?.value
        try check(!store.exploration.loading && deck.cards.count == 6 && deck.batch == 1, "first favorites batch")
        let calls = await api.calls
        try check(calls.count == 5 && calls.filter { if case .chart = $0.feed { return true }; return false }.count == 3,
                  "coalesced generation, two topics and three charts")
        try check(!store.library.explore.hasHistory, "preparing isn't an impression")
        let initial = deck.cards.map(\.id)
        try show()
        store.moveRecommendation(1)
        try show()
        store.moveRecommendation(1)
        try show()
        store.moveRecommendation(-1)
        store.reactToRecommendation(.like)
        await store.exploration.rerank?.value
        try check(deck.cards.map(\.id).prefix(3).elementsEqual(initial.prefix(3)) && deck.index == 1,
                  "A B C back to B keeps C and cursor after like")
        try check(store.library[initial[1]]?.favorite != true, "vote cannot write account membership")
        store.reactToRecommendation(.like)
        await store.exploration.rerank?.value
        try check(deck.cards.map(\.id) == initial && store.library.explore.feedback.isEmpty, "undo restores the unseen tail")
        store.setFavorite(deck.cards[1], to: true)
        await store.favoriteTasks[initial[1]]?.value
        await store.exploration.rerank?.value
        try check(store.library[initial[1]]?.favorite == true && store.library.explore.feedback.isEmpty &&
                  deck.cards.map(\.id).prefix(3).elementsEqual(initial.prefix(3)), "confirmed favorite is independent and retains prefix")
        store.setFavorite(deck.cards[1], to: false)
        await store.favoriteTasks[initial[1]]?.value
        await store.exploration.rerank?.value
        var batches = Set<BookID>()
        for batch in 1...4 {
            let ids = deck.cards.map(\.id)
            try check(ids.count == 6 && batches.isDisjoint(with: ids), "no repeat in batch \(batch)")
            batches.formUnion(ids)
            while deck.index < deck.cards.count - 1 {
                try show()
                if deck.index == 4 {
                    store.prepareNextIfNeeded(after: deck.current!.id)
                    await store.exploration.work?.value
                    let future = store.exploration.ready?.choices.first
                    let unseen = store.library.explore.omitted(on: Exploration.localDay(.now), newBatch: false, reserveOtherModes: false)
                    try check(future != nil && !unseen.contains(future!.card.id.key), "prepared next batch is not marked displayed")
                }
                store.moveRecommendation(1)
            }
            try show()
            let old = deck
            store.moveRecommendation(1)
            await store.exploration.work?.value
            try check(deck.batch == batch + 1 && deck.index == 0 && store.library.explore.previous == old, "auto advance \(batch)")
            let fresh = deck
            store.swapRecommendations()
            try check(deck == old && store.library.explore.reviewing, "previous batch review")
            store.moveRecommendation(1)
            try check(deck == fresh && !store.library.explore.reviewing, "return to active instead of a loop")
        }
        let updated = await api.calls
        try check(updated.contains { $0.page == 2 } && updated.count <= 10, "rotate chart and reuse reserve")
        let retained = deck
        store.chooseSource(.daily)
        await store.exploration.work?.value
        try check(deck.cards.count == 6 && Set(deck.cards.map(\.id)).isDisjoint(with: retained.cards.map(\.id)),
                  "daily cannot claim active favorites")
        store.chooseSource(.favorites)
        try check(deck == retained, "switching back retains cursor")
        try show()
        let blocked = deck.current!.id
        store.reactToRecommendation(.block)
        await store.exploration.rerank?.value
        try check(!deck.cards.contains { $0.id == blocked } && store.library.explore.feedback[blocked.key] == .block, "blocking removes a book")
        let skipped = deck.current!.id
        store.reactToRecommendation(.skip, for: blocked, lessTagIDs: [])
        try check(deck.current?.id == skipped && store.library.explore.feedback[skipped.key] == nil,
                  "stale feedback sheet cannot dislike the next work")
        store.reactToRecommendation(.skip)
        await store.exploration.rerank?.value
        try check(deck.current?.id != skipped && store.library.explore.feedback[skipped.key] == .skip, "less advances")
        try await store.flush()
        let reopened = try await store.disk.open(demo: false)
        try check(reopened.explore.deck == deck && reopened.explore.previous == store.library.explore.previous,
                  "both batches and positions survive process restart")
        await store.deactivate()
    }
}

extension Checks {
    @MainActor static func removedCandidates() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let store = ShelfStore(profile: .guest, service: QueueCatalog(), disk: DiskShelf(paths: paths), library: Library())
        let author = Tag(id: -41, type: "artist", name: "本地作者")
        let titles = ["起点", "春雨", "夏花", "秋叶", "冬雪", "海风"]
        let extra = Tag(id: -42, type: "tag", name: "远行")
        let books = titles.enumerated().map { i, name in
            Card(id: .local(UUID()), title: name, cover: .bundled(1), pageCount: 20, tags: i < 4 ? [author, extra] : [author])
        }
        for card in books { store.library.update(card) { $0.downloaded = true } }
        store.exploreSimilar(to: books[0])
        await store.exploration.work?.value
        let original = store.library.explore.deck.cards
        try check(original.count == 5, "local queue fixture")
        store.showRecommendation(original[0].id)
        store.select(.shelf)
        await store.removeCopy(original[1].id)
        try check(store.library[original[1].id] == nil, "import removed before rerank")
        store.select(.explore)
        store.reactToRecommendation(.like)
        await store.exploration.rerank?.value
        let active = store.library.explore.deck
        store.chooseSource(.daily)
        await store.exploration.work?.value
        await store.removeCopy(original[2].id)
        store.chooseSource(.similar)
        await store.exploration.rerank?.value
        let resumed = store.library.explore.deck
        await store.deactivate()
        let removed = Set(original[1...2].map(\.id))
        try check(active.current == original[0] && resumed.current == original[0] &&
                  !active.cards.contains(original[1]) && removed.isDisjoint(with: resumed.cards.map(\.id)) &&
                  resumed.cards.count == 3, "deleted imports returned in active=\(active.cards.map(\.title)), resumed=\(resumed.cards.map(\.title))")
    }

    static func detachedCandidate() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let disk = DiskShelf(paths: Paths(profile: .guest, sandbox: root))
        let engine = RecommendationEngine(profile: .guest, api: QueueCatalog(), disk: disk)
        let folder = FolderMount(id: "test", name: "Test", bookmark: Data(), fingerprint: "", scanned: .now, count: 1, skipped: 0)
        let source = MountedSource(folder: folder.id, path: ["B.cbz"], kind: .archive, revision: "1")
        let author = Tag(id: -21, type: "artist", name: "作者")
        let extra = Tag(id: -22, type: "tag", name: "远行")
        let mounted = Card(id: source.id, title: "书卷", cover: .mounted(source, 1), pageCount: 20, tags: [author, extra])
        var shelf = Library()
        shelf.attach(FolderIndex(folder: folder, cards: [mounted]))
        var local = ["起点", "海风", "蓝天"].map { Card(id: .local(UUID()), title: $0, cover: .bundled(1), pageCount: 20, tags: [author]) }
        local[0].tags.append(extra)
        for book in local { shelf.update(book) { $0.downloaded = true } }
        shelf.explore.select(.similar, seed: local[0])
        let batch = try await engine.prepare(shelf)
        try check(batch.choices.count == 3, "mounted fixture")
        shelf.explore.deck = Deck(cards: [local[1], mounted, local[2]])
        shelf.detach(folder)
        let tail = try await engine.adapt(shelf, pending: [], pool: batch.pool)
        try check(shelf[mounted.id] == nil && tail.map(\.card.id) == [local[2].id], "unmounted book returned from pool: \(tail.map(\.card.title))")
    }

    static func recommendationOrigins() async throws {
        let now = Date(timeIntervalSince1970: 1_797_000_000)
        let day = Exploration.localDay(now)
        let disk = DiskShelf(paths: Paths(profile: .guest, sandbox: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)))
        let engine = RecommendationEngine(profile: .guest, api: QueueCatalog(), disk: disk)
        let cards = [21, 25].map { RecommendationSamples.card($0) }
        var failures = [String]()
        for mode in [ExploreMode.daily, .similar] {
            var shelf = Library()
            if mode == .similar { shelf.explore.select(mode, seed: RecommendationSamples.card(1)) }
            let rows = cards.map { Suggestion(card: $0, week: mode == .daily ? 17 : 0) }
            let pool = RecommendationPool(mode: mode, seed: shelf.explore.seed?.id, localOnly: false, day: day,
                round: 0, fetched: now, known: [:], candidates: rows, population: RecommendationBackground(pool: rows, known: [:]))
            shelf.explore.deck = Deck(cards: cards, issuedDay: day)
            shelf.explore.react(.like, now: now)
            let restored = try JSONDecoder().decode(Library.self, from: JSONEncoder().encode(shelf))
            let fresh = try await engine.adapt(shelf, pending: [], pool: pool, now: now)
            try check(fresh.count == 1 && (mode != .daily || fresh[0].reasons.contains("本周热门 · 第 17 名")), "verified source")
            for (name, prior, time) in [("restart", nil, now), ("expiry", pool, now.addingTimeInterval(14401))] {
                let tail = try await engine.adapt(restored, pending: [], pool: prior, now: time)
                let input = restored.recommendationInput(now: time, buildingNew: false, profile: .guest)
                let neutral = cards.map { Suggestion(card: $0) }
                let expected = RecommendationRanker(input: input, background: RecommendationBackground(pool: neutral, known: input.known))
                    .rank([neutral[1]], limit: 1, prefix: [cards[0]])
                if tail.first?.score != expected.first?.score || tail.first?.reasons != expected.first?.reasons || tail.count != 1 {
                    failures.append("\(mode) \(name) \(tail.first?.reasons ?? [])")
                }
            }
        }
        try check(failures.isEmpty, "unsupported score or reason: \(failures)")
    }

    @MainActor static func interruptedFavorites() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .account(14), sandbox: root)
        try paths.prepare()
        let first = #"{"result":[{"id":22,"english_title":"B","thumbnail":"galleries/22/thumb.webp","num_pages":40}],"num_pages":2,"total":2}"#
        let http = ScriptedHTTP([first])
        let api = SiteCatalog(key: try AccessKey(UUID().uuidString), http: http)
        var shelf = Library()
        let cards = [21,22,23].map { RecommendationSamples.card($0) }
        shelf.markFavorite(RecommendationSamples.card(10), true)
        shelf.explore.deck = Deck(cards: cards, issuedDay: Exploration.localDay(.now))
        let store = ShelfStore(profile: .account(14), service: api, disk: DiskShelf(paths: paths), library: shelf)
        store.select(.explore)
        store.showRecommendation(cards[0].id)
        await store.syncFavorites()
        try check(await http.calls.count == 2 && store.library.lastFavoriteSync == nil &&
                  store.isFavorite(.site(22)) && store.isFavorite(.site(10)), "partial sync keeps both confirmed and prior favorites")
        try check(store.library.items(.favorites).map(\.card.id) == [.site(22), .site(10)],
                  "interrupted sync promotes the verified newest row without removing unseen memberships")
        store.moveRecommendation(1)
        let next = store.library.explore.deck.current?.id
        store.moveRecommendation(-1)
        let back = store.library.explore.deck.current?.id
        await store.deactivate()
        try check(next == cards[2].id && back == cards[0].id, "next after interrupted sync was \(String(describing: next))")
    }
}

extension Checks {
    @MainActor static func savedWeeklyRanks() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let api = QueueCatalog()
        await api.useWeeklyOnly()
        let store = ShelfStore(profile: .guest, service: api, disk: DiskShelf(paths: paths), library: Library())
        store.select(.explore)
        store.requestBatch()
        await store.exploration.work?.value
        store.reactToRecommendation(.like)
        await store.exploration.rerank?.value
        guard let pool = store.exploration.population else { throw CheckFailure(description: "missing weekly pool") }
        await store.deactivate()
        let restored = try await store.disk.open(demo: false)
        let tail = try await store.recommendations.adapt(restored, pending: [], pool: nil, now: pool.fetched)
        try check(!tail.isEmpty && tail.allSatisfy { choice in
            guard let row = pool.candidates.first(where: { $0.card.id == choice.card.id }) else { return false }
            return row.today == 0 && row.week > 0 && choice.reasons.contains("本周热门 · 第 \(row.week) 名")
        }, "fresh weekly evidence lost on restart: \(tail.first?.reasons ?? [])")
        let expired = try await store.recommendations.adapt(restored, pending: [], pool: nil, now: pool.fetched.addingTimeInterval(14401))
        try check(!expired.isEmpty && !expired.flatMap(\.reasons).contains(where: { $0.contains("热门 · 第") }), "no expired bonus")
    }
}

extension Checks {
    @MainActor static func followRaces() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile:.guest,sandbox:root)
        try paths.prepare()
        let disk = DiskShelf(paths:paths)
        let api = QueueCatalog()
        let store = ShelfStore(profile:.guest,service:api,disk:disk,library:Library())
        let a = Tag(id:601,type:"artist",name:"沙洲")
        let b = Tag(id:602,type:"group",name:"岸边")
        let first = RecommendationSamples.card(801)
        let second = RecommendationSamples.card(802)
        var late = RecommendationSamples.card(803)
        late.tags = [b]
        late.tagIDs = [b.id]
        func waitForHold() async throws {
            for _ in 0..<2500 {
                if await api.held() { return }
                try await Task.sleep(for:.milliseconds(1))
            }
            throw CheckFailure(description:"delayed list did not start")
        }
        store.toggleFollow([a])
        await api.pauseFeed(first,id:a.id)
        let old = Task { await store.refreshFollows() }
        try await waitForHold()
        store.toggleFollow([a])
        store.toggleFollow([b])
        await api.pauseFeed(second,id:-50)
        await store.refreshFollows()
        let immediate = store.library.following?.cards.map(\.id) == [second.id]
        await api.release()
        await old.value
        let changed = immediate && store.library.following?.cards.map(\.id) == [second.id] && !store.loadingFollows

        await api.pauseFeed(late,id:b.id)
        let reading = Task { await store.refreshFollows(.refresh) }
        try await waitForHold()
        let snapshot = store.library.following
        store.privateMode = true
        store.privateMode = false
        await api.release()
        await reading.value
        let privateOK = snapshot == store.library.following

        await api.pauseFeed(late,id:b.id,fail:true)
        let failed = Task { await store.refreshFollows(.refresh) }
        try await waitForHold()
        store.privateMode = true
        await api.release()
        await failed.value
        let quiet = store.followError == nil

        await api.pauseFeed(late,id:0)
        let feed = Results()
        let latest = Task { await feed.fetch(.latest, in:store, reset:true) }
        try await waitForHold()
        let visible = store.library.following
        store.privateMode = false
        await api.release()
        await latest.value
        let cached = await disk.cached(.latest)
        let bounded = visible == store.library.following && cached == nil
        print("Follow boundary rules=\(changed) private=\(privateOK) error=\(quiet) latest=\(bounded)")
        await api.pauseFeed(second,id:-50)
        await store.refreshFollows(.refresh)
        await api.pauseFeed(late,id:-50,fail:true)
        await store.refreshFollows(.next)
        let retryable = store.followError != nil
        await api.pauseFeed(late,id:-50)
        await store.refreshFollows(.retry)
        let tail = await api.calls.suffix(3).map(\.page)
        print("Follow retry requests \(tail)")
        let original = store.library.explore.options
        store.privateMode = true
        store.toggleExclusion(a)
        store.toggleFollow([a])
        let explicit = store.persistentSnapshot
        try check(explicit.follows?.contains(where: { $0.keys == [a.ruleKey] }) == true &&
                  explicit.explore.options == original &&
                  store.library.explore.options.excluded.contains(a.typedName),
                  "explicit follow is saved, private exploration exclusions stay in this session")
        store.privateMode = false
        try check(store.library.explore.options == original, "leave private browsing with original exclusions")
        await store.deactivate()
        try check(retryable && tail == [1,2,2], "retry the failed follow page without resetting the cursor")
        try check(changed, "changed rules must not wait for a superseded refresh")
        try check(privateOK, "late follow page crossed a privacy session")
        try check(quiet, "late follow error affected private mode")
        try check(bounded, "a private latest request updated ordinary follow content or the offline feed")
    }
}
