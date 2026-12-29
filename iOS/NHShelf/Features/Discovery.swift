import SwiftUI
import Network

/// Applies only to speculative browsing. Explicit loads retain the user's normal network access.
@MainActor @Observable final class BrowseNetwork {
    static let shared = BrowseNetwork()
    private(set) var available = false
    private let monitor = NWPathMonitor()

    private init() {
        monitor.pathUpdateHandler = { [weak self] path in
            let allowed = path.status == .satisfied && !path.isConstrained && !path.isExpensive &&
                !path.usesInterfaceType(.cellular)
            Task { @MainActor in self?.available = allowed }
        }
        monitor.start(queue: DispatchQueue(label: "dev.nhshelf.reader.browse"))
    }
}

extension ShelfStore {
    var canWarmBrowse: Bool {
        active && !privacyActive && !inBackground && reader == nil && !readingBlocked &&
            !replacing && BrowseNetwork.shared.available
    }

    func upcomingThumbnails(_ cards: ArraySlice<Card>) -> [Artwork] {
        cards.compactMap { card in
            let source = artwork(for: card)
            guard case .remote(_, true) = source else { return nil }
            return source
        }
    }
}


// Cache only the decision. No images, account identifiers or exposure state.
@MainActor final class BrowsePlan {
    private struct Window: Encodable, Equatable {
        let op = "prefetch"
        let first, last, total: Int
        let reverse, explore: Bool
    }
    struct Decision: Decodable {
        let indices: [Int]
        let more: Bool
    }
    private var previous: Window?
    private var result: Decision?
    #if DEBUG && targetEnvironment(simulator)
    private(set) var usedCore = false
    #endif

    func plan(_ range: ClosedRange<Int>, total: Int, reverse: Bool = false, explore: Bool = false) -> Decision {
        let window = Window(first: range.lowerBound, last: range.upperBound, total: total,
                            reverse: reverse, explore: explore)
        if previous == window, let result { return result }
        previous = window
        #if NHSHELF_DISCOVERY
        if let shared = AppleCore.discovery(window, as: Decision.self) {
            #if DEBUG && targetEnvironment(simulator)
            usedCore = true
            #endif
            result = shared
            return shared
        }
        #endif
        #if DEBUG && targetEnvironment(simulator)
        usedCore = false
        #endif
        let count = explore ? 4 : min(24, max(6, range.count * 3 / 2))
        let remaining = reverse ? range.lowerBound : total - range.upperBound - 1
        let indices = (0..<max(0, min(count, remaining))).map {
            reverse ? range.lowerBound - 1 - $0 : range.upperBound + 1 + $0
        }
        let edge = explore ? min(5, max(3, total / 2)) : min(max(10, count), total * 2 / 3)
        let fallback = Decision(indices: indices, more: remaining < edge)
        result = fallback
        return fallback
    }
}

@MainActor @Observable
final class Results {
    let prefetch = BrowsePlan()
    var cards: [Card] = []
    private(set) var ranks: [BookID: Int] = [:]
    private(set) var error: String?
    private enum Failure {
        case page(Int, manual: Bool)
        case tags
    }
    private var failure: Failure?
    private var chartDate: Date?
    private let now: () -> Date

    init(now: @escaping () -> Date = { .now }) { self.now = now }

    private var outdated: Bool {
        guard let chartDate else { return false }
        return Exploration.localDay(chartDate) != Exploration.localDay(now())
    }

    func resume(_ feed: Feed, in store: ShelfStore) async {
        if page == 0 || outdated { await fetch(feed, in: store, reset: true) }
    }

    func retry(_ feed: Feed, in store: ShelfStore) async {
        guard !busy, identity == feed else { return }
        switch failure {
        case .page(let number, let manual):
            await fetch(feed, in: store, reset: number == 1, manual: manual)
        case .tags:
            await resolve(in: store)
        case nil: break
        }
    }

    var busy = false
    var page = 0
    var pages = 1
    var filter = Filters()
    var editing = false
    private var ticket = UUID()
    private var identity: Feed?
    private var labels = UUID()

