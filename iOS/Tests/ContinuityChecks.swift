import Foundation
import Observation
import Synchronization
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    @MainActor static func readingContinuity() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .demo, sandbox: root)
        let disk = DiskShelf(paths: paths)
        var library = try await disk.open(demo: true)
        var card = DemoCatalog.card(1)
        card.pageCount = 100
        library.record(card, page: 68)
        let store = ShelfStore(profile: .demo, service: DemoCatalog(), disk: disk, library: library)
        let original = store.library[card.id]
        for mode in LayoutMode.allCases {
            var settings = ReaderSettings()
            settings.mode = mode
            settings.order = .backward
            store.library[card.id]?.preset = settings
            for page in [5,100] {
                store.read(card, at: page, preview: true)
                var visit = ReadingVisit(page: page, total: 100, preview: true)
                try check(store.reader?.preview == true && store.reader?.page == page, "no direct commit for previews")
                store.record(card, page: page)
                store.logReading(card, seconds: 20)
                visit.turn(to: max(1, page-1), through: page)
                try check(!visit.canCommit && !visit.completed, "preview remains temporary through turns")
                try check(store.library[card.id]?.lastRead == original?.lastRead && store.library[card.id]?.page == 68
                          && store.library[card.id]?.readingSeconds == nil && store.library[card.id]?.readingEvidence == nil,
                          "preview must leave history, learning, duration and page alone")
                store.reader = nil
            }
            store.read(card)
            try check(store.reader?.page == 68 && store.reader?.settings.mode == mode, "resume at 68")
            store.reader = nil
        }
        var presentation = PresentedPages()
        let old = UUID(), replacement = UUID()
        presentation.apply(PagePresentation(number: 68,id: old,visible: true))
        presentation.apply(PagePresentation(number: 68,id: replacement,visible: true))
        presentation.apply(PagePresentation(number: 68,id: old,visible: false))
        try check(presentation.contains(68),"old viewport teardown must not invalidate the new view after rotation")
        presentation.apply(PagePresentation(number: 68,id: replacement,visible: false))
        try check(!presentation.contains(68),"an earlier successful display must not authorize a failed reload")
        var visit = ReadingVisit(page: 68, total: 100)
        visit.seek(to: 100)
        try check(visit.returnPage == 68 && !visit.canCommit && !visit.completed, "jump does not finish")
        visit.seek(to: 15)
        try check(visit.returnPage == 68 && !visit.canCommit, "stable return point for a series of seeks")
        visit.goBack()
        try check(visit.page == 68 && visit.returnPage == nil && visit.canCommit, "one-step return")
        visit.seek(to: 99)
        visit.turn(to: 100, through: 100)
        try check(visit.completed && visit.canCommit, "sequential end")
        var pair = ReadingVisit(page: 97, total: 100)
        pair.turn(to: 99, through: 100)
        try check(pair.completed && pair.page == 99, "completion respects last spread")
        try check(!ReadingVisit(page: 99, total: 100).completed, "rotation alone never finishes")
        try check(ReadingVisit(page: 1, total: 1).completed && !ReadingVisit(page: 1, total: 1, preview: true).completed,
                  "one page needs real reading")
        store.read(card, at: 100, privately: true)
        store.record(card, page: 100)
        store.logReading(card, seconds: 20)
        try check(store.library[card.id]?.page == 68 && store.library[card.id]?.readingSeconds == nil, "incognito protected at store")
        store.reader = nil
        store.setRead(card, finished: true)
        store.setRead(card, finished: true)
        try check(store.library[card.id]?.completions == 1, "manual finish is idempotent")
        visit = ReadingVisit(page: 5, total: 100, preview: true)
        visit.confirm()
        store.record(card, page: visit.page, completed: visit.completed)
        visit.turn(to: 6, through: 6)
        store.record(card, page: visit.page, completed: visit.completed, stripOffset: 0.47)
        store.library[card.id]?.hiddenFromContinue = true
        try check(!store.library.continuing.contains { $0.card.id == card.id } &&
                  store.library.items(.active).contains { $0.card.id == card.id }, "hidden remains retrievable")
        store.library[card.id]?.hiddenFromContinue = nil
        store.library[card.id]?.pinnedAt = .now
        try await store.flush()
        let reopened = try await DiskShelf(paths: paths).open(demo: true)
        try check(reopened[card.id]?.page == 6 && reopened[card.id]?.finished == false &&
                  reopened[card.id]?.stripOffset == 0.47 && reopened[card.id]?.completions == 1 &&
                  reopened.continuing.first?.card.id == card.id, "reread, strip offset and pin survive restart")
        var changed = reopened[card.id]!
        changed.card.pageCount = 4
        changed.clampProgress()
        try check(changed.page == 4 && !changed.finished, "shrinking a file is not an act of reading")
        let plan = StripPlan(pages: DemoCatalog.book(0).pages)
        let y = plan.restoredTop(page: 2, fraction: 0.47, width: 420, viewport: 700)
        let ratio = plan.fraction(page: 2, top: y, width: 420, viewport: 700)
        try check(abs(ratio - 0.47) < 0.001, "continuous page offset round trip")
        await store.deactivate()
    }
}

