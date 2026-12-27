import SwiftUI
#if os(iOS)
import UIKit
#endif

#if os(iOS)
@main
#endif
struct NHShelfApp: App {
    @Environment(\.scenePhase) private var phase
    @State private var accounts = Accounts()
    private var appearance: String { accounts.store?.options.appearance ?? "跟随系统" }

    var body: some Scene {
        WindowGroup {
            Group {
                if let store = accounts.store {
                    MainTabs(store: store).environment(store).id(store.identity)
                } else if let error = accounts.problem {
                    Problem(title: error) { Task { await accounts.start() } }
                } else {
                    ProgressView()
                }
            }
            .environment(accounts)
            .tint(ShelfTint.link)
            .environment(\.shelfTheme, accounts.store?.options.accent ?? .coral)
            .preferredColorScheme(appearance == "深色" ? .dark : appearance == "浅色" ? .light : nil)
            .opacity(accounts.access.obscured ? 0 : 1)
            .accessibilityHidden(accounts.access.obscured)
            .allowsHitTesting(accounts.access.allowsContent)
            #if os(iOS)
            .onReceive(NotificationCenter.default.publisher(for: UIScene.willDeactivateNotification)) { _ in
                accounts.access.deactivate()
            }
            .onReceive(NotificationCenter.default.publisher(for: UIScene.didEnterBackgroundNotification)) { _ in
                accounts.access.background()
            }
            #endif
            .onChange(of: phase, initial: true) { _, value in
                switch value {
                case .active:
                    Task { @MainActor in
                        guard phase == .active else { return }
                        await accounts.access.activate()
                        await accounts.authenticated()
                    }
                case .background: accounts.access.background()
                default: accounts.access.deactivate()
                }
            }
            .onChange(of: accounts.access.allowsContent) { _, allowed in
                if allowed { Task { await accounts.authenticated() } }
            }
            .onChange(of: accounts.access.locked) { _, locked in accounts.store?.readingBlocked = locked }
            .onChange(of: accounts.store?.privateMode) { _, mode in
                accounts.access.privacy = mode == true
                if mode == false { Task { await accounts.authenticated() } }
            }
            .onOpenURL { url in accounts.openDocument(url) }
        }
    }
}

struct MainTabs: View {
    @Environment(\.colorScheme) private var appearance
    @Environment(\.scenePhase) private var scene
    @Bindable var store: ShelfStore

    private var selected: Binding<Int> {
        Binding(get: { store.tabStatus.selected }, set: {
            if let tab = HomeTab(rawValue: $0) { store.tappedTab(tab) }
        })
    }

    var body: some View {
        tabs
            #if os(iOS)
            .modifier(ReceiveBooks())
            .modifier(TabPressMenu())
            #endif
            .minimizeTabs(whileScrolling: store.options.collapseNavigation && store.options.dock == .system &&
                          [0,2,3].contains(store.tabStatus.selected))
            .overlay(alignment: store.options.dock == .left ? .bottomLeading : .bottomTrailing) {
                if store.navigationCollapsed { CollapsedNavigation() }
            }
            .modifier(RequestFooter(status: store.api.requestStatus))
            .onChange(of: store.options.dock) { _, _ in store.navigationCollapsed = false }
            .onChange(of: store.options.collapseNavigation) { _, _ in store.navigationCollapsed = false }
            .modifier(ShelfAlerts(store: store, reader: false))
            .sheet(item: $store.editFiles) { request in FileLabelEditor(cards: request.cards).environment(store) }
            .sheet(item: $store.listRequest) { request in AddToBookList(cards: request.cards).environment(store) }
            #if os(iOS)
            .fullScreenCover(item: $store.reader, onDismiss: { store.didCloseReader() }) { request in
                ReaderScreen(request: request)
                    .environment(\.readerDark, appearance == .dark)
                    .id(request.id)
                    .modifier(RequestFooter(status: store.api.requestStatus, reader: true))
                    .environment(store)
                    .modifier(ShelfAlerts(store: store, reader: true))
            }
            .onReceive(NotificationCenter.default.publisher(for: UIApplication.didReceiveMemoryWarningNotification)) { _ in
                Task { await store.images.memoryWarning() }
            }
            #endif
            .task(id: store.identity) { await store.readingSync.foreground(store) }
            .onChange(of: scene) { _, phase in
                if phase == .background { Task { await store.background() } }
            }
    }

