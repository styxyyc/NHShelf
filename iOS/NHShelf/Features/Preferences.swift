import SwiftUI
import UniformTypeIdentifiers
#if os(iOS)
import SafariServices
#endif

extension View {
    @ViewBuilder func preferencesForm() -> some View {
        #if os(iOS)
        self.formStyle(.grouped)
            .contentMargins(.top, 12, for: .scrollContent)
            .listSectionSpacing(16)
        #else
        self.formStyle(.grouped)
        #endif
    }
}

enum PreferencePane: String, CaseIterable, Hashable {
    case account, appearance, icons, browsing, reading, haptics, network, privacy, statistics, recommendations

    var title: String {
        switch self {
        case .account: "书库与账号"
        case .appearance: "外观与导航"
        case .icons: "应用图标"
        case .browsing: "书架与发现"
        case .recommendations: "探索与推荐"
        case .reading: "阅读与手势"
        case .haptics: "触感反馈"
        case .network: "网络与存储"
        case .privacy: "隐私与记录"
        case .statistics: "阅读统计"
        }
    }

    var topic: String {
        switch self {
        case .account: "头像 登录 网站 API Key 账号切换 备份 恢复 恢复码 同步 接续 设备"
        case .appearance: "深色 浅色 主题色 底栏 侧栏 导航栏 折叠 自动收起"
        case .icons: "图标 经典 书脊 翻阅 叠册 精装"
        case .browsing: "封面 网格 布局 排序 双行 隐藏 继续阅读 预加载 自动翻页 标签 详情"
        case .recommendations: "历史 反馈 过滤 排除 兴趣 偏好 学习 喜欢 语言"
        case .reading: "手势 翻页 顺序 条漫 双页 单页 缩放 教学 预载 预加载 裁边 分镜 防疲劳 休息 翻译 嵌字 OCR 字号 页面"
        case .haptics: "触觉 振动 震动 强度 翻页 跳页 收藏"
        case .network: "下载 Wi-Fi 无线 网络 存储 空间 缓存 清理"
        case .privacy: "应用锁 设备锁 密码 Face ID Touch ID 面容 指纹 遮盖 后台 隐私 最近 搜索 记录 无痕 数据 清除"
        case .statistics: "时长 读完 统计"
        }
    }

    var symbol: String {
        switch self {
        case .account: "person.crop.circle"
        case .appearance: "circle.lefthalf.filled"
        case .icons: "app"
        case .browsing: "square.grid.2x2"
        case .recommendations: "sparkles"
        case .reading: "book"
        case .haptics: "waveform"
        case .network: "internaldrive"
        case .privacy: "hand.raised"
        case .statistics: "chart.bar"
        }
    }

    @MainActor @ViewBuilder var view: some View {
        switch self {
        case .account: AccountPreferences()
        case .appearance: AppearancePreferences()
        case .icons: IconPreferences()
        case .browsing: BrowsingPreferences()
        case .recommendations: RecommendationPreferences()
        case .reading: ReadingPreferences()
        case .haptics: HapticPreferences()
        case .network: NetworkPreferences()
        case .privacy: PrivacyPreferences()
        case .statistics: ReadingStatistics()
        }
    }
}

struct PreferenceLabel: View {
    let title: String
    let symbol: String
    var value: String? = nil
    @Environment(\.dynamicTypeSize) private var size

    var body: some View {
        HStack(spacing: 13) {
            Image(systemName: symbol).font(.body)
                .dynamicTypeSize(...DynamicTypeSize.xxxLarge)
                .frame(width: size.isAccessibilitySize ? 36 : 24)
                .foregroundStyle(.primary).accessibilityHidden(true)
            Text(title).layoutPriority(1)
            Spacer(minLength: 0)
            if let value, !size.isAccessibilitySize {
                Text(value).foregroundStyle(.shelfCaption).lineLimit(1)
            }
        }
        .frame(minHeight: 27)
    }
}

#if os(iOS)
/// The navigation drawer reserves an empty title row on compact widths.
/// Place a system search bar in the safe area of the root form instead.
private struct ProfileSearchBar: UIViewControllerRepresentable {
    @Binding var text: String
    @Binding var cancelEditing: (@MainActor () -> Void)?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    // The root path becomes empty while the system back button is still
    // moving across the form. Reveal the field at the end of the actual
    // navigation transition, including an interrupted interactive return.
    final class Controller: UIViewController {
        let bar = UISearchBar()
        var reduceMotion = false