extension Checks {
    // A visible variant can join the same bytes *after* a background
    // transfer has already queued. Compare admission, not task completion.
    private static func sharedPriority() async throws {
        for cancelVisible in [false, true] {
            let permit = WorkLimit(1)
            let variants = SharedLoads<String, ContinuousClock.Instant>()
            let bytes = SharedLoads<String, ContinuousClock.Instant>()
            let (prefetch, cover, reader) = try await permit.run {
                let prefetch = Task {
                    try await Throttle.$demand.withValue(.maintenance) {
                        try await variants.get("p") {
                            try await bytes.get("p") {
                                try await permit.run { ContinuousClock.now }
                            }
                        }
                    }
                }
                try await Task.sleep(for: .milliseconds(35))
                let cover = Task { try await permit.run(priority: .thumbnail) { ContinuousClock.now } }
                let reader = Task {
                    try await Throttle.$demand.withValue(.visible) {
                        try await variants.get("p") { throw CheckFailure(description: "duplicated a queued page") }
                    }
                }
                try await Task.sleep(for: .milliseconds(35))
                if cancelVisible {
                    reader.cancel()
                    do {
                        _ = try await reader.value
                        throw CheckFailure(description: "a departing reader must leave the queue")
                    } catch is CancellationError {}
                }
                return (prefetch, cover, reader)
            }
            let pageTime = try await prefetch.value
            let coverTime = try await cover.value
            if cancelVisible {
                try check(coverTime < pageTime, "cancelled reader must relinquish priority while a download continues")
            } else {
                try check(try await reader.value == pageTime, "shared page must be fetched once")
                try check(pageTime < coverTime, "visible reader must promote queued download ahead of a cover")
            }
        }
        let pacing = Throttle()
        try await pacing.acquire(path: "search", signedIn: false)
        let info = SharedLoads<Int, ContinuousClock.Instant>()
        let later = Task {
            try await Throttle.$demand.withValue(.speculative) {
                try await info.get(1) {
                    try await pacing.acquire(path: "galleries/1", signedIn: false)
                    return ContinuousClock.now
                }
            }
        }
        try await Task.sleep(for: .milliseconds(30))
        let search = Task {
            try await pacing.acquire(path: "search", signedIn: false)
            return ContinuousClock.now
        }
        let opened = try await Throttle.$demand.withValue(.visible) {
            try await info.get(1) { throw CheckFailure(description: "duplicated a queued detail") }
        }
        try check(try await later.value == opened, "joined the same detail")
        try check(try await search.value > opened, "opened detail must promote speculative request in pacing queue")
    }

