import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

private actor ControlledService: Catalog {
    var writes = 0
    private var result: CheckedContinuation<Bool, Error>?
    private var reading: CheckedContinuation<Book, Error>?
    let sample: Card
    init(sample: Card) { self.sample = sample }

    func list(_ feed: Feed, page: Int) async throws -> ShelfPage {
        if page == 1 { return ShelfPage(items: [sample], pageCount: 2, total: 2) }
        throw ShelfError.offline
    }
    func directory(_ group: TagGroup, page: Int) async throws -> TagPage { throw ShelfError.offline }
    func tags(_ ids: Set<Int>) async throws -> [Tag] { [] }
    func detail(_ id: BookID) async throws -> Book {
        try await withCheckedThrowingContinuation { reading = $0 }
    }
    func pendingDetail() -> Bool { reading != nil }
    func releaseDetail() {
        var book = DemoCatalog.book(0)
        book.card = sample
        book.favorited = false
        reading?.resume(returning: book)
        reading = nil
    }
    func favorite(_ id: BookID, desired: Bool?) async throws -> Bool {
        writes += 1
        return try await withCheckedThrowingContinuation { result = $0 }
    }
    func confirm(_ value: Bool?) {
        if let value { result?.resume(returning: value) }
        else { result?.resume(throwing: ShelfError.offline) }
        result = nil
    }
    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart) async throws -> Data { throw ShelfError.offline }
    func archive(_ id: BookID, to url: URL, progress: @escaping @Sendable (Double) -> Void) async throws {
        throw ShelfError.offline
    }
}