        // Let the native bar report its own intrinsic size as text grows.
        override func loadView() { view = bar }

        override func viewWillAppear(_ animated: Bool) {
            super.viewWillAppear(animated)
            bar.isHidden = animated && navigationController?.transitionCoordinator != nil
            bar.alpha = 1
        }

        override func viewDidAppear(_ animated: Bool) {
            super.viewDidAppear(animated)
            // Do not expose a clear button over the moving back button.
            // Once visible it must accept the first tap, even during the fade.
            let fade = bar.isHidden && animated && !reduceMotion
            bar.isHidden = false
            bar.alpha = fade ? 0 : 1
            if fade {
                UIView.animate(withDuration: 0.12, delay: 0, options: [.allowUserInteraction, .beginFromCurrentState]) {
                    self.bar.alpha = 1
                }
            }
        }
    }

    func makeUIViewController(context: Context) -> Controller {
        let controller = Controller()
        let bar = controller.bar
        bar.searchBarStyle = .minimal
        bar.placeholder = "搜索设置"
        bar.applyShelfHint()
        bar.searchTextField.clearButtonMode = .always
        bar.delegate = context.coordinator
        return controller
    }

    func updateUIViewController(_ controller: Controller, context: Context) {
        let bar = controller.bar
        controller.reduceMotion = reduceMotion
        context.coordinator.search = self
        if bar.text != text && bar.searchTextField.markedTextRange == nil { bar.text = text }
        let cancel = cancelEditing != nil && UIDevice.current.userInterfaceIdiom != .pad
        if bar.showsCancelButton != cancel {
            bar.setShowsCancelButton(cancel, animated: !reduceMotion && bar.window != nil)
        }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, uiViewController: Controller, context: Context) -> CGSize? {
        // Horizontal stacks probe both zero and unbounded widths while
        // adding a sibling. UIKit requires a finite size for measurement.
        guard let width = proposal.width, width.isFinite else { return nil }
        guard width > 0 else { return CGSize(width: 0, height: 56) }
        let size = uiViewController.bar.sizeThatFits(CGSize(width: width, height: 0))
        return CGSize(width: width, height: max(56, size.height))
    }

    final class Coordinator: NSObject, UISearchBarDelegate {
        var search: ProfileSearchBar
        init(_ search: ProfileSearchBar) { self.search = search }
        func searchBarTextDidBeginEditing(_ searchBar: UISearchBar) {
            search.cancelEditing = { [weak self, weak searchBar] in
                guard let searchBar else { return }
                self?.cancel(searchBar)
            }
        }
        func searchBarTextDidEndEditing(_ searchBar: UISearchBar) { search.cancelEditing = nil }
        func searchBar(_ searchBar: UISearchBar, textDidChange text: String) { search.text = text }
        func searchBarSearchButtonClicked(_ searchBar: UISearchBar) { searchBar.resignFirstResponder() }
        func searchBarCancelButtonClicked(_ searchBar: UISearchBar) { cancel(searchBar) }
        private func cancel(_ searchBar: UISearchBar) {
            // Resigning can commit a pending input-method candidate and
            // synchronously call textDidChange. Clear both values afterward.
            searchBar.resignFirstResponder()
            searchBar.text = ""
            search.text = ""
        }
    }
}
#endif

struct PreferencesScreen: View {
    @Environment(Accounts.self) private var accounts
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var typeSize
    @State private var query = ""
    #if os(iOS)
    @Environment(\.horizontalSizeClass) private var sizeClass
    @Environment(\.defaultMinListRowHeight) private var defaultRowHeight
    @Environment(BookNavigation.self) private var navigation
    @State private var shortWide = false
    @State private var cancelEditing: (@MainActor () -> Void)?
    @ScaledMetric(relativeTo: .body) private var closeSize: CGFloat = 44

    private var compactHeader: Bool {
        UIDevice.current.userInterfaceIdiom == .phone || sizeClass == .compact
    }
    private var compactSpacing: Bool { compactHeader || shortWide }
    private var searching: Bool { cancelEditing != nil || !query.isEmpty }
    #else
    @FocusState private var focused: Bool
    private var compactSpacing: Bool { false }
    private var shortWide: Bool { false }
    private var searching: Bool { focused || !query.isEmpty }
    #endif

    private var accountInsets: CGFloat? {
        compactSpacing && !typeSize.isAccessibilitySize ? 10 : nil
    }

    private var settingInsets: CGFloat? {
        shortWide && !typeSize.isAccessibilitySize ? 8 : nil
    }