    @MainActor static func directoryAndPriority() async throws {
        try await sharedPriority()
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let disk = DiskShelf(paths: paths)
        let empty = try await SiteCatalog(http: ScriptedHTTP([#"{"result":[],"num_pages":0}"#])).directory(.artist, page: 1)
        try check(empty.result.isEmpty, "valid empty directory response")
        let first = Tag(id: 99, type: "artist", name: "野原")
        let second = Tag(id: 109, type: "artist", name: "青空")
        let api = SiteCatalog(http: ScriptedHTTP([]))
        let store = ShelfStore(profile: .guest, service: api, disk: disk, library: Library())
        let page = TagPage(result: [first, second], numPages: 2)
        let permission = disk.privacy.ticket
        await disk.cacheTags(page, group: .artist, page: 1, permission: permission)
        disk.privacy.set(true)
        let hidden = disk.privacy.ticket
        disk.privacy.set(false)
        for stale in [permission,hidden] {
            await disk.cacheTags(page, group:.artist, page:2, permission:stale)
            try check(await disk.cachedTags(.artist,page:2) == nil,"expired or private request published tag page")
        }
        let cached = await disk.cachedTags(.artist, page: 1)
        try check(cached?.result == [first,second], "cache read despite offline catalog")
        try check(await disk.cachedTags(.group, page: 1) == nil, "directory cache category isolation")
        do { _ = try await api.directory(.artist, page: 1); throw CheckFailure(description: "offline") }
        catch ShelfError.offline {}
        try check(await disk.cachedTags(.artist, page: 1)?.result == [first,second], "failure does not evict usable tag page")
        store.rememberTag(first)
        store.rememberTag(second)
        store.rememberTag(first)
        store.togglePinnedTag(second)
        try check(store.library.recentTags == [first,second] && store.library.starredTags == [second], "stable usage order")
        store.privateMode = true
        store.rememberTag(second)
        try check(store.library.recentTags == [first,second], "private tag visit not persisted")
        store.privateMode = false
        let budget = Throttle()
        try await budget.acquire(path: "search", signedIn: false)
        let fill = Task { try await budget.acquire(path: "tags/ids", signedIn: false); return ContinuousClock.now }
        try await Task.sleep(for: .milliseconds(25))
        let direct = Task { try await budget.acquire(path: "galleries/123", signedIn: false); return ContinuousClock.now }
        try check(try await direct.value < fill.value, "interactive detail admitted before background tags")
        let short = RequestStatus()
        short.waiting(UUID(), until: .now.addingTimeInterval(0.2))
        try check(short.nextWait(at: .now) == nil, "short queue wait is silent")
        store.later(DemoCatalog.card(0), add: true)
        let token = store.actionHint?.id
        store.later(DemoCatalog.card(1), add: true)
        if let token { store.undoHint(token) }
        try check(store.library[.sample(1)]?.laterAt != nil, "stale undo cannot touch a new title")
        if let current = store.actionHint?.id { store.undoHint(current) }
        try check(store.library[.sample(1)]?.laterAt == nil && store.library[.sample(0)]?.laterAt != nil, "undo restores only the edited title")
        await store.deactivate()
    }
}

extension Checks {
    @MainActor static func exploreContinuity() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .demo, sandbox: root)
        try paths.prepare()
        var sample = DemoCatalog.initialLibrary
        sample.lastTab = HomeTab.explore.rawValue
        let store = ShelfStore(profile: .demo, service: DemoCatalog(), disk: DiskShelf(paths: paths), library: sample)
        let card = try unwrapStudy(sample.explore.deck.current)
        let initial = sample.currentFavoriteOrder
        let tabChanges = Mutex(false)
        withObservationTracking { _ = store.tabStatus } onChange: { tabChanges.withLock { $0 = true } }
        try check(store.tabStatus.selected == HomeTab.explore.rawValue, "tab state starts at the saved position")
        let collectionChanges = Mutex(false), deckChanges = Mutex(false)
        withObservationTracking { _ = store.collection.continuing } onChange: { collectionChanges.withLock { $0 = true } }
        withObservationTracking { _ = store.library.exploreVisits } onChange: { deckChanges.withLock { $0 = true } }
        store.showRecommendation(card.id)
        let row = try unwrapStudy(store.library.exploreVisits?.first)
        try check(!tabChanges.withLock { $0 }, "recording a card cannot rebuild the tab host")
        try check(deckChanges.withLock { $0 } && !collectionChanges.withLock { $0 },
                  "a visit notifies history but leaves the book list alone")
        store.library.transfers.append(Transfer(card:card))
        try check(collectionChanges.withLock { $0 } && store.collection.transfers == store.library.transfers,
                  "a normal edit immediately invalidates the collection")
        try check(tabChanges.withLock { $0 } && store.tabStatus.downloads == store.library.transfers.count,
                  "download count reaches the tab immediately")
        let progress = Mutex(false)
        withObservationTracking { _ = store.tabStatus } onChange: { progress.withLock { $0 = true } }
        store.library.transfers[store.library.transfers.count-1].fraction = 0.5
        try check(!progress.withLock { $0 }, "byte progress is not a change to a tab badge")
        store.library.transfers.removeLast()
        try check(store.tabStatus.downloads == sample.transfers.count,"badge restored")
        let flipping = Mutex(false), reloaded = Mutex(false)
        withObservationTracking { _ = store.collection[card.id] } onChange: { reloaded.withLock { $0 = true } }
        withObservationTracking { _ = store.library.explore.deck.current } onChange: { flipping.withLock { $0 = true } }
        let turn = store.library
        store.moveRecommendation(1)
        try check(flipping.withLock { $0 } && !reloaded.withLock { $0 } && store.library.explore.deck.current?.id != card.id,
                  "normal turns update the deck without laying out every cover")
        store.library = turn
        try check(reloaded.withLock { $0 } && store.library == turn && store.collection == turn,
                  "restoring a library updates every view of the same snapshot")
        // Cross a batch boundary in both directions without yielding the
        // main actor between commands. Never lose a turn, neighbour or visit.
        let end = try unwrapStudy(turn.explore.deck.cards.last)
        let next = DemoCatalog.card(1)
        store.library.explore.deck.move(turn.explore.deck.cards.count-1)
        store.showRecommendation(end.id)
        store.library.explore.publish([next,DemoCatalog.card(2)].map {
            RecommendationChoice(card:$0,score:1,reasons:["本地"])
        },day:Exploration.localDay(.now),round:2)
        store.showRecommendation(next.id)
        let untouched = Mutex(false)
        withObservationTracking { _ = store.collection.continuing } onChange: { untouched.withLock { $0 = true } }
        for _ in 0..<32 {
            for (delta,target) in [(-1,end.id),(1,next.id)] {
                let slots = store.library.explore.coverSlots(upcoming:[])
                try check(slots.first { $0.position == delta }?.id == target, "the adjacent cover must be the destination")
                store.moveRecommendation(delta)
                store.showRecommendation(target)
                try check(store.library.explore.deck.current?.id == target &&
                          store.library.exploreVisits?.first?.card.id == target &&
                          store.library.explore.reviewing == (delta == -1), "back-to-back turns must preserve the target")
            }
        }
        try check(!untouched.withLock { $0 } && store.library.exploreVisits?.count == 3 &&
                  store.library.currentFavoriteOrder == initial, "rapid reversal has no side effects or duplicate visits")
        store.library = turn
        store.library.lastTab = HomeTab.discover.rawValue
        try check(store.tabStatus.selected == HomeTab.discover.rawValue, "direct tab restoration")
        store.library.lastTab = HomeTab.explore.rawValue
        try check(row.card.id == card.id && row.index == 0, "history is only recorded by visible card")
        store.reactToRecommendation(.skip, for: card.id, lessTagIDs: [105])
        store.moveRecommendation(-1)
        store.reactToRecommendation(.skip, for: card.id, lessTagIDs: [], language: "无字")
        let undo = try unwrapStudy(store.actionHint?.id)
        let weights = store.library.recommendationInput(now: .now, buildingNew: false, profile: .demo)
        try check(weights.reducedLanguages.contains("无字") && weights.votes.isEmpty, "a language penalty is not a topic signal")
        store.library.explore.publish([RecommendationChoice(card: DemoCatalog.card(2), score: 2, reasons: ["本地"])],
                                      day: Exploration.localDay(.now), round: 2)
        store.undoHint(undo)
        try check(store.library.explore.votes[card.id.key]?.lessTagIDs == [105] &&
                  store.library.explore.votes[card.id.key]?.language == nil && store.library.currentFavoriteOrder == initial,
                  "undo after batch change restores previous scope without favoriting")
        try check(store.restoreVisit(row) && store.library.explore.deck.current?.id == card.id, "review exact stored deck position")
        store.reactToRecommendation(.seen, for: card.id)
        try check(store.library.explore.signals(at: Date()).isEmpty && store.library.explore.feedback[card.id.key] == .seen,
                  "seen is neutral")
        store.library.exploreVisits = nil
        store.library.pauseExploreHistory = true
        if let id = store.library.explore.deck.current?.id { store.showRecommendation(id) }
        try check(store.library.exploreVisits == nil, "history toggle stops new visits")
        store.library.pauseExploreHistory = false
        store.privateMode = true
        if let id = store.library.explore.deck.current?.id { store.showRecommendation(id) }
        try check(store.library.exploreVisits == nil, "private visits never recorded")
        await store.deactivate()
    }

    static func unwrapStudy<T>(_ value: T?) throws -> T {
        guard let value else { throw CheckFailure(description: "missing synthetic fixture or required result") }
        return value
    }
}

extension Checks {
    @MainActor static func shelfContinuity() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let disk = DiskShelf(paths: Paths(profile: .demo, sandbox: root))
        _ = try await disk.open(demo: true)
        var library = Library()
        for id in 1...5020 {
            let card = Card(id: .site(id), title: "藏书 \(id)", cover: .bundled(id % 12), pageCount: id % 30 + 8)
            library.markFavorite(card, true, now: Date(timeIntervalSince1970: Double(5030-id)))
            if id % 10 == 0 { library.update(card) { $0.laterAt = .now } }
        }
        let store = ShelfStore(profile: .demo, service: DemoCatalog(), disk: disk, library: library)
        let keys = library.currentFavoriteOrder
        let spot = ShelfSpot(keys: keys, index: 299, offset: -0.31)
        try check(spot.key == BookID.site(300).key && spot.resolve(in: keys.reversed()) == spot.key, "stable book identity")
        try check(spot.resolve(in: keys.filter { $0 != spot.key }) == keys[300], "successor fallback after deletion")
        try check(spot.resolve(in: Array(keys.prefix(4))) == keys[3] && spot.resolve(in: []) == nil, "clamp stale position")
        store.setShelfStyle(.init(sort: .pages, layout: .list, filter: .unread), for: .later)
        store.setShelfStyle(.init(sort: .recent, layout: .compact), for: .favorites)
        store.recordShelfSpot(spot, for: .favorites)
        store.keepFavoriteOrder()
        store.showShelf(.later)
        store.showShelf(.favorites)
        try check(store.favoriteVisitOrder == keys, "switching sections preserves current visit order")
        store.privateMode = true
        store.recordShelfSpot(nil, for: .favorites)
        store.privateMode = false
        try await store.flush()
        let reopened = try await DiskShelf(paths: disk.paths).open(demo: true)
        try check(reopened.shelfPositions?[ShelfSection.favorites.rawValue] == spot, "fractional offset saved under profile")
        let later = reopened.style(for: .later, defaults: AppOptions())
        try check(later.sort == .pages && later.filter == .unread && later.layout == .list &&
                  reopened.style(for: .favorites, defaults: AppOptions()).layout == .compact, "different shelf preferences")
        let fresh = Library()
        try check(fresh.shelfPositions == nil && fresh.shelfStyles == nil, "separate guest profile")
        await store.deactivate()
    }
}

