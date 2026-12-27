import SwiftUI
import UniformTypeIdentifiers

#if os(iOS)
extension UISearchBar {
    // Use only on the three search bars we provide. Preserve the system
    // font, clear button, magnifier and input method, including marked text.
    private static let hintInk = UIColor { traits in
        UIColor.label.resolvedColor(with: traits)
            .withAlphaComponent(traits.accessibilityContrast == .high ? 0.86 : 0.62)
    }

    func applyShelfHint() {
        guard let prompt = placeholder, !prompt.isEmpty else { return }
        let styled = NSAttributedString(string: prompt, attributes: [.foregroundColor: Self.hintInk])
        if searchTextField.attributedPlaceholder != styled {
            searchTextField.attributedPlaceholder = styled
        }
    }
}

/// SwiftUI resolves the navigation drawer's prompt to a plain string.
/// Style only the matching search bar on the current navigation item.
private struct DrawerHint: UIViewControllerRepresentable {
    let prompt: String

    final class Controller: UIViewController {
        var prompt = ""
        override func viewDidLayoutSubviews() {
            super.viewDidLayoutSubviews()
            guard let bar = navigationController?.topViewController?.navigationItem.searchController?.searchBar,
                  bar.placeholder == prompt else { return }
            bar.applyShelfHint()
        }
    }

    func makeUIViewController(context: Context) -> Controller { Controller() }
    func updateUIViewController(_ controller: Controller, context: Context) {
        guard controller.prompt != prompt else { return }
        controller.prompt = prompt
        controller.viewIfLoaded?.setNeedsLayout()
    }
}
#endif

private struct CollectionSearch: ViewModifier {
    @Environment(\.shelfWide) private var wide
    @Binding var text: String
    let full: String
    let short: String

    func body(content: Content) -> some View {
        let prompt = wide ? full : short
        content.searchable(text: $text, placement: .shelfSearch, prompt: Text(verbatim: prompt))
            #if os(iOS)
            .background { DrawerHint(prompt: prompt).allowsHitTesting(false) }
            #endif
    }
}