    @ObservationIgnored var viewport = [BookID]()
    @ObservationIgnored private var coverWork: Task<Void, Never>?
    @ObservationIgnored private var upcoming = [Artwork]()
    @ObservationIgnored private var coverPixels: Int?
    @ObservationIgnored private(set) var window: ClosedRange<Int>?
    @ObservationIgnored private var backwards = false
    @ObservationIgnored private var currentCover: Artwork?
    @ObservationIgnored private var advance: Task<Void, Never>?

    func stopCovers() {
        advance?.cancel()
        advance = nil
        window = nil
        backwards = false
        coverWork?.cancel()
        coverWork = nil
        currentCover = nil
        coverPixels = nil
        upcoming.removeAll()
    }

    func browse(_ range: ClosedRange<Int>, cards visible: [Card], pixels: Int, feed: Feed, store: ShelfStore) {
        guard visible.indices.contains(range.upperBound) else { stopCovers(); return }
        guard store.canWarmBrowse else {
            stopCovers()
            // At the final visible row this is demand, even on a metered path.
            if range.upperBound == visible.count - 1, store.active, !store.inBackground,
               !store.replacing, !store.readingBlocked, store.reader == nil, identity == feed,
               shouldLoadMore(at: range.upperBound, auto: store.options.autoPage) {
                Task { await fetch(feed, in: store) }
            }
            return
        }
        if let old = window {
            if range.lowerBound < old.lowerBound { backwards = true }
            if range.upperBound > old.upperBound || range.lowerBound > old.lowerBound { backwards = false }
        }
        window = range
        let plan = prefetch.plan(range, total: visible.count, reverse: backwards)
        warmCovers(plan.indices.map { visible[$0] }[...], pixels: pixels, in: store)
        let next = !backwards && shouldLoadMore(at: range.upperBound, auto: store.options.autoPage)
        if !next {
            if !busy || backwards { advance?.cancel(); advance = nil }
        } else if advance == nil {
            advance = Task(priority: .utility) { [weak self, weak store] in
                do { try await Task.sleep(for: .milliseconds(140)) } catch { return }
                guard let self, let store else { return }
                defer { if !Task.isCancelled { advance = nil } }
                guard store.canWarmBrowse, let window, identity == feed,
                      shouldLoadMore(at: window.upperBound, auto: store.options.autoPage) else { return }
                await fetch(feed, in: store)
            }
        }
    }

    // One speculative thumbnail leaves the other transfer slot available to visible tiles.
    func warmCovers(_ cards: ArraySlice<Card>, pixels: Int, in store: ShelfStore) {
        guard store.canWarmBrowse else { return }
        let next = store.upcomingThumbnails(cards.prefix(24))
        if let currentCover, !next.contains(currentCover) || pixels != coverPixels {
            coverWork?.cancel()
            coverWork = nil
            self.currentCover = nil
        }
        coverPixels = pixels
        upcoming = next.filter { $0 != currentCover }
        guard coverWork == nil, !upcoming.isEmpty else { return }
        coverWork = Task(priority: .utility) { [weak self, weak store] in
            guard let self, let store else { return }
            defer {
                if !Task.isCancelled { currentCover = nil; coverWork = nil }
            }
            do { try await Task.sleep(for: .milliseconds(120)) } catch { return }
            while !Task.isCancelled, store.canWarmBrowse, !upcoming.isEmpty, let coverPixels {
                let next = upcoming.removeFirst()
                currentCover = next
                await store.images.prefetch([next], pixels: coverPixels)
            }
        }
    }

    func shouldLoadMore(at index: Int, auto: Bool) -> Bool {
        guard auto, error == nil, !busy, page > 0, page < pages, filter == Filters(),
              cards.indices.contains(index) else { return false }
        if index == cards.count - 1 { return true }
        return prefetch.plan(window ?? index...index, total: cards.count).more
    }