extension Checks {
    private static func versionVolumeConflicts() throws {
        func copy(_ part: Int, _ source: Int) -> Card {
            Card(id: .local(UUID()), title: "港湾 第\(part)卷", cover:.bundled(2),
                 pageCount: 20, sourceGalleryID: source)
        }
        let first = copy(1,9123), second = copy(2,9123)
        let remote = Card(id:.site(9123),title:"港湾 第2卷",cover:.bundled(1),pageCount:20)
        var shelf = Library()
        for item in [first,second] { shelf.update(item) { $0.downloaded = true } }
        shelf.indexVersions()
        try check(!shelf.versions.related(first.id,second.id), "an unresolved site ID cannot join different volumes")
        var later = Library()
        later.update(first) { $0.downloaded = true }
        later.indexVersions()
        let snapshot = later
        try check(later.alternatives(for:remote).isEmpty && later == snapshot,
                  "a private or temporary preview must not offer a contradictory volume or add a library entry")
        var matching = remote
        matching.title = first.title
        try check(later.alternatives(for:matching).map(\.id) == [first.id] && later == snapshot,
                  "an unrecorded title with a matching volume can still use a local copy")
        later.update(remote) { $0.favorite = true }
        try check(!later.versions.related(first.id,remote.id), "recheck as soon as a referenced catalog entry becomes available")
        later.indexVersions()
        try check(!later.versions.related(first.id,remote.id), "late catalog metadata must invalidate an automatic cross-volume edge")
        shelf = try JSONDecoder().decode(Library.self,from:JSONEncoder().encode(shelf))
        shelf.update(remote) { $0.favorite = true }
        try check(shelf.versions.related(second.id,remote.id) && !shelf.versions.related(first.id,remote.id),
                  "resolve an ambiguous catalog reference immediately without reloading the library")
        shelf.indexVersions()
        try check(shelf.versions.related(second.id,remote.id) && !shelf.versions.related(first.id,remote.id),
                  "the matching volume can still attach to a newly resolved site")
        var corrected = remote
        corrected.title = first.title
        shelf.update(corrected) { _ in }
        try check(shelf.versions.related(first.id,remote.id) && !shelf.versions.related(second.id,remote.id),
                  "revision of a catalog volume must invalidate the old match")
        try check(shelf[remote.id]?.favorite == true && shelf[first.id]?.favorite == false,
                  "automatic reassociation cannot move site favorites")
        var blank = Card(id:.local(UUID()),title:"另存",cover:.bundled(1),pageCount:20)
        blank.contentKey = "same-sequence"
        blank.mediaID = "7622"
        var a = first, b = second, mixed = Library()
        a.sourceGalleryID = nil
        b.sourceGalleryID = nil
        a.contentKey = blank.contentKey
        b.mediaID = blank.mediaID
        for item in [blank,b,a] { mixed.update(item) { $0.downloaded = true } }
        mixed.indexVersions()
        try check(!mixed.versions.related(a.id,b.id), "an unnumbered edition must not bridge two known volumes")
        mixed.versions.join(a.id,b.id)
        let confirmed = try JSONDecoder().decode(Library.self,from:JSONEncoder().encode(mixed))
        mixed = confirmed
        mixed.indexVersions()
        try check(mixed.versions.related(a.id,b.id), "do not undo an explicit choice")
        mixed.versions.split(b.id)
        mixed.indexVersions()
        try check(!mixed.versions.related(a.id,b.id), "separation survives a refresh")
    }