    @ViewBuilder private var tabs: some View {
        TabView(selection: selected) {
            Tab("发现", systemImage: "safari", value: 0) { Destination(tab: .discover) { DiscoverScreen() }.id(store.privateMode) }
                .contextMenu { TabActions(tab: .discover,store: store) }
                .accessibilityIdentifier("main-tab-" + HomeTab.discover.icon)
            Tab("探索", systemImage: "sparkles", value: 1) {
                Destination(tab: .explore) { ExploreScreen() }.id(store.exploration.shortcut)
            }.contextMenu { TabActions(tab: .explore,store: store) }
                .accessibilityIdentifier("main-tab-" + HomeTab.explore.icon)
            Tab("书架", systemImage: "books.vertical", value: 2) { Destination(tab: .shelf) { LibraryScreen() }.id(store.shelfShortcut).id(store.privateMode) }
                .contextMenu { TabActions(tab: .shelf,store: store) }
                .accessibilityIdentifier("main-tab-" + HomeTab.shelf.icon)
            Tab("下载", systemImage: "arrow.down.circle", value: 3) { Destination(tab: .downloads) { DownloadsScreen() }.id(store.privateMode) }
                .contextMenu { TabActions(tab: .downloads,store: store) }
                .accessibilityIdentifier("main-tab-" + HomeTab.downloads.icon)
                .badge(store.options.showDownloadBadge ? store.tabStatus.downloads : 0)
            Tab("我的", systemImage: "person.crop.circle", value: 4) { Destination(tab: .profile) { PreferencesScreen() } }
                .contextMenu { TabActions(tab: .profile,store: store) }
                .accessibilityIdentifier("main-tab-" + HomeTab.profile.icon)
        }.tabViewStyle(.sidebarAdaptable)
    }
}

private struct Destination<Content: View>: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var type
    @Environment(\.accessibilityReduceMotion) private var reduced
    let tab: HomeTab
    @ViewBuilder let content: () -> Content
    @State private var navigation = BookNavigation()
    @State private var wide = false
    @State private var total: CGFloat = 0
    @Namespace private var namespace

    private var supportsColumns: Bool {
        #if os(iOS)
        return UIDevice.current.userInterfaceIdiom == .pad && total >= (type.isAccessibilitySize ? 1140 : 888)
        #else
        return false
        #endif
    }
    private var compactDetail: Bool { !supportsColumns && navigation.selected != nil }
    private var detailWidth: CGFloat { min(565,max(435,total*0.445)) }

    var body: some View {
        HStack(spacing: 0) {
            primary
                .frame(maxWidth: .infinity)
                .frame(width: compactDetail ? max(1,total) : nil)
                .frame(width: compactDetail ? 0 : nil, alignment: .leading)
                // The navigation stack paints its own scroll background through
                // both safe areas. Clipping here exposes the tab host at the edges.
                .opacity(compactDetail ? 0 : 1)
                .accessibilityHidden(compactDetail)
                .allowsHitTesting(!compactDetail)
            if let choice = navigation.selected {
                if supportsColumns { Divider() }
                DetailColumn(choice: choice, narrow: !supportsColumns) { navigation.selected = nil }
                    .id(choice.id)
                    .frame(width: supportsColumns ? detailWidth : nil)
                    .frame(maxWidth: supportsColumns ? detailWidth : .infinity)
                    .transition(.opacity)
            }
        }
        // The iPad tab strip occupies the middle of the top edge, exactly
        // where two independent navigation stacks place their inner actions.
        .padding(.top, supportsColumns && navigation.selected != nil &&
                 ((tab != .discover && tab != .shelf) || !navigation.path.isEmpty) ? 48 : 0)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { total = $0 }
        .onChange(of: supportsColumns,initial: true) { _, canSplit in navigation.sideBySide = canSplit }
        .onChange(of: navigation.selecting) { _, selecting in if selecting { navigation.selected = nil } }
        .onChange(of: navigation.path.count) { _,_ in navigation.selected = nil; navigation.hovered = nil }
        .onChange(of: store.repeatedTab) { _,_ in
            guard store.tabStatus.selected == tab.rawValue, navigation.path.isEmpty, !navigation.selecting else { return }
            if navigation.selected != nil { navigation.selected = nil }
            else { navigation.returnTop &+= 1 }
        }
        .onChange(of: store.request?.id,initial: true) { _,_ in
            guard let request = store.request, tab == request.tab, !navigation.selecting else { return }
            store.request = nil
            navigation.selected = nil
            switch request.target {
            case .push(let route): navigation.path.append(route)
            case .preference(let pane): navigation.path.append(pane)
            }
        }
        .tabVisibility(collapsed: store.navigationCollapsed || navigation.selecting)
        .animation(reduced ? nil : .easeInOut(duration: 0.18),value: navigation.selected?.id)
    }

    private var primary: some View {
        NavigationStack(path: $navigation.path) {
            content().navigationDestination(for: Route.self) { route in RouteDestination(route: route) }
        }
        #if os(iOS)
        // A system pop briefly rounds the navigation surface. Back the
        // exposed corners with the same dynamic colour as the settings form.
        .background {
            if tab == .profile { Color(uiColor: .systemGroupedBackground).ignoresSafeArea() }
        }
        #endif
        .environment(\.shelfWide, wide)
        .environment(\.bookTransition, reduced ? nil : namespace)
        .modifier(PointerPreview(navigation: navigation))
        .environment(navigation)
        .onGeometryChange(for: Bool.self) { $0.size.width >= 680 } action: { wide = $0 }
    }
}