    private func newItems(_ items: [Card], replacing: Bool) -> [Card] {
        #if NHSHELF_DISCOVERY
        // Only send overlaps, never serialize the entire accumulated list on each page.
        if !replacing, identity != .favorites, !items.isEmpty, items.allSatisfy({ $0.id.remote != nil }) {
            let keys = Set(items.map(\.id))
            let overlap = cards.compactMap { keys.contains($0.id) ? $0.id.key : nil }
            let rows = items.map { AppleCore.DiscoveryRow(id: $0.id.key, hidden: false) }
            if let slots = AppleCore.page(rows, seen: overlap) { return slots.map { items[$0[0]] } }
        }
        #endif
        var seen = replacing ? Set<BookID>() : Set(cards.map(\.id))
        return items.filter { seen.insert($0.id).inserted }
    }

    private func apply(_ result: ShelfPage, replacing: Bool) {
        let incoming = newItems(result.items, replacing: replacing)
        if replacing {
            cards = incoming
            ranks = result.ranks ?? [:]
        } else {
            cards.append(contentsOf: incoming)
            if let positions = result.ranks {
                ranks.merge(positions) { first, _ in first }
            }
        }
    }

    func fetch(_ feed: Feed, in store: ShelfStore, reset: Bool = false, manual: Bool = false) async {
        guard store.active, !Task.isCancelled else { return }
        if manual && busy { return }
        let replace = reset || outdated
        if !reset && (busy || (!replace && page >= pages)) { return }
        let permission = store.disk.privacy.ticket
        let started = feed.chart.map { _ in now() }
        let token = UUID()
        ticket = token
        busy = true
        error = nil
        failure = nil
        if identity != feed {
            chartDate = nil
            cards = []
            ranks = [:]
            page = 0
            pages = 1
            identity = feed
        }
        if replace { stopCovers() }
        let next = replace ? 1 : page + 1
        defer { if token == ticket { busy = false } }
        if cards.isEmpty, next == 1, let cache = await store.disk.cached(feed), token == ticket {
            chartDate = started
            apply(cache, replacing: true)
        }
        do {
            guard token == ticket, store.active else { return }
            try Task.checkCancellation()
            let result = try await manual ? store.api.refresh(feed, page: next) : store.api.list(feed, page: next)
            try Task.checkCancellation()
            guard store.active, token == ticket else { return }
            if let started, Exploration.localDay(started) != Exploration.localDay(now()) {
                // Midnight during the request: discard the response before merging or caching it.
                await fetch(feed, in: store, reset: true)
                return
            }
            chartDate = started
            apply(result, replacing: next == 1)
            if next > 1, let window, !backwards, let coverPixels, filter == Filters() {
                let plan = prefetch.plan(window, total: cards.count)
                warmCovers(plan.indices.map { cards[$0] }[...], pixels: coverPixels, in: store)
            }
            page = next
            pages = result.pageCount
            // A response requested in a private session may arrive after
            // returning to the ordinary tab. Never publish it to that library.
            if store.disk.privacy.permits(permission) {
                if feed == .latest { store.updateKnownFollows(result.items) }
                if next == 1 { await store.disk.cache(result, for: feed, permission: permission) }
            }
            if filter.needsTags { await resolve(in: store) }
        } catch {
            guard token == ticket, !Task.isCancelled else { return }
            failure = .page(next, manual: manual)
            let message = ShelfError.message(error)
            if outdated, let chartDate, !cards.isEmpty {
                self.error = message + " · " + chartDate.formatted(date: .numeric, time: .omitted)
            } else { self.error = message }
        }
    }