    /// Adversarial duplicate import. Use stable numbers to make the
    /// component size independent of Dictionary traversal order.
    private static func manyVersionSources() throws {
        var shelf = Library()
        for n in 1...5020 {
            let item = Card(id:.site(n),title:"海上灯塔",cover:.bundled(1),pageCount:20,
                            mediaID:n <= 2020 ? "3000" : "5000")
            shelf.update(item) { $0.favorite = true }
        }
        shelf.indexVersions()
        var graph = shelf.versions
        try check(graph.members.count == 2 && graph.works.count == 5020 &&
                  graph.sources(for:.site(1)).count == 2019 && graph.sources(for:.site(5020)).count == 2999,
                  "building two large edition groups")
        graph.join(.site(1),.site(5020))
        let reference = Set((2...5020).map { BookID.site($0) })
        try check(graph.members.count == 1 && graph.works.count == 5020 &&
                  Set(graph.sources(for:.site(1))) == reference, "joining large groups preserves both sets")
        shelf.versions = graph
        shelf.indexVersions()
        try check(shelf.versions == graph, "reindexing does not duplicate or reshuffle members")
        shelf.versions.split(.site(4020))
        shelf.indexVersions()
        try check(shelf.versions.works.count == 5019 && shelf.versions.sources(for:.site(4020)).isEmpty &&
                  shelf.versions.sources(for:.site(1)).count == 5018 &&
                  shelf[.site(4020)]?.favorite == true, "only the separated copy leaves the component")
    }