private struct DetailColumn: View {
    let choice: BookSelection
    let narrow: Bool
    let close: () -> Void
    @Namespace private var namespace
    @Environment(\.accessibilityReduceMotion) private var reduced

    var body: some View {
        @Bindable var navigation = choice.detail
        NavigationStack(path: $navigation.path) {
            DetailScreen(card: choice.card,source: choice.sequence,returnToList: close)
                .navigationDestination(for: Route.self) { route in RouteDestination(route: route) }
                .toolbar {
                    ToolbarItem(placement: narrow ? .navigation : .primaryAction) {
                        Button(action: close) {
                            Label(narrow ? "返回" : "收起详情",systemImage: narrow ? "chevron.backward" : "sidebar.right")
                        }
                        .tint(.primary).accessibilityIdentifier("close-detail")
                    }
                }
        }
        .environment(navigation)
        .environment(\.bookTransition, reduced ? nil : namespace)
        .background(Color.canvas)
    }
}

private struct RouteDestination: View {
    @Environment(\.bookTransition) private var namespace
    let route: Route
    @ViewBuilder var body: some View {
        switch route {
        case .book(let card): DetailScreen(card: card)
        case .sequenced(let card, let source): DetailScreen(card: card, source: source)
        case .linked(let card,let queue,let source):
            #if os(iOS)
            if let namespace {
                DetailScreen(card: card,source: queue)
                    .navigationTransition(.zoom(sourceID: source, in: namespace))
            } else { DetailScreen(card: card,source: queue) }
            #else
            DetailScreen(card: card,source: queue)
            #endif
        case .tag(let tag): TagScreen(tag: tag)
        case .search: SearchScreen()
        case .lists: ListsScreen()
        case .fileReview: FileReview()
        case .query(let text): SearchScreen(initialQuery: text)
        case .directory: TagDirectory()
        case .rankings: RankingsScreen()
        case .folders: FolderManager()
        case .folder(let id): MountedShelf(folderID: id)
        }
    }
}

private struct ShelfAlerts: ViewModifier {
    @Bindable var store: ShelfStore
    let reader: Bool
    private var enabled: Bool { (store.reader != nil) == reader }

    func body(content: Content) -> some View {
        content
            .overlay(alignment: .top) {
                if enabled && store.hintPresenter == nil { HintOverlay() }
            }
            .confirmationDialog("取消收藏？", isPresented: Binding(
                get: { enabled && store.removal != nil },
                set: { if !$0 && enabled { store.removal = nil } }),
                titleVisibility: .visible, presenting: store.removal) { card in
                    Button("取消收藏", role: .destructive) { store.setFavorite(card, to: false) }
                    Button("保留", role: .cancel) {}
                }
            .alert(store.notice?.title ?? "操作失败", isPresented: Binding(
                get: { enabled && store.notice != nil },
                set: { if !$0 && enabled { store.notice = nil } }), presenting: store.notice) { notice in
                    if let (card, desired) = notice.retryFavorite {
                        Button("重试") { store.setFavorite(card, to: desired) }
                    }
                    Button("关闭", role: .cancel) {}
                }
    }
}

private enum WideLayoutKey: EnvironmentKey {
    static let defaultValue = false
}

extension EnvironmentValues {
    var shelfWide: Bool {
        get { self[WideLayoutKey.self] }
        set { self[WideLayoutKey.self] = newValue }
    }
}