struct LibraryScreen: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var typeSize
    @Environment(\.scenePhase) private var phase
    @State private var queries = [ShelfSection: String]()
    @State private var collapsedBookmarks = Set<BookID>()
    @State private var historyDate: Date?
    @State private var viewports = Dictionary(uniqueKeysWithValues: ShelfSection.allCases.map { ($0, ShelfViewport()) })
    private var query: String { queries[section] ?? "" }
    private var searchText: Binding<String> {
        let key = section
        return Binding(get: { queries[key] ?? "" }, set: { queries[key] = $0 })
    }
    private func style(_ page: ShelfSection) -> ShelfStyle {
        store.collection.style(for: page, defaults: store.options)
    }
    private func choice<T>(_ path: WritableKeyPath<ShelfStyle, T>, for page: ShelfSection) -> Binding<T> {
        Binding(get: { style(page)[keyPath: path] }, set: { value in
            var updated = style(page)
            updated[keyPath: path] = value
            if page == .favorites, updated.sort != style(page).sort {
                store.favoriteVisitOrder = nil
                if updated.sort == .recent && store.options.autoSyncFavorites { Task { await store.syncFavorites(manual: true) } }
            }
            store.setShelfStyle(updated, for: page)
        })
    }
    @Environment(BookNavigation.self) private var navigation
    private var selecting: Bool { navigation.selecting }
    private var split: Bool { navigation.sideBySide && navigation.selected != nil }
    @State private var selection = Set<BookID>()
    @State private var confirmUnread = false

    private var section: ShelfSection { store.collection.shelfSection ?? .active }
    private var selectedSection: Binding<ShelfSection> {
        Binding(get: { section }, set: { value in
            guard value != section, !selecting else { return }
            store.library.shelfSection = value
            store.persist()
        })
    }

    private func items(in page: ShelfSection) -> [Entry] {
        guard !store.privateMode || (page != .history && page != .active) else { return [] }
        let settings = style(page)
        let entries = store.collection.shelf(page, folder: store.selectedFolder, query: queries[page] ?? "",
                                           sort: settings.sort, pinnedFavorites: store.favoriteVisitOrder)
        let day = page == .history ? historyDate : nil
        let filtered = day == nil && settings.filter == .all ? entries : entries.filter { item in
            if let day {
                guard let date = item.lastRead, Calendar.current.isDate(day, inSameDayAs: date) else { return false }
            }
            return settings.filter.matches(item)
        }
        return settings.collapseVersions == true && !selecting ? store.collection.folded(filtered) : filtered
    }

    var body: some View {
        let entries = items(in: section)
        VStack(spacing: 0) {
            let picker = Picker("书架", selection: selectedSection) {
                ForEach(ShelfSection.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }
            Group {
                if typeSize.isAccessibilitySize { picker.pickerStyle(.menu) }
                else { picker.pickerStyle(.segmented) }
            }
            .disabled(selecting)
            .padding(.horizontal, 18).padding(.vertical, 6)
            .accessibilityIdentifier("shelf-sections")
            #if os(iOS)
            TabView(selection: selectedSection) {
                ForEach(selecting ? [section] : ShelfSection.allCases, id: \.self) { page in
                    shelfPage(page, entries: page == section ? entries : items(in: page))
                        .tag(page)
                }
            }
            .tabViewStyle(.page(indexDisplayMode: .never))
            #else
            shelfPage(section, entries: entries)
            #endif
        }
        .navigationTitle("书架").compactTitle()
        .onAppear {
            if store.showMountManager {
                store.showMountManager = false
                navigation.path.append(Route.folders)
            }
        }
        .onChange(of: store.importRevision) { _, _ in
            finishSelection()
            selectedSection.wrappedValue = .device
            queries[.device] = nil
        }
        .onChange(of: store.privateMode) { _, _ in
            queries.removeAll()
            historyDate = nil
            collapsedBookmarks.removeAll()
            viewports = Dictionary(uniqueKeysWithValues: ShelfSection.allCases.map { ($0, ShelfViewport()) })
        }
        .onChange(of: section) { _, _ in if !selecting { selection.removeAll() } }
        .modifier(CollectionSearch(text: searchText, full: "标题、作者、标签或编号", short: "搜索书架"))
        .task(id: section) {
            if section == .favorites { await store.syncFavorites() }
            if section == .device { await store.refreshFolders(manual: false) }
        }
        .onChange(of: phase) { _, value in
            if value == .active && section == .device && store.collection.lastTab == HomeTab.shelf.rawValue {
                Task { await store.refreshFolders(manual: false) }
            }
        }
        .toolbar {
            ToolbarItem(placement: .navigation) {
                if selecting {
                    Button("取消") { finishSelection() }.tint(.primary)
                } else if !entries.isEmpty {
                    Button("选择") {
                        store.navigationCollapsed = false
                        navigation.selecting = true
                    }.tint(.primary).accessibilityIdentifier("select-books")
                }
            }
            if split { ToolbarSpacer(.fixed, placement: .navigation) }
            ToolbarItem(placement: split ? .navigation : .automatic) {
                if store.syncing || store.indexing {
                    ProgressView().controlSize(.small).accessibilityIdentifier("shelf-syncing")
                }
            }
            ToolbarItem(placement: split ? .navigation : .automatic) {
                if selecting {
                    Button(selection.count == entries.count ? "取消全选" : "全选") {
                        selection = selection.count == entries.count ? [] : Set(entries.map(\.card.id))
                    }
                } else {
                    Menu {
                        if section != .bookmarks && section != .history {
                            Picker("浏览方式", selection: choice(\.layout, for: section)) {
                                ForEach(CoverLayout.allCases, id: \.self) { layout in
                                    Label(layout.rawValue, systemImage: layout.symbol).tag(layout)
                                }
                            }.pickerStyle(.inline)
                        }
                        if section == .device {
                            NavigationLink(value: Route.fileReview) {
                                Label("检查重复与失效文件", systemImage: "doc.on.doc")
                            }.accessibilityIdentifier("shelf-file-review")
                        }
                        NavigationLink(value: Route.lists) {
                            Label("书单", systemImage: "text.book.closed")
                        }.accessibilityIdentifier("shelf-lists")
                        if store.collection.versionGraph?.works.isEmpty == false {
                            Toggle("折叠同一作品", isOn: Binding(get: { style(section).collapseVersions == true }, set: {
                                choice(\.collapseVersions, for: section).wrappedValue = $0
                            }))
                        }
                        if section == .favorites || section == .later {
                            Button {
                                if let item = entries.randomElement() { store.read(item.card) }
                            } label: { Label("随机读一本", systemImage: "shuffle") }.disabled(entries.isEmpty)
                        }
                        if section == .history {
                            Button {
                                historyDate = historyDate == nil ? Date() : nil
                            } label: { Label(historyDate == nil ? "按日期查看" : "全部日期", systemImage: "calendar") }
                        }
                        Menu("筛选", systemImage: "line.3.horizontal.decrease") {
                            Picker("阅读与收藏", selection: choice(\.filter, for: section)) {
                                ForEach(ShelfStyle.availableFilters(hidingReading: store.privateMode), id: \.self) { filter in Text(filter.rawValue).tag(filter) }
                            }
                        }
                    } label: {
                        Label("浏览方式", systemImage: section == .bookmarks || section == .history ?
                              "ellipsis.circle" : style(section).layout.symbol)
                    }.tint(.primary).accessibilityIdentifier("layout-options")
                }
            }
            ToolbarItem(placement: split ? .navigation : .automatic) { if !selecting { ImportMenu().tint(.primary) } }
            if selecting { batchActions(entries) }
        }
        .confirmationDialog("将所选作品标为未读？", isPresented: $confirmUnread, titleVisibility: .visible) {
            Button("标为未读", role: .destructive) {
                for card in entries.map(\.card) where selection.contains(card.id) { store.setRead(card, finished: false) }
                finishSelection()
            }
            Button("取消", role: .cancel) {}
        } message: { Text("清除所选作品的阅读位置和历史，保留书签、收藏和文件。") }
    }

    private func shelfPage(_ page: ShelfSection, entries: [Entry]) -> some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 14) {
                header(entries, section: page)
                if store.privateMode && (page == .history || page == .active) {
                    ContentUnavailableView("隐私模式已隐藏最近阅读", systemImage: "eye.slash")
                } else if entries.isEmpty {
                    empty(page)
                } else if !selecting && (page == .bookmarks || page == .history) {
                    ForEach(entries, id: \.card.id) { item in historyRow(item, section: page).shelfTarget(item.card.id.key) }
                } else {
                    let cards = entries.map(\.card)
                    BookGrid(cards: cards, selection: selecting ? $selection : nil, shelfLayout: style(page).layout,
                             source: page == .later ? ReadingSequence(cards) : nil)
                }
            }.padding(.vertical, 6)
        }
        .accessibilityHidden(page != section)
        .scrollDismissesKeyboard(.immediately)
        .modifier(RememberShelf(page: page, keys: entries.map(\.card.id.key), active: page == section,
                                temporary: (queries[page] ?? "") + (page == .history ? historyDate?.description ?? "" : "")
                                + (page == .device ? store.selectedFolder ?? "" : ""),
                                layout: style(page).layout, viewport: viewports[page]!, privateSession: store.privateMode))
        .refreshable {
            guard page == section else { return }
            if page == .device { await store.refreshFolders(manual: true) }
            else if page == .favorites { await store.syncFavorites(manual: true) }
        }
        .followsNavigationPreference(enabled: page == section && !selecting)
    }

    private func header(_ entries: [Entry], section: ShelfSection) -> some View {
        return VStack(alignment: .leading, spacing: 12) {
            if section == .history && historyDate != nil {
                HStack {
                    DatePicker("阅读日期", selection: Binding(get: { historyDate ?? Date() }, set: { historyDate = $0 }),
                               in: ...Date(), displayedComponents: .date)
                    Button("全部") { historyDate = nil }
                }
            }
            if style(section).filter != .all {
                Button { choice(\.filter, for: section).wrappedValue = .all } label: {
                    Label(style(section).filter.rawValue, systemImage: "xmark.circle.fill")
                }.disabled(selecting)
            }
            if section == .device && !selecting {
                LocalActions()
                if !store.collection.folders.isEmpty {
                    ScrollView(.horizontal) {
                        HStack(spacing: 10) {
                            folderChip("全部来源", id: nil)
                            ForEach(store.collection.folders) { folder in folderChip(folder.name, id: folder.id) }
                        }
                    }.scrollIndicators(.hidden)
                }
                if !store.folderErrors.isEmpty {
                    NavigationLink(value: Route.folders) {
                        Label("有文件夹无法访问，查看授权", systemImage: "exclamationmark.triangle")
                            .font(.subheadline).foregroundStyle(.orange)
                    }
                }
            }
            HStack {
                Text(selecting ? "已选 \(selection.count) 本" : "\(entries.count) 本")
                    .font(.subheadline.weight(.medium)).monospacedDigit().foregroundStyle(.shelfCaption)
                    .accessibilityIdentifier("shelf-count")
                Spacer()
                if !selecting {
                    Menu {
                        Picker("排序", selection: choice(\.sort, for: section)) {
                            ForEach(ShelfStyle.availableOrders(for: section, hidingReading: store.privateMode), id: \.self) { Text($0.rawValue).tag($0) }
                        }.pickerStyle(.inline)
                    } label: {
                        Label(style(section).sort.rawValue, systemImage: "arrow.up.arrow.down")
                            .font(.subheadline.weight(.medium)).frame(minHeight: 44)
                    }.accessibilityIdentifier("shelf-sort")
                }
            }
        }.padding(.horizontal, 18)
    }

    private func folderChip(_ title: String, id: String?) -> some View {
        let selected = store.selectedFolder == id
        return Button { store.selectedFolder = id } label: {
            Label(title, systemImage: id == nil ? "square.stack" : "folder")
                .font(.caption.weight(.medium)).lineLimit(1)
                .foregroundStyle(selected ? ShelfTint.link : .muted)
                .padding(.horizontal, 12).padding(.vertical, 9)
                .background((selected ? store.options.accent.color : Color.secondary).opacity(0.08), in: Capsule())
                .frame(minHeight: 44).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }

    @ViewBuilder private func empty(_ section: ShelfSection) -> some View {
        if section == self.section && !query.isEmpty { ContentUnavailableView.search(text: query) }
        else {
            let hint: (String, String) = switch section {
            case .active: ("book", "读过的作品会在这里保留进度。")
            case .favorites: ("heart", "轻点封面上的心形，收藏喜欢的作品。")
            case .later: ("clock", "在详情中点「加入待读」，或长按封面添加。")
            case .device: ("folder", "导入本机副本，或挂载已有的漫画文件夹。")
            case .bookmarks: ("bookmark", "阅读时轻点书签，或长按图片添加。")
            case .history: ("clock.arrow.circlepath", "开启记录后，最近读过的作品会显示在这里。")
            }
            ContentUnavailableView {
                Label("暂无\(section.rawValue)作品", systemImage: hint.0)
            } description: { Text(hint.1) } actions: {
                if section != .device { Button("去发现") { store.select(.discover) }.buttonStyle(.bordered) }
            }
        }
    }

    private func historyRow(_ item: Entry, section: ShelfSection) -> some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack {
                Button { store.read(item.card) } label: {
                    BookRow(card: item.card, detail: !store.privateMode && item.page > 0 ? "第 \(item.page) 页，共 \(item.card.pageCount) 页" : item.card.subtitle,
                            progress: !store.privateMode && store.options.showProgress ? item : nil)
                }.buttonStyle(.plain).bookActions(item.card)
                if !store.privateMode, let date = item.lastRead {
                    Text(date, format: .dateTime.month().day()).font(.caption).foregroundStyle(.secondary)
                }
                NavigationLink(value: Route.book(item.card)) { ShelfIcon("info.circle") }.accessibilityLabel("查看详情")
            }
            if section == .bookmarks {
                Button {
                    if !collapsedBookmarks.insert(item.card.id).inserted { collapsedBookmarks.remove(item.card.id) }
                } label: {
                    Label("\(item.bookmarks.count) 个书签", systemImage: collapsedBookmarks.contains(item.card.id) ?
                          "chevron.forward" : "chevron.down").font(.subheadline).frame(minHeight: 44)
                }
            }
            if section == .bookmarks && !collapsedBookmarks.contains(item.card.id) {
                ScrollView(.horizontal) {
                    LazyHStack {
                        ForEach(item.bookmarks.sorted(), id: \.self) { page in
                            Button { store.read(item.card, at: page) } label: {
                                Label("第 \(page) 页", systemImage: "bookmark.fill")
                            }
                            .buttonStyle(.bordered).buttonBorderShape(.capsule)
                            .accessibleMenu {
                                Button("移除书签", role: .destructive) { store.bookmark(item.card, page: page) }
                            }
                        }
                    }
                }.scrollIndicators(.hidden)
            }
            Divider()
        }.padding(.horizontal, 18)
    }

    private var selectionPlacement: ToolbarItemPlacement {
        #if os(iOS)
        .bottomBar
        #else
        .automatic
        #endif
    }

    @ToolbarContentBuilder private func batchActions(_ entries: [Entry]) -> some ToolbarContent {
        let selected = entries.map(\.card).filter { selection.contains($0.id) }
        let downloadable = selected.filter { $0.id.folder == nil && store.collection[$0.id]?.downloaded != true }
        ToolbarItem(placement: selectionPlacement) {
            Button(section == .later ? "移出待读" : "加入待读") {
                for card in selected { store.later(card, add: section != .later) }
                finishSelection()
            }.tint(.primary).disabled(selected.isEmpty)
            .accessibilityIdentifier("batch-later")
        }
        ToolbarItem(placement: selectionPlacement) {
            Button("下载") {
                for card in downloadable { store.enqueue(card) }
                finishSelection()
            }.tint(.primary).disabled(downloadable.isEmpty)
            .accessibilityIdentifier("batch-download")
        }
        ToolbarItem(placement: selectionPlacement) {
            Button {
                store.listRequest = ListRequest(cards: selected)
                finishSelection()
            } label: { Label("加入书单", systemImage: "text.badge.plus") }
            .tint(.primary).disabled(selected.isEmpty).accessibilityIdentifier("batch-lists")
        }
        if section == .device || !store.privateMode {
            ToolbarItem(placement: selectionPlacement) {
                Menu(section == .device ? "更多" : "进度") {
                    if section == .device {
                        let editable = selected.filter { $0.id.onDeviceOnly }
                        Button("编辑展示信息") {
                            store.editFiles = ListRequest(cards: editable)
                            finishSelection()
                        }.disabled(editable.isEmpty).accessibilityIdentifier("batch-metadata")
                    }
                    if !store.privateMode {
                        Button("标为读完") {
                            for card in selected { store.setRead(card, finished: true) }
                            finishSelection()
                        }.disabled(selected.contains { $0.pageCount == 0 })
                        Button("标为未读", role: .destructive) { confirmUnread = true }
                    }
                }.tint(.primary).disabled(selected.isEmpty).accessibilityIdentifier("batch-reading")
            }
        }
    }

    private func finishSelection() { navigation.selecting = false; selection.removeAll() }
}
struct ImportMenu: View {
    @Environment(ShelfStore.self) private var store
    var inline = false
    @State private var presenting = false
    @State private var picking: MountPicker?
    private enum Mode { case files, folder }
    @State private var mode = Mode.files