    @ViewBuilder private var results: some View {
        let term = query.trimmingCharacters(in: .whitespacesAndNewlines)
        let recent = store.privateMode ? [] : store.recentPanes.compactMap(PreferencePane.init(rawValue:))
        let matches = PreferencePane.allCases.filter { page in
            (!store.privateMode || (page != .statistics && page != .recommendations)) &&
            (term.isEmpty || (page.title + " " + page.topic).localizedStandardContains(term))
        }
        if term.isEmpty && !recent.isEmpty {
            Section("最近使用") {
                ForEach(recent, id: \.self) { item in
                    NavigationLink(value: item) { PreferenceLabel(title: item.title,symbol: "clock.arrow.circlepath") }
                        .accessibilityIdentifier("settings-recent-" + item.rawValue)
                }
            }
        }
        let folders = term.isEmpty || "挂载文件夹 目录 重新授权".localizedStandardContains(term)
        if matches.isEmpty && !folders {
            ContentUnavailableView.search(text: term)
        } else {
            Section {
                ForEach(matches, id: \.self) { item in
                    NavigationLink(value: item) { PreferenceLabel(title: item.title,symbol: item.symbol) }
                        .accessibilityIdentifier("settings-result-" + item.rawValue)
                }
                if folders {
                    NavigationLink(value: Route.folders) { PreferenceLabel(title:"挂载文件夹",symbol:"folder") }
                        .accessibilityIdentifier("settings-result-folders")
                }
            } header: {
                // With a large keyboard and large type in a small window,
                // reserve the first visible row for the actual result.
                if term.isEmpty { Text("所有设置") }
                else if !compactSpacing || !typeSize.isAccessibilitySize { Text("搜索结果") }
            }
        }
    }