extension Checks {
    @MainActor static func preferences() async throws {
        let suite = "NHShelfTest-\(UUID())"
        guard let defaults = UserDefaults(suiteName: suite) else { throw CheckFailure(description: "defaults suite") }
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set("深色", forKey: "appearance")
        defaults.set(true, forKey: "largeCovers")
        let original = AppOptions.load(defaults)
        try check(original.appearance == "深色" && original.layout == .large, "1.0 preferences migrate")
        let combined = #"{"accent":"青绿","mutedFeedback":["翻页与跳页","收藏"]}"#
        defaults.set(Data(combined.utf8), forKey: "NHshelf.preferences.v1")
        let upgraded = AppOptions.load(defaults)
        try check(upgraded.mutedFeedback == [.page, .jump, .heart] && upgraded.accent == .fern,
                  "a disabled combined switch disables both controls without resetting other preferences")
        try check(!upgraded.expandDetailTags, "old backups open compact details by default")
        let pending = RequestStatus()
        let now = Date()
        pending.waiting(UUID(), until: now.addingTimeInterval(-1))
        pending.waiting(UUID(), until: now.addingTimeInterval(20))
        pending.pause(until: now.addingTimeInterval(10))
        try check(pending.nextWait(at: now)?.server == true &&
                  pending.nextWait(at: now.addingTimeInterval(11))?.server == false &&
                  pending.nextWait(at: now.addingTimeInterval(21)) == nil, "server and local countdown expiry")
        let earlier = #"{"appearance":"浅色","keepHistory":false,"accent":"鸢紫"}"#
        defaults.set(Data(earlier.utf8), forKey: "NHshelf.preferences.v1")
        var options = AppOptions.load(defaults)
        try check(options.appearance == "浅色" && !options.keepHistory && options.accent == .iris &&
                  options.actionHints, "new optional fields preserve existing settings")
        var boosted = options
        boosted.hapticStrength = 2
        boosted.save(defaults)
        let loud = AppOptions.load(defaults)
        try check(loud.hapticStrength == 2 && FeedbackEvent.page.pulses(options: loud)[0].intensity > 0.8 &&
                  FeedbackEvent.allCases.flatMap { $0.pulses(options: loud) }.allSatisfy { (0...1).contains($0.intensity) },
                  "boosted feedback is retained and hardware parameters are bounded")
        let normal = FeedbackEvent.page.pulses(options: options)
        options.hapticStrength = 0.3
        try check(FeedbackEvent.page.pulses(options: options)[0].intensity < normal[0].intensity, "strength changes waveform")
        let signals = FeedbackEvent.allCases.map { $0.pulses(options: options) }
        for (index, signal) in signals.enumerated() {
            try check(!signal.isEmpty && !signals.prefix(index).contains(signal), "each interaction has its own feedback")
        }
        options.mutedFeedback = [.page, .hold]
        try check(FeedbackEvent.page.pulses(options: options).isEmpty && !FeedbackEvent.jump.pulses(options: options).isEmpty &&
                  FeedbackEvent.heart.pulses(options: options).count == 2,
                  "individual switches")
        options.haptics = false
        try check(FeedbackEvent.allCases.allSatisfy { $0.pulses(options: options).isEmpty }, "master switch")
        options.dock = .right
        options.expandDetailTags = true
        options.startup = .shelf
        options.save(defaults)
        try check(AppOptions.load(defaults) == options, "round-trip all device settings")
        let json = #"{"mode":"自动","order":"从左向右","background":"黑色","previews":true,"hideOnOpen":false,"keepAwake":false,"fitWidth":false}"#
        let v1 = try JSONDecoder().decode(ReaderSettings.self, from: Data(json.utf8))
        try check(v1 == ReaderSettings() && v1.holdForMenu && v1.showProgressBar && v1.preloadDistance == 2, "1.0 reader defaults")
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let paths = Paths(profile: .demo, sandbox: dir)
        try paths.prepare()
        let test = ShelfStore(profile: .demo, service: DemoCatalog(), disk: DiskShelf(paths: paths),
                              library: DemoCatalog.initialLibrary, defaults: defaults)
        try check(test.library.lastTab == HomeTab.shelf.rawValue, "custom startup")
        let card = DemoCatalog.card(1)
        test.read(card)
        try check(test.reader?.privateReading == true, "default incognito")
        test.reader = nil
        test.options.keepHistory = true
        test.read(card, privately: true)
        try check(test.reader?.privateReading == true, "incognito for one title")
        test.reader = nil
        test.changeCover(card, page: DemoCatalog.book(1).pages[1])
        test.later(card, add: true)
        test.bookmark(card, page: 2)
        test.record(card, page: 3)
        test.logReading(card, seconds: 45)
        try check(test.library.summary.seconds == 45 && test.library.summary.marked == 1, "local reading statistics")
        test.clearReadingActivity()
        try check(test.library.items(.history).isEmpty && test.library.summary.seconds == 0 &&
                  test.library[card.id]?.coverPage?.number == 2 && test.library[card.id]?.bookmarks == [2] &&
                  test.library[card.id]?.laterAt != nil && test.library.summary.favorites == 2, "clear preserves intentional edits")
        var suggestions = Exploration()
        suggestions.deck = Deck(cards: [card])
        suggestions.react(.like)
        let pool = [Suggestion(card: DemoCatalog.card(2), today: 1), Suggestion(card: DemoCatalog.card(7))]
        func first() -> BookID? {
            let input = RecommendationInput(mode: .favorites, votes: suggestions.signals(at: .now))
            let background = RecommendationBackground(pool: pool, known: [:])
            return RecommendationRanker(input: input, background: background).rank(pool, limit: 1).first?.card.id
        }
        try check(first() == .sample(7) && suggestions.deck.current?.id == card.id, "like stays put and improves later matches")
        suggestions.resetFeedback()
        try check(suggestions.signals(at: .now).isEmpty && first() == .sample(2), "reset restores neutral order")
        await test.deactivate()
        try await exploreLabels(sandbox: dir)
    }