    var body: some View {
        Menu {
            Button { mode = .files; presenting = true } label: { Label("导入图片或压缩包", systemImage: "doc") }
            Button { mode = .folder; presenting = true } label: { Label("导入图片文件夹", systemImage: "folder") }
            if !inline {
                Divider()
                Button { picking = .add } label: { Label("挂载文件夹", systemImage: "folder.badge.plus") }
                Button { picking = .archive } label: { Label("挂载单本压缩包", systemImage: "doc.zipper") }
                #if os(iOS)
                Button { picking = .importArchive } label: { Label("兼容导入单本（保存副本）", systemImage: "square.and.arrow.down") }
                #endif
                NavigationLink(value: Route.folders) { Label("管理挂载", systemImage: "folder.badge.gearshape") }
            }
        } label: {
            if store.importing || store.indexing { ProgressView().controlSize(.small) }
            else if inline { Label("导入文件", systemImage: "square.and.arrow.down").frame(minHeight: 44).fixedSize() }
            else { Label("导入或挂载", systemImage: "plus") }
        }
        .disabled(store.importing || store.indexing)
        .accessibilityIdentifier(inline ? "import-inline" : "import")
        .mountPicker($picking) { kind, result in
            switch result {
            case .success(let root):
                Task {
                    if kind.asCopy { await store.importArchiveCopy(root) }
                    else if await store.indexFolder(root) { store.showShelf(.device, folder: store.selectedFolder) }
                }
            case .failure(let error): store.report(error)
            }
        }
        .fileImporter(isPresented: $presenting, allowedContentTypes:
            (mode == .folder ? [.folder] : [.image] + MountPicker.archives),
                      allowsMultipleSelection: mode == .files) { result in
            switch result {
            case .success(let urls):
                Task { await store.importSelection(urls) }
            case .failure(let error):
                if (error as NSError).code != NSUserCancelledError { store.report(error) }
            }
        }
    }
}