    func resolve(in store: ShelfStore) async {
        let token = UUID()
        labels = token
        let feedToken = ticket
        if case .tags = failure { failure = nil; error = nil }
        // Language IDs are already on most covers. Filtering those should not
        // fetch every unrelated tag on a long list of results.
        let onlyLanguage = filter.author.isEmpty && filter.include.isEmpty && filter.exclude.isEmpty
        let pending = Set(cards.filter { !$0.tagsComplete && (!onlyLanguage || $0.languages.isEmpty) }.flatMap(\.tagIDs))
        guard !pending.isEmpty else { return }
        do {
            let tags = try await store.api.tags(pending)
            guard token == labels, feedToken == ticket, store.active else { return }
            let byID = Dictionary(tags.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
            for index in cards.indices where !cards[index].tagsComplete {
                cards[index].resolve(using: byID)
            }
        } catch {
            guard token == labels, feedToken == ticket, !Task.isCancelled, store.active else { return }
            if case .page = failure { return }
            failure = .tags
            self.error = ShelfError.message(error)
        }
    }
}

struct DiscoverScreen: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    private var split: Bool { navigation.sideBySide && navigation.selected != nil }
    // A root toolbar can remain alive below a pushed screen. Its shortcut
    // must not push another search over the field being edited.
    private var searchShortcut: KeyboardShortcut? {
        guard navigation.path.isEmpty, navigation.selected == nil || navigation.sideBySide,
              store.tabStatus.selected == HomeTab.discover.rawValue,
              store.reader == nil, !store.readingBlocked, store.notice == nil, store.removal == nil,
              store.editFiles == nil, store.listRequest == nil else { return nil }
        return KeyboardShortcut("f", modifiers: .command)
    }
    private enum Segment { case latest, popular, following }
    @State private var segment = Segment.latest
    #if os(iOS)
    @State private var crowdedTitle = false
    #endif
    private var popular: Bool { segment == .popular }
    private var following: Bool { store.collection.follows?.isEmpty == false && !store.privateMode }
    @State private var latest = Results()
    @State private var trending = Results()
    private var result: Results { popular ? trending : latest }

    @ViewBuilder private var header: some View {
        if store.options.continueReading && !store.privateMode { ReadingNow() }
        HStack(spacing: 12) {
            Picker("发现", selection: $segment) {
                Text("最新上架").tag(Segment.latest)
                Text("今日热门").tag(Segment.popular)
                if following {
                    Text(store.collection.hasNewFollows ? "关注 •" : "关注")
                        .accessibilityLabel(store.collection.hasNewFollows ? "关注，有新作" : "关注")
                        .tag(Segment.following)
                }
            }.pickerStyle(.segmented).frame(maxWidth: following ? 420 : 350)
            Spacer(minLength: 0)
            LayoutButton(compact: true).foregroundStyle(.secondary)
        }
        .padding(.horizontal, 18)
    }

    var body: some View {
        Group {
            if segment == .following && following { FollowResults { header } }
            else { ResultsView(feed: popular ? .popular : .latest, result: result) { header } }
        }
        .onChange(of: following) { _, enabled in if !enabled && segment == .following { segment = .latest } }
        .onChange(of: segment) { old, _ in (old == .popular ? trending : latest).stopCovers() }
        .navigationTitle("发现").compactTitle()
        #if os(iOS)
        // Four actions and the window controls leave only 24 points
        // for this repeated title at the narrowest iPad size.
        .toolbar(removing: crowdedTitle ? .title : nil)
        .onGeometryChange(for: Bool.self) { $0.size.width < 420 } action: { narrow in
            crowdedTitle = narrow && UIDevice.current.userInterfaceIdiom == .pad
        }
        #endif
        .toolbar {
            ToolbarItem(placement: .navigation) {
                NavigationLink(value: Route.directory) { Label("标签", systemImage: "tag") }
                    .tint(.primary).accessibilityIdentifier("discover-tags")
            }.keepVisible()
            ToolbarItem(placement: .navigation) {
                NavigationLink(value: Route.rankings) { Label("排行榜", systemImage: "trophy.fill") }
                    .tint(.accentColor).accessibilityIdentifier("discover-rankings")
            }.keepVisible()
            if split { ToolbarSpacer(.fixed, placement: .navigation) }
            ToolbarItem(placement: split ? .navigation : .primaryAction) {
                NavigationLink(value: Route.search) {
                    Label("搜索", systemImage: "magnifyingglass")
                }.tint(.primary).accessibilityIdentifier("search")
                    .keyboardShortcut(searchShortcut)
            }.keepVisible()
            ToolbarItem(placement: split ? .navigation : .automatic) {
                if segment != .following { FilterButton(result: result) }
            }
        }
    }
}

struct RankingsScreen: View {
    @State private var period = Chart.today
    @State private var today = Results()
    @State private var week = Results()
    @State private var month = Results()
    @State private var all = Results()