    @MainActor static func versionRelations() async throws {
        try versionVolumeConflicts()
        try manyVersionSources()
        let author = Tag(id: 1, type: "artist", name: "同一作者")
        let jp = Tag(id: 2, type: "language", name: "japanese")
        let zh = Tag(id: 3, type: "language", name: "zh-Hans")
        var original = Card(id: .site(88001), title: "河畔 第1卷 [Japanese]", cover: .bundled(1),
                            pageCount: 24, tags: [author, jp])
        original.mediaID = "42000"
        let second = Card(id: .site(88002), title: "河畔 第2卷", cover: .bundled(2), pageCount: 24,
                          tags: [author, jp], mediaID: "42000")
        let translated = Card(id: .site(88003), title: "河畔 第1卷 [Chinese]", cover: .bundled(3),
                              pageCount: 24, tags: [author, zh], scanlator: "甲")
        var inserted = Card(id: .local(UUID()), title: "河畔 第1卷", cover: .bundled(3), pageCount: 25,
                            tags: [author, zh], sourceGalleryID: 88001)
        inserted.contentKey = "pages25"
        var backup = Card(id: .local(UUID()), title: "备份", cover: .bundled(4), pageCount: 25)
        backup.contentKey = "pages25"
        var shelf = Library()
        for card in [original, second, translated, inserted, backup] { shelf.update(card) { $0.downloaded = card.id.isImport } }
        shelf.markFavorite(original, true)
        shelf.record(original, page: 12)
        shelf.record(inserted, page: 4)
        shelf[inserted.id]?.bookmarks = [5,9]
        shelf.indexVersions()
        let auto = shelf.versions
        try check(auto.related(original.id, inserted.id) && auto.related(inserted.id, backup.id) &&
                  !auto.related(original.id, second.id) && !auto.related(original.id, translated.id), "trusted metadata with volume guards")
        try check(VersionGraph.mightMatch(original, translated) && !VersionGraph.mightMatch(original, second),
                  "weak evidence is a suggestion, not a merge")
        try check(auto.page(12, from: original, to: inserted) == nil &&
                  auto.page(12, from: inserted, to: backup) == 12, "only verified sequence maps automatically")
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let store = ShelfStore(profile: .demo, service: DemoCatalog(), disk: DiskShelf(paths: Paths(profile: .demo, sandbox: root)), library: shelf)
        store.changeVersion(original, other: translated, link: true)
        let linked = store.library.versions
        try check(linked.related(original.id, translated.id) && linked.page(12, from: original, to: translated) == nil, "same count alone cannot map")
        store.library.versionLanguage = "简体中文"
        let folded = store.library.folded([original, translated, second].compactMap { store.library[$0.id] })
        try check(folded.map(\.card.id) == [translated.id, second.id], "preference within an existing result")
        store.alignPage(12, from: original, with: 13, in: inserted)
        try check(store.library.versions.page(12, from: original, to: inserted) == 13 &&
                  store.library.versions.page(13, from: inserted, to: original) == 12 &&
                  store.library.versions.page(14, from: original, to: inserted) == nil, "manual pair never extrapolated")
        store.changeVersion(original, other: translated, link: false)
        try check(!store.library.versions.related(original.id, translated.id), "detach")
        let undo = store.actionHint!.id
        store.undoHint(undo)
        try check(store.library.versions.related(original.id, translated.id), "undo restores relation")
        store.changeVersion(original, other: inserted, link: false)
        store.library.indexVersions()
        try check(!store.library.versions.related(original.id, inserted.id), "manual separation survives rescanning")
        try check(store.library[original.id]?.favorite == true && store.library[translated.id]?.favorite == false &&
                  store.library[original.id]?.page == 12 && store.library[inserted.id]?.page == 4 &&
                  store.library[inserted.id]?.bookmarks == [5,9] && store.library[inserted.id]?.downloaded == true,
                  "bookmarks, progress, memberships and files are source specific")
        await store.deactivate()
    }
}