struct DownloadsScreen: View {
    @Environment(ShelfStore.self) private var store
    @State private var cancelID: BookID?
    @State private var removal: Card?
    @State private var sharing: ShareItem?
    @State private var verification: String?
    @State private var query = ""

    private struct ShareItem: Identifiable {
        let url: URL
        var id: URL { url }
    }

    var body: some View {
        let local = store.collection.shelf(.device, folder: nil, query: query, sort: store.options.shelfSort)
            .filter { $0.downloaded || $0.offline != nil }
        List {
            if !store.collection.transfers.isEmpty {
                Section {
                    ForEach(store.collection.transfers) { transfer in
                        transferRow(transfer)
                    }
                } header: {
                    HStack {
                        Text("队列 · \(store.collection.transfers.count)")
                        Spacer()
                        Menu {
                            if store.collection.transfers.contains(where: { $0.state == .active || $0.state == .queued }) {
                                Button("全部暂停",systemImage: "pause.fill") { store.pauseAll() }
                            }
                            if store.collection.transfers.contains(where: { $0.state == .paused || $0.state == .failed }) {
                                Button("全部继续",systemImage: "play.fill") { store.resumeAll() }
                            }
                            if store.collection.transfers.contains(where: { $0.state == .failed }) {
                                Button("重试失败项",systemImage: "arrow.clockwise") { store.retryFailures() }
                            }
                            Toggle("仅 Wi-Fi 下载",isOn: Binding(get: { store.options.downloadWiFi },
                                                                set: { store.options.downloadWiFi = $0 }))
                        } label: { Label("队列管理",systemImage: "list.bullet").frame(minHeight: 44) }
                        .accessibilityIdentifier("queue-actions")
                    }
                }
            }
            if !local.isEmpty {
                Section("已保存 · \(local.count)") {
                    ForEach(local, id: \.card.id) { item in
                        HStack {
                            let note = item.offline.map { "离线 · " + $0.label } ?? "完整离线"
                            Button {
                                let page: Int?
                                if let offline = item.offline, store.privateMode || !offline.saved.contains(item.page) {
                                    page = offline.saved.min()
                                }
                                else { page = nil }
                                store.read(item.card, at: page)
                            } label: {
                                BookRow(card: item.card, detail: item.downloaded && store.options.showMetadata ? item.card.caption : note,
                                        progress: !store.privateMode && store.options.showProgress ? item : nil)
                            }.buttonStyle(.plain).accessibilityLabel(item.card.title + "，" + note)
                                .accessibilityIdentifier("local-\(item.card.id.key)")
                                .bookActions(item.card)
                            Menu {
                                NavigationLink(value: Route.book(item.card)) { Label("详情", systemImage: "info.circle") }
                                offlineActions(item)
                                if item.downloaded {
                                    Button {
                                        Task {
                                            await store.prepareExport(item.card.id)
                                            if let url = store.exportURL {
                                                sharing = ShareItem(url: url)
                                                store.exportURL = nil
                                            }
                                        }
                                    } label: { Label("导出 CBZ", systemImage: "square.and.arrow.up") }
                                    .disabled(store.exporting || store.removing || store.inspecting != nil)
                                }
                                Button(role: .destructive) { removal = item.card } label: {
                                    Label(item.card.id.isImport ? "删除导入作品" : "移除下载", systemImage: "trash")
                                }
                                .disabled(store.exporting || store.removing || store.inspecting != nil ||
                                          store.collection.transfers.contains(where: { $0.id == item.card.id }))
                            } label: {
                                if store.inspecting == item.card.id { ProgressView().frame(width: 44,height: 44) }
                                else { ShelfIcon("ellipsis", size: 17).foregroundStyle(.secondary) }
                            }
                            .accessibilityLabel("更多操作，\(item.card.title)").accessibilityIdentifier("local-menu-" + item.card.id.key)
                        }
                        .listRowSeparator(.hidden)
                    }
                }
            }
        }
        .listStyle(.plain)
        .followsNavigationPreference()
        .modifier(CollectionSearch(text: $query, full: "搜索已保存作品", short: "已存作品"))
        .scrollDismissesKeyboard(.immediately)
        .overlay {
            if store.importing || store.exporting {
                ProgressView().padding(22).shelfGlass(Circle()).allowsHitTesting(false)
            } else if local.isEmpty && store.collection.transfers.isEmpty {
                if query.isEmpty {
                    ContentUnavailableView {
                        Label("暂无下载", systemImage: "arrow.down.circle")
                    } description: {
                        Text("下载作品或点右上角的加号导入文件，即可离线阅读。挂载作品在「书架 · 本机」里。")
                            .foregroundStyle(.shelfCaption)
                    } actions: {
                        Button { store.select(.discover) } label: {
                            Text("去发现").frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
                        }
                    }
                } else { ContentUnavailableView.search(text: query) }
            }
        }
        .navigationTitle("下载").compactTitle()
        .alert(verification ?? "离线检查", isPresented: Binding(get: { verification != nil },
                                                          set: { if !$0 { verification = nil } })) { Button("好") {} }
        .toolbar { ToolbarItem { ImportMenu().tint(.primary) } }
        .confirmationDialog("取消下载？", isPresented: Binding(get: { cancelID != nil }, set: { if !$0 { cancelID = nil } }),
                            titleVisibility: .visible, presenting: cancelID) { id in
            Button("取消下载", role: .destructive) { store.cancel(id) }
            Button("返回", role: .cancel) {}
        }
        .confirmationDialog(removal?.title ?? "", isPresented: Binding(
            get: { removal != nil }, set: { if !$0 { removal = nil } }),
            titleVisibility: .visible, presenting: removal) { card in
                Button(card.id.isImport ? "删除导入作品" : "移除下载", role: .destructive) {
                    Task { await store.removeCopy(card.id) }
                }
                Button("取消", role: .cancel) {}
        } message: { card in
            Text(card.id.isImport ? "将移除书架中的作品、书签和进度。原文件和「文件」中的 CBZ 副本会保留。" : "保留收藏、书签和阅读进度。")
        }
        .sheet(item: $sharing) { item in
            VStack(spacing: 20) {
                Label(item.url.lastPathComponent, systemImage: "doc.zipper").lineLimit(2)
                ShareLink(item: item.url) { Label("分享或存储到文件", systemImage: "square.and.arrow.up") }
                    .primaryShelfButton().controlSize(.large)
            }.padding(24).presentationDetents([.height(220), .medium]).presentationDragIndicator(.visible)
        }
    }