    private var result: Results {
        switch period {
        case .today: today
        case .week: week
        case .month: month
        case .all: all
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            Picker("排行周期", selection: $period) {
                ForEach(Chart.allCases, id: \.self) { chart in
                    Text(chart.title).tag(chart)
                }
            }
            .pickerStyle(.segmented).frame(maxWidth: 460)
            .padding(.horizontal, 18).padding(.top, 6).padding(.bottom, 10)
            .accessibilityIdentifier("ranking-period")
            ResultsView(feed: .chart(period, language: nil), result: result) { EmptyView() }
                .id(period)
        }
        .navigationTitle("排行榜").compactTitle()
        .toolbar {
            ToolbarItem { LayoutButton().tint(.primary) }
            ToolbarItem { FilterButton(result: result) }
        }
    }
}

struct FilterButton: View {
    @Environment(ShelfStore.self) private var store
    let result: Results
    var body: some View {
        Button { result.editing = true } label: {
            Label("筛选", systemImage: result.filter == Filters() ? "line.3.horizontal.decrease" : "line.3.horizontal.decrease.circle.fill")
        }.tint(result.filter == Filters() ? Color.primary : store.options.accent.color).accessibilityIdentifier("filter")
    }
}

struct ResultsView<Header: View>: View {
    @Environment(\.scenePhase) private var scenePhase
    @Environment(ShelfStore.self) private var store
    let feed: Feed
    @Bindable var result: Results
    @Environment(\.dynamicTypeSize) private var typeSize
    @ViewBuilder var header: () -> Header

    private func updateBrowse(_ ids: [BookID], cards: [Card]) {
        let shown = Set(ids)
        guard !shown.isEmpty, let first = cards.firstIndex(where: { shown.contains($0.id) }),
              let last = cards.lastIndex(where: { shown.contains($0.id) }) else { result.stopCovers(); return }
        let list = store.options.layout == .list || typeSize.isAccessibilitySize
        result.browse(first...last, cards: cards, pixels: list ? 240 : 640, feed: feed, store: store)
    }

    private func sequence(_ cards: [Card]) -> ReadingSequence? {
        guard case .tagged(let tag) = feed else { return nil }
        return tag.sequence(cards)
    }

    var body: some View {
        let visible = result.filter.results(result.cards, in: store.collection)
        let showingCachedChart = feed.chart != nil && result.page == 0 && !result.cards.isEmpty
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 12) {
                header()
                if showingCachedChart, let problem = result.error {
                    Button {
                        Task { await result.retry(feed, in: store) }
                    } label: {
                        Label("\(problem) · 当前为缓存榜单", systemImage: "arrow.clockwise")
                            .font(.subheadline).frame(minHeight: 44)
                    }.padding(.horizontal, 18)
                }
                if result.filter != Filters() {
                    Button { result.filter = Filters() } label: {
                        Label("已筛选 \(visible.count) 本", systemImage: "xmark.circle.fill").font(.subheadline)
                    }
                    .padding(.horizontal, 18)
                }
                if !visible.isEmpty {
                    BookGrid(cards: visible, ranks: result.ranks, source: sequence(visible), trackBrowse: true)
                } else if !result.busy && result.error == nil {
                    ContentUnavailableView("没有匹配的作品", systemImage: "books.vertical")
                }
                Group {
                    if let problem = result.error, !showingCachedChart {
                        Button { Task { await result.retry(feed, in: store) } } label: {
                            Label(problem, systemImage: "arrow.clockwise")
                        }
                    } else if result.busy && (result.cards.isEmpty || (feed.chart != nil && result.page > 0)) {
                        ProgressView()
                    } else if result.error == nil && result.page < result.pages && !result.busy {
                        Button("加载更多") { Task { await result.fetch(feed, in: store) } }
                    }
                }.frame(maxWidth: .infinity, minHeight: 44)
            }
            .padding(.top, 6).padding(.bottom, 18)
        }
        .onScrollTargetVisibilityChange(idType: BookID.self, threshold: 0.05) { ids in
            result.viewport = ids
            updateBrowse(ids, cards: visible)
        }
        .onAppear { updateBrowse(result.viewport, cards: visible) }
        .onChange(of: store.canWarmBrowse) { _, _ in updateBrowse(result.viewport, cards: visible) }
        .onChange(of: store.options.layout) { _, _ in updateBrowse(result.viewport, cards: visible) }
        .onChange(of: result.filter) { _, _ in updateBrowse(result.viewport, cards: visible) }
        .onChange(of: result.busy) { _, busy in
            if !busy && result.page == 1 { updateBrowse(result.viewport, cards: visible) }
        }
        .modifier(ReturnToTop())
        .followsNavigationPreference()
        .scrollDismissesKeyboard(.immediately)
        .refreshable { await result.fetch(feed, in: store, reset: true, manual: true) }
        .task(id: feed) { await result.resume(feed, in: store) }
        .onDisappear { result.stopCovers() }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active, feed.chart != nil, !result.busy {
                Task { await result.resume(feed, in: store) }
            }
        }
        .sheet(isPresented: $result.editing) {
            FilterSheet(initial: result.filter, ranked: feed.chart != nil) { filter in
                result.filter = filter
                if filter.needsTags { Task { await result.resolve(in: store) } }
            }
        }
    }
}