    @ViewBuilder private var home: some View {
        let options = store.options
        Section {
            NavigationLink(value: PreferencePane.account) {
                HStack(spacing: 13) {
                    ProfileAvatar(side: 50)
                    VStack(alignment: .leading, spacing: 4) {
                        #if DEBUG || os(macOS)
                        Text(accounts.name ?? (store.profile == .demo ? "演示书库" : "在线书库")).font(.headline).lineLimit(2)
                        #else
                        Text(accounts.name ?? "在线书库").font(.headline).lineLimit(2)
                        #endif
                        Text(store.profile == .guest ? "访客 · 连接账号" : "管理书库与账号")
                            .font(.subheadline).foregroundStyle(.shelfCaption)
                    }
                    Spacer()
                    if accounts.switching { ProgressView().controlSize(.small) }
                }.padding(.vertical, accountInsets == nil ? 5 : 2)
            }
            .listRowInsets(.vertical, accountInsets)
            .accessibleMenu {
                Button(store.privateMode ? "退出隐私模式" : "开启隐私模式", systemImage: "eye.slash") {
                    store.privateMode.toggle()
                }.accessibilityIdentifier("profile-private")
                if accounts.access.enabled {
                    Button("立即锁定", systemImage: "lock") { accounts.access.lockNow() }
                }
            }
            .accessibilityIdentifier("preferences-account")
            let counts = store.library.summary
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8),
                                     count: typeSize.isAccessibilitySize ? 2 : 4), spacing: 12) {
                if !store.privateMode { shortcut(.active, count: counts.active) }
                else {
                    Button { store.privateMode = false } label: {
                        VStack(spacing: 4) {
                            Image(systemName: "eye.slash").font(.title3)
                            Text("退出隐私").font(.subheadline)
                        }.frame(maxWidth: .infinity, minHeight: 44)
                    }.buttonStyle(.plain).accessibilityIdentifier("exit-private")
                }
                shortcut(.favorites, count: counts.favorites)
                shortcut(.later, count: counts.later)
                shortcut(.bookmarks, count: counts.marked)
            }.padding(.vertical, accountInsets == nil ? 6 : 3)
            .listRowInsets(.vertical, accountInsets)
        }
        Section {
            link(.appearance, "circle.lefthalf.filled", options.appearance)
            link(.browsing, "square.grid.2x2", options.layout.rawValue)
            if !store.privateMode { link(.recommendations, "sparkles", "\(store.library.explore.options.batchSize) 本") }
            link(.reading, "book", store.library.settings.mode.rawValue)
            link(.haptics, "waveform", options.haptics ? "\(Int((options.hapticStrength * 100).rounded()))%" : "关闭")
        }
        Section {
            if !store.privateMode { link(.statistics, "chart.bar") }
            NavigationLink(value: Route.folders) {
                PreferenceLabel(title: "挂载文件夹", symbol: "folder",
                                value: store.library.folders.isEmpty ? nil : String(store.library.folders.count))
            }.listRowInsets(.vertical, settingInsets)
                .accessibilityIdentifier("preferences-folders")
            link(.network, "internaldrive")
            link(.privacy, "hand.raised", store.privateMode ? "隐私模式中" : accounts.access.enabled ? "已启用锁" : nil)
        } footer: {
            let version = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? ""
            Text("NHshelf \(version)").font(.caption).foregroundStyle(.shelfCaption)
                .frame(maxWidth: .infinity).padding(.top, 6)
                .accessibilityIdentifier("preferences-version")
        }
    }

    private var settings: some View {
        Form {
            if searching { results }
            else { home }
        }
        .preferencesForm()
    }

    @ViewBuilder private var searchableSettings: some View {
        #if os(iOS)
        // Keep a single system search field as the window changes size.
        // A navigation drawer can reserve an empty title on a phone and
        // move underneath the iPad tab strip when the keyboard retracts.
        settings
            .environment(\.defaultMinListRowHeight,
                         settingInsets != nil && !searching ? 47 : defaultRowHeight)
            .safeAreaInset(edge: .top, spacing: 0) {
                HStack(spacing: 0) {
                    ProfileSearchBar(text: $query, cancelEditing: $cancelEditing)
                        .frame(maxWidth: .infinity)
                    // The system bar on iPad has a text clear key but no
                    // separate exit. Match the phone while editing only.
                    if UIDevice.current.userInterfaceIdiom == .pad, let cancelEditing {
                        let side = max(44, closeSize.rounded(.up))
                        Button(action: cancelEditing) {
                            Image(systemName: "xmark").font(.body.weight(.medium))
                                .frame(width: side, height: side).contentShape(Circle())
                        }
                        .buttonStyle(.plain).shelfGlass(Circle())
                        .accessibilityLabel("关闭").accessibilityHint("结束设置搜索并清空输入")
                        // Match the native form margin in a narrow iPad window.
                        .padding(.trailing, sizeClass == .compact ? 16 : 20)
                    }
                }
                .opacity(navigation.path.isEmpty ? 1 : 0)
                .transaction { $0.animation = nil }
                .background(Color(uiColor: .systemGroupedBackground).ignoresSafeArea(edges: .top))
            }
            .compactTitle()
            // Keep the same top inset when switching between the iPad tab
            // strip and sidebar. Changing toolbar visibility while rotating
            // can add or drop an entire navigation row after returning.
            .toolbar(compactHeader ? .hidden : .visible, for: .navigationBar)
            .onGeometryChange(for: Bool.self) { geometry in
                geometry.size.width >= 680 && geometry.size.height < 860 && geometry.size.height >= 600
            } action: { shortWide = $0 }
        #else
        settings.searchable(text: $query, placement: .shelfSearch, prompt: "搜索设置")
            .searchFocused($focused)
        #endif
    }

    var body: some View {
        searchableSettings
        .task(id: store.identity) { await store.refreshAvatar() }
        .navigationDestination(for: PreferencePane.self) { pane in
            pane.view.preferencesForm().navigationTitle(pane.title).compactTitle()
                .onAppear { store.rememberPane(pane.rawValue) }
        }
    }

    private func link(_ page: PreferencePane, _ symbol: String, _ value: String? = nil) -> some View {
        NavigationLink(value: page) {
            PreferenceLabel(title: page.title, symbol: symbol, value: value)
        }
        .listRowInsets(.vertical, settingInsets)
        .accessibilityIdentifier("preferences-" + page.rawValue)
    }

    private func shortcut(_ section: ShelfSection, count: Int) -> some View {
        Button { store.showShelf(section) } label: {
            VStack(spacing: 4) {
                Text(count.formatted()).font(.title3.weight(.semibold)).monospacedDigit()
                Text(section.rawValue).font(.subheadline).foregroundStyle(.shelfCaption)
            }.frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(.plain).accessibilityLabel(section.rawValue).accessibilityValue("\(count) 本")
        .accessibilityIdentifier("shortcut-" + section.rawValue)
    }
}

private struct ProfileAvatar: View {
    @Environment(ShelfStore.self) private var store
    let side: CGFloat