    @ViewBuilder private func offlineActions(_ item: Entry) -> some View {
        let id = item.card.id
        let busy = store.inspecting != nil || store.removing || store.exporting ||
            store.collection.transfers.contains(where: { $0.id == id })
        Button("检查离线页面", systemImage: "checkmark.shield") { verify(id) }.disabled(busy)
        if item.offline != nil {
            if id.isImport {
                Button("从导入副本修复", systemImage: "arrow.clockwise") { verify(id, repair: true) }.disabled(busy)
            } else {
                Button("补全整本", systemImage: "arrow.down.circle") { store.enqueue(item.card) }.disabled(busy)
            }
        }
    }

    private func verify(_ id: BookID, repair: Bool = false) {
        Task {
            do {
                let result = try await store.inspectCopy(id, repair: repair)
                if result.complete && store.collection[id]?.downloaded != true {
                    let action = id.isImport ? "从导入副本修复" : "补全整本"
                    verification = "页面可读，但离线索引不完整。请选择「\(action)」。"
                } else if result.complete { verification = "全部 \(result.total) 页已通过校验" }
                else {
                    let pages = result.missing.prefix(8).map(String.init).joined(separator: "、")
                    let action = id.isImport ? "从导入副本修复" : "补全整本"
                    verification = "缺少或损坏 \(result.missing.count) 页。第 \(pages) 页\(result.missing.count > 8 ? "等" : "")，可选择「\(action)」。"
                }
            } catch { store.report(error) }
        }
    }