private extension Tag {
    func sequence(_ cards: [Card]) -> ReadingSequence? {
        switch type.lowercased() {
        case "artist", "group": return ReadingSequence(cards)
        case "series": return ReadingSequence(cards, series: true)
        default: return nil
        }
    }
}

struct TagScreen: View {
    @Environment(BookNavigation.self) private var navigation
    @Environment(ShelfStore.self) private var store
    let tag: Tag
    @State private var result = Results()

    @State private var device = false

    private var feed: Feed? {
        if tag.id > 0 { return .tagged(tag) }
        guard store.profile != .demo, let query = tag.siteQuery else { return nil }
        return .search(query)
    }

    var body: some View {
        Group {
            if let feed, !device { online(feed) }
            else {
                let query = tag.siteQuery
                let cards = store.library.items(.device).map(\.card).filter { book in
                    book.tagIDs.contains(tag.id) || (query != nil && book.tags.contains { $0.siteQuery == query })
                }
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 14) {
                        Text("本机 · \(cards.count) 本").font(.subheadline).foregroundStyle(.secondary).padding(.horizontal, 18)
                        if cards.isEmpty { ContentUnavailableView("暂无本机作品", systemImage: "book") }
                        else { BookGrid(cards: cards, source: tag.sequence(cards)) }
                    }.padding(.vertical, 12)
                }
                .followsNavigationPreference()
                .toolbar { ToolbarItem { LayoutButton() } }
            }
        }
        .navigationTitle(tag.languageMark?.label ?? tag.localized).compactTitle()
        .onAppear { store.rememberTag(tag) }
        .toolbar {
            ToolbarItem {
                Menu { TagCommands(tag: tag, store: store, navigation: navigation) } label: { Label("标签操作", systemImage: "ellipsis") }
                    .accessibilityIdentifier("tag-options")
            }
        }
        .toolbar {
            if feed != nil {
                ToolbarItem { Button(device ? "在线" : "本机") { device.toggle() } }
            }
        }
    }

    private func online(_ feed: Feed) -> some View {
        ResultsView(feed: feed, result: result) {
            HStack {
                let category = TagGroup(rawValue: tag.type.lowercased())?.title ?? "标签"
                Text(category).font(.subheadline.weight(.medium))
                if let count = tag.count, count > 0 {
                    Text("·  \(count.formatted()) 本").font(.subheadline.monospacedDigit())
                }
                Spacer()
                LayoutButton().frame(minHeight: 40)
            }
            .foregroundStyle(.secondary).padding(.horizontal, 18)
        }
            .toolbar { ToolbarItem { FilterButton(result: result) } }
    }
}

struct SearchScreen: View {
    var initialQuery: String?
    @Environment(ShelfStore.self) private var store
    @State private var text = ""
    @FocusState private var searchFocused: Bool
    @State private var didEnter = false
    @State private var submitted: String?
    @State private var result = Results()
    @Environment(BookNavigation.self) private var navigation
    private struct NumberLookup: Equatable {
        let input: String
        let id: Int
        let page: Int?
    }
    @State private var pending: NumberLookup?