    var body: some View {
        Group {
            if store.profile.signedIn, let bitmap = store.avatar {
                Image(decorative: bitmap, scale: 1).resizable().interpolation(.high).scaledToFill()
            } else {
                Image(systemName: store.profile.signedIn ? "person.fill" : "books.vertical")
                    .font(.title2).dynamicTypeSize(...DynamicTypeSize.xxxLarge).foregroundStyle(.tint)
            }
        }
        .frame(width: side, height: side)
        .background(.tint.opacity(0.08))
        .clipShape(Circle())
        .accessibilityHidden(true)
    }
}

private struct AvatarSection: View {
    @Environment(ShelfStore.self) private var store
    @State private var editing = false
    static let settings = URL(string: "https://nhentai.net/user/settings")!

    var body: some View {
        Section {
            HStack(spacing: 14) {
                ProfileAvatar(side: 64)
                VStack(alignment: .leading, spacing: 5) {
                    #if os(iOS)
                    Button("更改网站头像") { editing = true }
                        .buttonStyle(.borderless).accessibilityIdentifier("avatar-edit")
                    #else
                    Link("更改网站头像", destination: Self.settings)
                    #endif
                    if let error = store.avatarError {
                        Text(error).font(.caption).foregroundStyle(.secondary)
                    } else {
                        Text(store.avatar == nil ? "网站头像" : "已同步网站头像")
                            .font(.caption).foregroundStyle(.secondary)
                            .accessibilityIdentifier("avatar-status")
                    }
                }
                Spacer(minLength: 0)
                if store.loadingAvatar { ProgressView().controlSize(.small) }
                else {
                    Button { Task { await store.refreshAvatar(force: true) } } label: {
                        Label("刷新头像", systemImage: "arrow.clockwise").labelStyle(.iconOnly)
                            .frame(minWidth: 44, minHeight: 44)
                    }.buttonStyle(.borderless).accessibilityIdentifier("avatar-refresh")
                }
            }
            .padding(.vertical, 4)
            #if os(iOS)
            .background {
                WebsiteSettingsPresenter(show: $editing) {
                    Task { await store.refreshAvatar(force: true) }
                }.frame(width: 0, height: 0)
            }
            #endif
        } footer: {
            Text("在官网设置中登录同一账号并更换头像，返回后会自动刷新。")
        }
        .task { await store.refreshAvatar() }
    }
}

#if os(iOS)
// Avatar uploads require a website session. Present Safari modally with no
// bridge, credential injection or access to the website's form data.
private struct WebsiteSettingsPresenter: UIViewControllerRepresentable {
    @Binding var show: Bool
    let onClose: () -> Void

    final class Presenter: UIViewController, SFSafariViewControllerDelegate, UIAdaptivePresentationControllerDelegate {
        var finish: (() -> Void)?
        private func closed() {
            let action = finish
            finish = nil
            action?()
        }
        nonisolated func safariViewControllerDidFinish(_ controller: SFSafariViewController) {
            Task { @MainActor [weak self] in self?.closed() }
        }
        func presentationControllerDidDismiss(_ presentationController: UIPresentationController) { closed() }
    }

    func makeUIViewController(context: Context) -> Presenter { Presenter() }
    func updateUIViewController(_ presenter: Presenter, context: Context) {
        guard show, presenter.finish == nil, presenter.viewIfLoaded?.window != nil,
              presenter.presentedViewController == nil else { return }
        presenter.finish = { show = false; onClose() }
        let browser = SFSafariViewController(url: AvatarSection.settings)
        browser.delegate = presenter
        presenter.present(browser, animated: true)
        browser.presentationController?.delegate = presenter
    }
}
#endif