    @ViewBuilder private func transferMenu(_ transfer: Transfer) -> some View {
        Button("优先下载", systemImage: "arrow.up.to.line") { store.prioritize(transfer.id) }
        Button("上移", systemImage: "arrow.up") { store.moveTransfer(transfer.id, offset: -1) }
            .disabled(transfer.id == store.collection.transfers.first?.id)
        Button("下移", systemImage: "arrow.down") { store.moveTransfer(transfer.id, offset: 1) }
            .disabled(transfer.id == store.collection.transfers.last?.id)
    }

    private func transferRow(_ transfer: Transfer) -> some View {
        HStack(spacing: 12) {
            Poster(card: transfer.card, radius: 6).frame(width: 52)
            VStack(alignment: .leading, spacing: 6) {
                Text(transfer.card.title).font(.headline).lineLimit(1)
                ProgressView(value: transfer.fraction)
                if transfer.card.pageCount > 0 {
                    let count = transfer.card.pageCount
                    let scope = transfer.fromPage.map { $0 > 1 ? " · 从第 \($0) 页到结尾" : " · 仅补缺页" } ?? ""
                    Text("已保存 \(transfer.saved) / \(count) 页" + scope)
                        .font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                }
                HStack {
                    Text(transfer.state == .queued && store.waitsForWiFi(transfer.id) ? "等待 Wi-Fi" :
                         transfer.message ?? transfer.state.rawValue).lineLimit(3)
                    Spacer()
                    Text(transfer.fraction, format: .percent.precision(.fractionLength(0))).monospacedDigit()
                }.font(.caption).foregroundStyle(.secondary)
            }
            Menu { transferMenu(transfer) } label: { ShelfIcon("ellipsis", size: 15) }
                .accessibilityLabel("调整下载顺序")
            let paused = transfer.state == .failed || transfer.state == .paused
            Button {
                if paused { store.resume(transfer.id) } else { store.pause(transfer.id) }
            } label: { ShelfIcon(paused ? "play.fill" : "pause.fill", size: 15) }
            .accessibilityLabel(paused ? "继续下载" : "暂停")
            Button { cancelID = transfer.id } label: { ShelfIcon("xmark", size: 15) }
                .accessibilityLabel("取消下载")
        }.buttonStyle(.borderless)
            .accessibleMenu { transferMenu(transfer) }
    }
}