extension Checks {
    @MainActor static func followAndLists() async throws {
        let now = Date(timeIntervalSince1970: 1_750_000_000)
        var shelf = Library()
        let a = Tag(id: 14, type: "artist", name: "远山")
        let b = Tag(id: 15, type: "character", name: "白云")
        var first = DemoCatalog.card(0), second = DemoCatalog.card(1)
        first.uploadDate = now.addingTimeInterval(100)
        first.tags = [a,b]; first.tagIDs = [14,15]
        second.tags = [a]; second.tagIDs = [14]; second.uploadDate = now.addingTimeInterval(50)
        let rule = FollowRule(tags: [a,b], now: now)
        shelf.follows = [rule]
        shelf.mergeFollows([second,first,first])
        try check(shelf.following?.cards.map(\.id) == [first.id] && shelf.hasNewFollows, "all terms required, one copy")
        shelf.follows?.append(FollowRule(tags: [a], now: now))
        shelf.mergeFollows([first,second])
        try check(shelf.following?.cards.map(\.id) == [first.id,second.id], "newest first, dedupe overlapping follows")
        shelf.markFollowsSeen(at: now.addingTimeInterval(150))
        try check(!shelf.hasNewFollows, "explicit mark as seen")
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let disk = DiskShelf(paths: Paths(profile: .demo, sandbox: root))
        _ = try await disk.open(demo: true)
        let store = ShelfStore(profile: .demo, service: DemoCatalog(), disk: disk, library: shelf)
        store.toggleFollow([a])
        try check(store.library.following?.cards.map(\.id) == [first.id], "unfollow prunes results")
        store.toggleFollow([b,a])
        try check(store.library.follows == nil && store.library.following == nil, "combination order does not matter")
        let sample = DemoCatalog.card(1)
        let author = sample.tags.first { $0.type == "artist" }!
        store.toggleFollow([author])
        await store.refreshFollows()
        let before = store.library.following
        try check(before?.cards.contains(where: { $0.id == sample.id }) == true, "offline demo following")
        store.library.update(sample) { $0.page = 1 }
        let changes = Mutex(false)
        withObservationTracking {
            _ = store.library.following
            _ = store.loadingFollows
        } onChange: { changes.withLock { $0 = true } }
        await store.refreshFollows()
        try check(store.library.following == before, "cooldown prevents repeat requests")
        try check(!changes.withLock { $0 }, "unchanged visit rewrote the feed or started a loading indicator")
        let one = store.createList("山海")!, two = store.createList("明天读")!
        try check(store.createList(" 山海 ") == nil && store.createList("  ") == nil, "validate names")
        store.editList(one, cards: [first, second, first], adding: true)
        store.editList(two, cards: [second], adding: true)
        store.library.markFavorite(first, true)
        store.library.record(second, page: 6, now: now.addingTimeInterval(-31 * 86400))
        store.library[second.id]?.bookmarks = [1]
        store.library[second.id]?.downloaded = true
        store.library[second.id]?.completionCount = 2
        let imported = Card(id: .local(UUID()), title: "天光", cover: .bundled(1), pageCount: 6)
        store.library.update(imported) { $0.importedAt = now; $0.downloaded = true }
        let other = Card(id: .local(UUID()), title: "无日期的旧书", cover: .bundled(1), pageCount: 8)
        store.library.update(other) { $0.downloaded = true }
        let expected: [SmartList: Set<BookID>] = [.unread: [first.id], .almost: [second.id], .paused: [second.id],
                                                 .offline: [second.id, imported.id, other.id], .imports: [imported.id],
                                                 .reread: [second.id]]
        for filter in SmartList.allCases {
            try check(Set(store.library.smartList(filter, now: now).map(\.id)) == expected[filter], "smart list \(filter)")
        }
        try check(store.library.listCards(one).map(\.id) == [first.id,second.id], "unique references in input order")
        store.renameList(one, to: "出门")
        store.editList(one, cards: [second], adding: false)
        store.deleteList(two)
        try check(store.library.listCards(one).map(\.id) == [first.id] && store.library[second.id]?.bookmarks == [1] &&
                  store.library[second.id]?.page == 6 && store.library[second.id]?.downloaded == true, "removing lists never edits data")
        try await store.flush()
        let reopened = try await DiskShelf(paths: disk.paths).open(demo: true)
        try check(reopened.lists.first?.title == "出门" && reopened.lists.count == 1 && reopened.listCards(one).first?.id == first.id,
                  "rename and references restored")
        await store.deactivate()
    }
}