private struct AccountPreferences: View {
    @Environment(Accounts.self) private var accounts
    @Environment(ShelfStore.self) private var store
    @State private var entering = false
    @State private var logout = false
    @State private var removing: Account?
    @State private var showingBackup = false
    var body: some View {
        Form {
            if store.profile.signedIn { AvatarSection().disabled(accounts.switching) }
            Section {
                #if DEBUG || os(macOS)
                LabeledContent("当前书库", value: store.profile == .demo ? "演示书库" : "在线书库")
                #else
                LabeledContent("当前书库", value: "在线书库")
                #endif
                if let name = accounts.name { LabeledContent("账号", value: name) }
                if let problem = accounts.problem, !entering { Text(problem).foregroundStyle(.red) }
                if accounts.switching { ProgressView() }
                #if DEBUG || os(macOS)
                if store.profile == .demo {
                    Button("切换到在线书库") { Task { await accounts.chooseOnline() } }
                        .accessibilityIdentifier("go-online")
                } else {
                    Button("切换到演示书库") { Task { await accounts.chooseDemo() } }
                    if store.profile.signedIn {
                        Button("退出登录", role: .destructive) { logout = true }
                    }
                }
                #else
                if store.profile.signedIn { Button("退出登录", role: .destructive) { logout = true } }
                #endif
            } footer: {
                #if DEBUG || os(macOS)
                Text("演示、访客和每个账号分别保存书架、下载、挂载目录与阅读方案。外观和设备偏好在本机共用。")
                #else
                Text("访客和每个账号分别保存书架、下载、挂载目录与阅读方案。外观和设备偏好在本机共用。")
                #endif
            }.disabled(accounts.switching)
            Section {
                ForEach(accounts.savedAccounts, id: \.id) { account in
                    let current = store.profile == .account(account.id)
                    HStack {
                        VStack(alignment: .leading) {
                            Text(account.username)
                            Text("ID \(account.id)").font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        if current { Label("当前", systemImage: "checkmark").foregroundStyle(.secondary) }
                        else {
                            Button("切换") { Task { await accounts.switchAccount(account.id) } }
                                .buttonStyle(.borderless)
                        }
                        Button(role: .destructive) { removing = account } label: {
                            Label("移除账号", systemImage: "minus.circle").labelStyle(.iconOnly)
                        }.buttonStyle(.borderless)
                    }
                }
                Button { entering = true } label: { Label("添加或更新账号", systemImage: "person.badge.plus") }
                    .accessibilityIdentifier("add-account")
            } header: { Text("账号管理") } footer: {
                Text("切换账号会同时切换书库和备份目录。移除登录信息会保留该账号的本机书库和已有备份。")
            }.disabled(accounts.switching)
            Section {
                Button("备份与恢复") { showingBackup = true }
                    .accessibilityIdentifier("portable-library")
                NavigationLink("设备间同步") { SyncSettings(sync: store.readingSync) }
                    .accessibilityIdentifier("preferences-sync")
            } footer: {
                Text("备份保留书库和导入副本。设备间同步只合并选定记录，需单独开启。")
            }
        }
        .onAppear { accounts.reloadAccounts() }
        .confirmationDialog("从本机移除这个账号？", isPresented: Binding(
            get: { removing != nil }, set: { if !$0 { removing = nil } }), presenting: removing) { account in
            Button("移除 " + account.username, role: .destructive) { Task { await accounts.forget(account.id) } }
            Button("取消", role: .cancel) {}
        }
        .sheet(isPresented: $showingBackup) { BackupSheet() }
        .sheet(isPresented: $entering) { LoginSheet() }
        .confirmationDialog("退出登录？", isPresented: $logout, titleVisibility: .visible) {
            Button("退出登录", role: .destructive) { Task { await accounts.logout() } }
            Button("取消", role: .cancel) {}
        }
    }
}

private struct LoginSheet: View {
    @Environment(Accounts.self) private var accounts
    @Environment(\.dismiss) private var dismiss
    @State private var input = ""
    @State private var webLogin = false
    var body: some View {
        NavigationStack {
            Form {
                Section {
                    #if os(iOS)
                    Button("账号密码登录") { input = ""; accounts.problem = nil; webLogin = true }
                        .accessibilityIdentifier("website-login")
                    #else
                    Link("在官网用账号密码登录", destination: URL(string: "https://nhentai.net/user/settings#apikeys")!)
                    #endif
                } footer: {
                    Text("在应用内的官网页面完成验证，创建 API Key 后会自动识别、验证并保存。NHshelf 不保存官网密码。")
                }
                Section {
                    SecureField("已有 API Key，可手动输入", text: $input).normalTextEntry()
                } footer: {
                    Text("验证后存入本机钥匙串，并随书库加密备份。仅用于原站 API。")
                }
                if let problem = accounts.problem { Text(problem).foregroundStyle(.red) }
                if accounts.switching { ProgressView() }
            }
            .navigationTitle("连接账号").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { input = ""; accounts.problem = nil; dismiss() }.disabled(accounts.switching)
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("连接") {
                        let value = input
                        input = ""
                        Task { await accounts.connect(value) }
                    }.disabled(input.isEmpty || accounts.switching)
                }
            }
        }
        .presentationDetents([.medium, .large])
        #if os(iOS)
        .fullScreenCover(isPresented: $webLogin) { OfficialLogin() }
        #endif
        .interactiveDismissDisabled(accounts.switching)
        .onDisappear { input = ""; accounts.problem = nil }
    }
}