    @MainActor private static func exploreLabels(sandbox: URL) async throws {
        let paths = Paths(profile: .guest, sandbox: sandbox)
        try paths.prepare()
        let first = Card(id: .site(30), title: "第一集", cover: .bundled(0), pageCount: 4, tagIDs: [31, 32, 32])
        let second = Card(id: .site(31), title: "第二集", cover: .bundled(1), pageCount: 4, tagIDs: [31, 33])
        var books = Library()
        books.explore.deck = Deck(cards: [first, second])
        let mock = ScriptedHTTP([#"[{"id":31,"type":"artist","name":"画室"},{"id":32,"type":"tag","name":"游记"},{"id":33,"type":"group","name":"海风"}]"#])
        let store = ShelfStore(profile: .guest, service: SiteCatalog(http: mock),
                               disk: DiskShelf(paths: paths), library: books)
        await store.resolveExploreTags(for: second.id)
        try check(await mock.calls.isEmpty, "a skipped recommendation does not load labels")
        await store.resolveExploreTags(for: first.id)
        store.library.explore.deck.move(1)
        await store.resolveExploreTags(for: second.id)
        let deck = store.library.explore.deck
        try check(deck.cards[0].tags.map(\.id) == [31, 32] && deck.current?.tags.map(\.id) == [31, 33],
                  "labels belong to the correct recommendation in source order")
        let requests = await mock.calls
        try check(requests.count == 1 && requests[0].url?.path.hasSuffix("tags/ids") == true,
                  "nearby recommendations share a single tag request")
        var long = first
        long.tagIDs = Array(1...250)
        try check(Deck(cards: [long, second]).pendingTagIDs == Set(1...100), "at most one API batch per stop")
        await store.deactivate()
    }

    @MainActor static func state() async throws {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: dir) }
        let paths = Paths(profile: .account(7), sandbox: dir)
        try paths.prepare()
        let card = Card(id: .site(17), title: "合成书", cover: .bundled(0), pageCount: 4)
        let service = ControlledService(sample: card)
        var library = Library()
        library.explore.deck = Deck(cards: [DemoCatalog.card(2), card, DemoCatalog.card(1)])
        library.explore.deck.move(1)
        let previous = library.explore.deck
        let store = ShelfStore(profile: .account(7), service: service, disk: DiskShelf(paths: paths), library: library)
        let stale = Task { try await store.book(card.id) }
        for _ in 0..<2000 {
            if await service.pendingDetail() { break }
            await Task.yield()
        }
        try check(await service.pendingDetail(), "missing detail request")
        store.heart(card)
        store.heart(card)
        try check(store.isFavorite(card.id) && store.favoritePending(card.id), "synchronous optimistic feedback")
        for _ in 0..<2000 {
            if await service.writes > 0 { break }
            await Task.yield()
        }
        try check(await service.writes == 1, "one outstanding edit")
        await service.confirm(true)
        await store.favoriteTasks[card.id]?.value
        await service.releaseDetail()
        _ = try await stale.value
        try check(store.isFavorite(card.id), "old detail cannot undo edit")
        try check(store.library.explore.deck == previous, "favorite retains exploration order and position")
        store.heart(card)
        try check(store.removal?.id == card.id && !store.favoritePending(card.id), "delete requires confirmation")
        store.removal = nil
        store.setFavorite(card, to: false)
        for _ in 0..<2000 {
            if await service.writes > 1 { break }
            await Task.yield()
        }
        try check(await service.writes == 2, "delete submitted")
        await service.confirm(nil)
        await store.favoriteTasks[card.id]?.value
        try check(store.isFavorite(card.id) && store.notice?.retryFavorite?.1 == false, "rollback and retry")
        let remote = Card(id: .site(31), title: "另外一本", cover: .bundled(2), pageCount: 8)
        store.library.markFavorite(remote, true)
        store.library.markFavorite(card, false)
        await store.syncFavorites()
        try check(store.isFavorite(card.id), "show verified pages even when a later page failed")
        try check(store.isFavorite(remote.id), "partial sync does not clear missing memberships")
        await store.deactivate()

        let local = Paths(profile: .demo, sandbox: dir)
        try local.prepare()
        let sample = DemoCatalog.card(0)
        let demo = ShelfStore(profile: .demo, service: DemoCatalog(), disk: DiskShelf(paths: local), library: Library())
        demo.enqueue(sample)
        demo.pause(sample.id)
        await demo.queueTask?.value
        try check(demo.library.transfers.first?.state == .paused, "pause survives task cancellation")
        demo.resume(sample.id)
        await demo.queueTask?.value
        try check(demo.library.transfers.isEmpty && demo.library[sample.id]?.downloaded == true, "resume and commit")
        demo.read(sample, book: DemoCatalog.book(0))
        try check(demo.reader?.initial == nil, "a previously visible detail must yield to the offline copy")
        demo.reader = nil
        await demo.deactivate()
        let recovered = try await DiskShelf(paths: local).open(demo: true)
        try check(recovered[sample.id]?.downloaded == true, "download survives relaunch")
        var filter = Filters()
        filter.include = "远行，短篇"
        filter.language = "无字"
        filter.state = .downloaded
        try check(filter.results(DemoCatalog.all, in: recovered) == [sample], "combined filters")
        filter.minPages = 20
        filter.maxPages = 2
        try check(filter.results([sample], in: recovered).isEmpty, "inverted range")
    }
}