extension Checks {
    @MainActor static func localIdentity() async throws {
        let fm = FileManager.default
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: root) }
        let source = root.appendingPathComponent("书库")
        let folder = source.appendingPathComponent("A")
        let other = source.appendingPathComponent("B")
        for url in [folder, other] { try fm.createDirectory(at: url, withIntermediateDirectories: true) }
        let file = folder.appendingPathComponent("晴空 2.cbz")
        let moved = other.appendingPathComponent("别名 2.cbz")
        let copy = other.appendingPathComponent("晴空 2.cbz")
        let image = try SampleArt.bundled.data(0)
        try ComicArchive.write(to: file, count: 3) { _ in (image,"png") }
        try fm.copyItem(at: file, to: copy)
        let bytes = try Data(contentsOf: file)
        let scanner = FolderScanner()
        let index = try await scanner.index(url: source, in: [])
        let original = index.cards.first { $0.mountedSource?.parent == ["A"] }!
        let duplicate = index.cards.first { $0.mountedSource?.parent == ["B"] }!
        var library = Library()
        library.attach(index)
        library.record(original, page: 2)
        library[original.id]?.bookmarks = [3]
        library.markFavorite(original,true)
        let issues = library.fileMatches
        try check(issues.names.count == 1 && issues.possible.count == 1 && issues.copies.isEmpty,
                  "same name and ZIP checksums suggest candidates without reading all pages")
        library.setFileLabels(original.id, title: "雨巷", artist: "池")
        library.folderCovers = [index.folder.id: original.id]
        try fm.moveItem(at: file, to: moved)
        let rescan = try await scanner.index(url: source, replacing: index.folder, in: library.folders, existing: library.entries)
        library.attach(rescan)
        let retained = library[original.id]!
        try check(retained.card.mountedSource?.path == ["B","别名 2.cbz"] && retained.card.title == "雨巷" &&
                  retained.card.author == "池" && retained.page == 2 && retained.bookmarks == [3] && retained.favorite &&
                  retained.sourceMissing != true && library[duplicate.id]?.page == 0, "unique physical rename preserves identity and overrides")
        let opened = try await MountedBooks(folders: library.folders).open(retained.card, allowDownload: false)
        try check(opened.pages.count == 3 && (try Data(contentsOf: moved)) == bytes &&
                  (try Data(contentsOf: copy)) == bytes, "moved source readable, edits external-file safe")
        library.setFileLabels(original.id, title: nil, artist: nil)
        try check(library[original.id]?.card.title == "别名 2" && library[original.id]?.card.author == nil, "reset to actual new filename")
        let paths = Paths(profile: .demo, sandbox: root)
        try paths.prepare()
        let bookStore = LocalBooks(paths: paths)
        let imported = try await bookStore.installArchive(moved)
        let dupe = try await bookStore.installArchive(copy)
        for book in [imported, dupe] { library.update(book.card) { $0.downloaded = true } }
        library.indexVersions()
        try check(library.fileMatches.copies.count == 1 && library.versions.related(imported.id,dupe.id),
                  "ordered per-page content fingerprint, originals retained")
        try check(try await bookStore.read(imported.id).pages.count == 3, "original still downloadable")
        try fm.removeItem(at: moved)
        let missing = try await scanner.index(url: source, replacing: index.folder, in: library.folders, existing: library.entries)
        library.attach(missing)
        try check(library[original.id]?.sourceMissing == true && library[duplicate.id]?.page == 0,
                  "deletion cannot assign history to another copy")
        library.record(duplicate, page: 1)
        try check(!library.reconnect(original.id, to: duplicate.id), "manual reassignment refuses to overwrite new history")
        try check(library[original.id]?.page == 2 && library[duplicate.id]?.page == 1, "both histories retained")
        // Losing one mounted source must not discard its resume point or
        // silently send that position to another edition.
        let missingCard = try unwrapStudy(library[original.id]?.card)
        library.versions.join(missingCard.id,imported.id)
        library.versions.align(2,from: missingCard,with: 3,in: imported.card)
        let storage = DiskShelf(paths: paths)
        let store = ShelfStore(profile: .demo,service: DemoCatalog(),disk: storage,library: library)
        try check(store.library.continuing.contains { $0.card.id == missingCard.id },
                  "a missing title on a connected mount needs a retryable resume card")
        store.read(missingCard,book: opened)
        try check(store.reader?.page == 2 && store.reader?.initial == nil &&
                  store.library.alternatives(for: missingCard).contains { $0.id == imported.id },
                  "route to the unavailable-source screen without reusing a stale open book")
        do {
            _ = try await store.book(missingCard.id)
            throw CheckFailure(description: "stale mount opened without a new scan")
        } catch ShelfError.folderChanged {}
        try check(store.library[missingCard.id]?.page == 2 && store.library[imported.id]?.page == 0,
                  "a failed resume never writes progress")
        let failedRequest = try unwrapStudy(store.reader)
        store.resumeAlternative(imported.card, after: failedRequest)
        try check(store.reader?.card.id == imported.id && store.reader?.page == 3 &&
                  store.library[missingCard.id]?.page == 2 && store.library[imported.id]?.page == 0,
                  "honor an explicit alignment without changing progress until the image is visible")
        store.resumeAlternative(dupe.card, after: failedRequest)
        try check(store.reader?.card.id == imported.id, "a stale failure cannot replace a recovered reader")
        store.reader = nil
        await store.unmount(index.folder)
        try check(!store.library.continuing.contains { $0.card.id == missingCard.id },
                  "a deliberately detached mount leaves no visible resume card")
        await store.deactivate()
    }
}

extension Checks {
    @MainActor static func readingQueues() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let disk = DiskShelf(paths: Paths(profile: .demo,sandbox: root))
        let store = ShelfStore(profile: .demo,service: DemoCatalog(),disk: disk,library: try await disk.open(demo: true))
        var cards = [DemoCatalog.card(0),DemoCatalog.card(3),DemoCatalog.card(5)]
        for i in cards.indices {
            cards[i].volume = ["2","10","1"][i]
            cards[i].tags.append(Tag(id: 3200, type: "series", name: "测试系列"))
            store.library.update(cards[i]) { $0.card = cards[i] }
        }
        let order = ReadingSequence(cards, series: true)
        try check(order.after(cards[2]).map(\.id) == [cards[0].id,cards[1].id], "series follows natural numbers")
        try check(store.library.localQueue(after: cards[2]).map(\.id) == [cards[0].id,cards[1].id], "metadata only local series")
        let later = ReadingSequence(cards + [cards[1]])
        let active = cards[0]
        let next = cards[1]
        var returned = false
        store.read(active, privately: true, queue: later.after(active), returnToList: { returned = true })
        cards.reverse()
        try check(store.reader?.queue == [next,cards[0]], "ordered queue independent of subsequent edits, no duplicate")
        store.read(next, privately: true, queue: [cards[0]])
        try check(store.reader?.privateReading == true, "next book remains incognito")
        store.endAtSource()
        store.reader = nil
        store.didCloseReader()
        try check(returned, "return to original collection after successive books")
        store.options.showNextBook = false
        store.read(active, queue: cards)
        try check(store.reader?.queue.isEmpty == true, "continuous reading disabled")
    }
}