    var body: some View {
        // Keep the native search controller attached to the same view while
        // switching between suggestions, a pending number and keyword results.
        ZStack {
            if let pending {
                ProgressView().task(id: pending) { await open(pending) }
            } else if let query = submitted {
                ResultsView(feed: .search(query), result: result) { EmptyView() }.id(ObjectIdentifier(result))
            } else {
                let tags = store.privateMode ? [] : suggested
                List {
                    NavigationLink(value: Route.directory) {
                        Label("浏览标签", systemImage: "tag")
                    }
                    .accessibilityIdentifier("browse-tags")
                    if !store.privateMode, store.options.keepSearches, let recent = store.library.recentSearches, !recent.isEmpty {
                        Section {
                            ForEach(recent, id: \.self) { phrase in
                                Button { text = phrase; submit() } label: {
                                    Label(phrase, systemImage: "clock.arrow.circlepath").lineLimit(1)
                                }.swipeActions {
                                    Button("删除", role: .destructive) {
                                        store.library.recentSearches?.removeAll { $0 == phrase }
                                        store.persist()
                                    }
                                }
                            }
                        } header: {
                            HStack {
                                Text("最近搜索")
                                Spacer()
                                Button("清空") { store.library.recentSearches = nil; store.persist() }
                            }
                        }
                    }
                    if !tags.isEmpty {
                        Section("常用标签") {
                            ForEach(tags) { tag in
                                NavigationLink(value: Route.tag(tag)) {
                                    Label(tag.localized, systemImage: tag.type == "artist" ? "person" : "number")
                                }
                            }
                        }
                    }
                }
                .listStyle(.plain)
            }
        }
        .navigationTitle("搜索").compactTitle()
        .searchable(text: $text, placement: .shelfSearch, prompt: "标题、编号或链接")
        #if os(iOS)
        .searchPresentationToolbarBehavior(.avoidHidingContent)
        #endif
        .searchFocused($searchFocused)
        .onAppear {
            guard !didEnter else { return }
            didEnter = true
            if let initialQuery { text = initialQuery; submit() }
            else { searchFocused = true }
        }
        .onSubmit(of: .search, submit)
        .onChange(of: text) { _, value in
            if let pending, pending.input != value { self.pending = nil }
            if value.isEmpty { submitted = nil }
        }
        .toolbar { ToolbarItem { if submitted != nil { FilterButton(result: result) } } }
        .onDisappear { pending = nil }
    }

    private var suggested: [Tag] {
        #if DEBUG || os(macOS)
        let tags = store.profile == .demo ? DemoCatalog.all.flatMap(\.tags) :
            store.library.entries.values.filter { $0.card.id.remote != nil }.flatMap { $0.card.tags }
        #else
        let tags = store.library.entries.values.filter { $0.card.id.remote != nil }.flatMap { $0.card.tags }
        #endif
        let groups = Dictionary(grouping: tags, by: \.id)
        return groups.values.sorted {
            if $0.count == $1.count { return ($0.first?.id ?? 0) < ($1.first?.id ?? 0) }
            return $0.count > $1.count
        }.prefix(12).compactMap(\.first)
    }

    private func submit() {
        searchFocused = false
        pending = nil
        do {
            let lookup = try Lookup.parse(text)
            if !store.privateMode, store.options.keepSearches {
                let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
                var searches = store.library.recentSearches ?? []
                searches.removeAll { $0 == trimmed }
                searches.insert(trimmed, at: 0)
                store.library.recentSearches = Array(searches.prefix(10))
                store.persist()
            }
            switch lookup {
            case .keywords(let query):
                result = Results()
                submitted = query
            case .book(let id, let page):
                pending = NumberLookup(input: text, id: id, page: page)
            }
        } catch { store.report(error) }
    }

    private func open(_ request: NumberLookup) async {
        defer { if !Task.isCancelled, pending == request { pending = nil } }
        do {
            let book = try await store.book(store.profile == .demo ? .sample(request.id - 1) : .site(request.id))
            guard !Task.isCancelled, pending == request, text == request.input else { return }
            if let page = request.page { store.read(book.card, book: book, at: page) }
            else { navigation.show(book.card) }
        } catch {
            if !Task.isCancelled, pending == request, text == request.input { store.report(error) }
        }
    }
}
