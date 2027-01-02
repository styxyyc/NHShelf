import SwiftUI

struct DetailHero: View {
    @Environment(\.shelfWide) private var wide
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var typeSize
    #if os(iOS)
    @Environment(\.verticalSizeClass) private var heightClass
    #endif
    let card: Card
    var book: Book?
    var start: (() -> Void)?

    var body: some View {
        let horizontal = wide && !typeSize.isAccessibilitySize
        #if os(iOS)
        let short = heightClass == .compact
        #else
        let short = false
        #endif
        let layout = horizontal ? AnyLayout(HStackLayout(spacing: 34)) : AnyLayout(VStackLayout(spacing: 14))
        layout {
            Poster(card: card, radius: 13, pixels: 1024).id(card.id.folder != nil && book != nil)
                #if os(iOS)
                // A landscape phone is wide enough for two columns but not
                // for a 358 pt tall cover. Size from the scroll view's usable
                // height, leaving the 16 pt top inset and 12 pt below.
                .containerRelativeFrame(horizontal && short ? .vertical : .horizontal) { length, axis in
                    if axis == .vertical { return min(258 / 0.72, max(120, length - 28)) }
                    return horizontal ? min(258, length * 0.35) : min(212, max(188, length * 0.48))
                }
                #else
                // The offline ImageRenderer has no enclosing scroll view.
                .frame(width: horizontal ? 258 : 211)
                #endif
                .shadow(color: .black.opacity(0.20), radius: short ? 8 : 14, y: short ? 3 : 8)
            VStack(alignment: horizontal ? .leading : .center, spacing: horizontal ? 26 : 14) {
                VStack(alignment: horizontal ? .leading : .center, spacing: 5) {
                    Text(card.title)
                        .font(.title2.bold()).multilineTextAlignment(horizontal ? .leading : .center)
                        .lineLimit(typeSize.isAccessibilitySize ? nil : 3)
                        .textSelection(.enabled)
                        .accessibilityIdentifier("detail-title")
                        #if os(iOS)
                        .accessibleMenu {
                            Button("复制书名", systemImage: "doc.on.doc") { UIPasteboard.general.string = card.title }
                            if let id = card.galleryNumber {
                                Button("复制编号", systemImage: "number") { UIPasteboard.general.string = String(id) }
                                Button("复制链接", systemImage: "link") {
                                    UIPasteboard.general.string = "https://nhentai.net/g/\(id)/"
                                }
                            }
                        }
                        #endif
                    if !card.caption.isEmpty {
                        Text(card.caption).font(.subheadline).foregroundStyle(.shelfCaption)
                    }
                }
                GlassGroup {
                    HStack(spacing: 12) {
                        let reading = !store.privateMode && (store.library[card.id].map { $0.page > 0 && !$0.finished } ?? false)
                        Button { if let start { start() } else { store.read(card, book: book) } } label: {
                            Label(reading ? "继续阅读" : "阅读", systemImage: "book.fill")
                                .font(.headline).frame(maxWidth: .infinity, minHeight: 34)
                        }
                        .primaryShelfButton().controlSize(.large)
                        .accessibilityIdentifier("read-book")
                        FavoriteButton(card: card).shelfIconButton()
                        if card.id.folder == nil {
                            DownloadButton(card: card).shelfIconButton()
                        }
                    }
                    .frame(maxWidth: 420)
                }
            }
            .frame(maxWidth: horizontal ? 460 : .infinity, alignment: horizontal ? .leading : .center)
        }
        .padding(.horizontal, 20)
        .padding(.top, horizontal ? 16 : 10)
        .frame(maxWidth: .infinity)
        .background(alignment: .top) {
            #if os(iOS)
            if UIDevice.current.userInterfaceIdiom == .pad {
                // Avoid decoding a second cover and blurring the full tablet width during a push.
                LinearGradient(colors: [.clear, store.options.accent.color.opacity(0.07), .clear],
                               startPoint: .top, endPoint: .bottom)
                    .allowsHitTesting(false)
            } else { coverBackdrop(short: short, horizontal: horizontal) }
            #else
            coverBackdrop(short: short, horizontal: horizontal)
            #endif
        }
    }

    private func coverBackdrop(short: Bool, horizontal: Bool) -> some View {
        ArtworkView(source: store.artwork(for: card), pixels: 360)
            .frame(height: short ? nil : (horizontal ? 348 : 310))
            .scaleEffect(1.22)
            .blur(radius: 40)
            .opacity(0.28)
            .mask {
                if short {
                    // Fade inside all four edges of the inset scroll view.
                    EllipticalGradient(colors: [.white, .white.opacity(0.6), .clear],
                                       startRadiusFraction: 0.14, endRadiusFraction: 0.50)
                } else {
                    LinearGradient(colors: [.clear, .white, .clear], startPoint: .top, endPoint: .bottom)
                }
            }
            .accessibilityHidden(true)
            .allowsHitTesting(false)
    }
}

struct DetailScreen: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    #if os(iOS)
    @Environment(\.verticalSizeClass) private var heightClass
    #endif
    let card: Card
    var source: ReadingSequence?
    struct LoadKey: Equatable {
        let id: BookID
        let offline: OfflineCoverage?
        let downloaded: Bool
        let missing: Bool
        let retry: Int

        func canKeepPreview(from previous: Self?) -> Bool {
            guard let previous, previous.id == id, !missing, !previous.missing else { return false }
            if downloaded { return true }
            if previous.downloaded { return false }
            guard let old = previous.offline else { return true }
            return offline?.total == old.total && offline?.saved.isSuperset(of: old.saved) == true
        }
    }
    private var loadKey: LoadKey {
        let entry = store.library[card.id]
        return LoadKey(id: card.id, offline: entry?.offline, downloaded: entry?.downloaded == true,
                       missing: entry?.sourceMissing == true, retry: attempts)
    }
    @State private var loadedKey: LoadKey?
    @State private var book: Book?
    @State private var error: String?
    @State private var attempts = 0
    @State private var pageGrid = false
    @State private var showingVersions = false
    @State private var following = false
    @State private var versionChoice: VersionChoice?
    @State private var chosenPage: Int?
    @Environment(\.dynamicTypeSize) private var browseType
    @State private var previewsExpanded = false
    @State private var position = ScrollPosition()

    private func open(_ item: Card, book: Book? = nil, at page: Int? = nil, privately: Bool = false, preview: Bool = false) {
        store.read(item, book: book, at: page, privately: privately, preview: preview, queue: source?.after(card),
                   returnToList: { dismiss() })
    }

    var body: some View {
        let shown = card.id.onDeviceOnly ? store.library[card.id]?.card ?? book?.card ?? card : book?.card ?? card
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 16) {
                DetailHero(card: shown, book: book, start: { open(shown, book: book) })
                let state = store.sourceState(shown)
                if state != .online {
                    HStack(spacing: 12) {
                        Label(state.rawValue, systemImage: state.symbol)
                        if state == .partial, let coverage = store.library[shown.id]?.offline {
                            Text(coverage.label).lineLimit(2)
                        } else if state == .cloud {
                            Button("打开并下载所需文件") { open(shown) }
                        } else if state == .missing || state == .authorize || state == .unchecked {
                            NavigationLink("管理挂载", value: Route.folders)
                        }
                    }
                    .font(.subheadline).foregroundStyle(.shelfCaption)
                    .frame(minHeight: 34).padding(.horizontal, 18).accessibilityIdentifier("source-status")
                }
                let count = store.library.alternatives(for: shown).count
                if count > 0 {
                    Button { showingVersions = true } label: {
                        Label("其他版本 · \(count)", systemImage: "books.vertical")
                            .font(.subheadline.weight(.medium)).frame(minHeight: 44)
                    }.padding(.horizontal, 18).accessibilityIdentifier("detail-versions")
                }
                TagRows(card: shown, detail: true, expandByDefault: store.options.expandDetailTags)
                    .padding(.horizontal, 18)
                if let book {
                    if let error { Problem(title: error) { attempts += 1 } }
                    pagePreview(book)
                    if let entry = store.library[card.id], !entry.bookmarks.isEmpty {
                        bookmarks(entry, book: book)
                    }
                    if !book.related.isEmpty {
                        Text("相关作品").font(.title2.bold()).padding(.horizontal, 18)
                        BookGrid(cards: book.related)
                    }
                } else if let error, state != .cloud {
                    Problem(title: error) { attempts += 1 }
                } else if state == .cloud {
                    Text("打开后从文件提供方按需载入，本机已有的页面不重下。").font(.footnote)
                        .foregroundStyle(.shelfCaption).padding(.horizontal, 18)
                } else {
                    ProgressView().frame(maxWidth: .infinity)
                }
            }
            .scrollTargetLayout()
            .padding(.bottom, 20)
        }
        .scrollPosition($position)
        #if os(iOS)
        // Keep the first row of metadata clear of the floating tab bar
        // when the available height is limited.
        .padding(.bottom, heightClass == .compact ? 6 : 0)
        #endif
        .followsNavigationPreference()
        .compactTitle()
        .toolbar {
            ToolbarItem {
                Menu {
                    Button { open(shown, book: book, at: 1) } label: {
                        Label("从头阅读", systemImage: "backward.end")
                    }
                    Button { store.exploreSimilar(to: shown, related: book?.related ?? []) } label: {
                        Label("以这本书探索", systemImage: "sparkles")
                    }.accessibilityIdentifier("detail-similar")
                    Button { open(shown, book: book, privately: true) } label: {
                        Label("无痕阅读", systemImage: "eye.slash")
                    }.accessibilityIdentifier("detail-private")
                    if !store.privateMode {
                        if !shown.tags.isEmpty {
                            Button { following = true } label: {
                                Label("关注标签组合", systemImage: "bell")
                            }.accessibilityIdentifier("detail-follow")
                        }
                        Button { showingVersions = true } label: {
                            Label("版本与来源", systemImage: "books.vertical")
                        }.accessibilityIdentifier("manage-versions")
                    }
                    if !store.privateMode, let entry = store.library[shown.id], entry.page > 0 && !entry.finished {
                        ContinueActions(card: shown, store: store)
                    }
                    Button { store.listRequest = ListRequest(cards: [shown]) } label: {
                        Label("加入书单", systemImage: "text.badge.plus")
                    }.accessibilityIdentifier("detail-add-list")
                    let later = store.library[shown.id]?.laterAt != nil
                    Button { store.later(shown, add: !later) } label: {
                        Label(later ? "移出待读" : "加入待读", systemImage: later ? "clock.badge.xmark" : "clock.badge.plus")
                    }.accessibilityIdentifier("detail-later")
                    if shown.id.onDeviceOnly {
                        Button { store.editFiles = ListRequest(cards: [shown]) } label: {
                            Label("编辑展示信息", systemImage: "pencil")
                        }.accessibilityIdentifier("detail-file-labels")
                    }
                    if let mount = shown.mountedSource {
                        let chosen = store.library.folderCovers?[mount.folder] == shown.id
                        Button {
                            var covers = store.library.folderCovers ?? [:]
                            covers[mount.folder] = chosen ? nil : shown.id
                            store.library.folderCovers = covers
                            store.persist()
                        } label: {
                            Label(chosen ? "恢复默认文件夹封面" : "设为文件夹封面", systemImage: "photo")
                        }.accessibilityIdentifier("detail-folder-cover")
                        NavigationLink(value: Route.folder(mount.folder)) {
                            Label("在文件夹中查看", systemImage: "folder")
                        }
                    }
                    if !store.privateMode, shown.pageCount > 0 {
                        let finished = store.library[shown.id]?.finished == true
                        Button { store.setRead(shown, finished: !finished) } label: {
                            Label(finished ? "标为未读" : "标为读完", systemImage: finished ? "circle" : "checkmark.circle")
                        }
                    }
                    if store.library[shown.id]?.coverPage != nil {
                        Button { store.changeCover(shown, page: nil) } label: {
                            Label("恢复默认封面", systemImage: "photo")
                        }
                    }
                    if let id = shown.id.remote {
                        ShareLink(item: URL(string: "https://nhentai.net/g/\(id)/")!) {
                            Label("分享链接", systemImage: "square.and.arrow.up")
                        }
                    }
                } label: { Label("更多", systemImage: "ellipsis") }
                .tint(.primary).accessibilityIdentifier("detail-more")
            }
        }
        .task(id: store.canWarmBrowse ? book?.id : nil, priority: .utility) {
            guard store.canWarmBrowse, let book, !book.related.isEmpty else { return }
            do { try await Task.sleep(for: .milliseconds(250)) } catch { return }
            let list = store.options.layout == .list || browseType.isAccessibilitySize
            await store.images.prefetch(store.upcomingThumbnails(book.related.prefix(6)), pixels: list ? 240 : 640)
        }
        .task(id: loadKey) {
            let key = loadKey
            guard loadedKey != key || book == nil else { return }
            // Keep usable previews during an upgrade, never retain removed local files.
            if !key.canKeepPreview(from: loadedKey) {
                book = nil
                loadedKey = nil
            }
            if card.id.isImport && store.library[card.id]?.downloaded != true && store.library[card.id]?.offline == nil {
                dismiss()
                return
            }
            error = nil
            do {
                if attempts > 0, store.library[card.id]?.sourceMissing == true,
                   let folder = store.library.connectedMount(for: card.id) {
                    _ = await store.indexFolder(replacing: folder,automatic: true)
                }
                try Task.checkCancellation()
                let current = store.library[card.id]?.card ?? card
                let loaded = try await store.book(card.id, allowDownload: current.mountedSource?.cloudOnly != true)
                try Task.checkCancellation()
                guard key == loadKey else { return }
                book = loaded
                loadedKey = key
                // A download started from a list may only have tag IDs. Present
                // the offline book first, then fill the labels in the background.
                if loaded.id.remote != nil, !loaded.card.tagsComplete,
                   let tags = try? await store.api.tags(Set(loaded.card.tagIDs)),
                   !Task.isCancelled, key == loadKey, store.active, !tags.isEmpty, store.library[loaded.id]?.downloaded == true {
                    book?.card.tags = tags
                    store.library[loaded.id]?.card.tags = tags
                    store.persist()
                }
            }
            catch { if !Task.isCancelled, key == loadKey { self.error = ShelfError.message(error) } }
        }
        .sheet(isPresented: $following) { FollowEditor(extra: shown.tags) }
        .sheet(isPresented: $showingVersions, onDismiss: {
            if let choice = versionChoice {
                versionChoice = nil
                open(choice.card, at: choice.page)
            }
        }) {
            VersionPicker(source: shown, related: book?.related ?? [], page: store.privateMode ? 0 : store.library[shown.id]?.page ?? 0) {
                versionChoice = $0
            }
        }
        .sheet(isPresented: $pageGrid, onDismiss: {
            if let chosenPage, let book {
                open(book.card, book: book, at: chosenPage, preview: true)
                self.chosenPage = nil
            }
        }) {
            if let book {
                PageGrid(book: book, current: store.privateMode ? 0 : store.library[card.id]?.page ?? 0) { page in
                    chosenPage = page
                }
            }
        }
    }

    @ViewBuilder private func pagePreview(_ book: Book) -> some View {
        HStack {
            Button { pageGrid = true } label: {
                HStack(spacing: 6) {
                    Text("预览").font(.title2.bold())
                    Image(systemName: "chevron.right").font(.subheadline.bold()).foregroundStyle(.tertiary)
                }.frame(minHeight: 40)
            }.buttonStyle(.plain).accessibilityLabel("选页").accessibilityIdentifier("detail-preview")
            Spacer(minLength: 8)
            if book.pages.count > 1 {
                Button {
                    withAnimation(reduceMotion ? nil : .snappy(duration: 0.23)) {
                        previewsExpanded.toggle()
                    }
                } label: {
                    Label(previewsExpanded ? "收起" : "展开全部",
                          systemImage: previewsExpanded ? "chevron.up" : "chevron.down")
                        .font(.subheadline.weight(.medium))
                        .frame(minHeight: 40).contentShape(Rectangle())
                }
                .buttonStyle(.borderless)
                .accessibilityValue("共 \(book.pages.count) 页")
                .accessibilityIdentifier("preview-expand")
            }
        }
        .padding(.horizontal, 18).padding(.bottom, -8)
        .id("preview-top")
        if previewsExpanded {
            // Let the detail scroll view drive thumbnail loading, including
            // for very long books. No full-resolution page is requested here.
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 86, maximum: 138), spacing: 10)], spacing: 14) {
                ForEach(book.pages) { page in
                    Button { open(book.card, book: book, at: page.number, preview: true) } label: {
                        VStack(spacing: 6) {
                            previewCover(page)
                            HStack(spacing: 4) {
                                if store.library[book.id]?.bookmarks.contains(page.number) == true {
                                    Image(systemName: "bookmark.fill").foregroundStyle(.tint)
                                }
                                Text(page.number, format: .number).monospacedDigit()
                            }.font(.caption).foregroundStyle(.shelfCaption)
                        }
                    }
                    .buttonStyle(.plain).accessibilityLabel("第 \(page.number) 页")
                    .accessibilityValue(!store.privateMode && store.library[card.id]?.page == page.number ? "上次阅读" : "")
                    .accessibilityIdentifier("preview-page-\(page.number)")
                }
            }
            .padding(.horizontal, 18)
            if book.pages.count > 12 {
                Button {
                    previewsExpanded = false
                    position.scrollTo(id: "preview-top", anchor: .top)
                } label: {
                    Label("收起预览", systemImage: "chevron.up")
                        .frame(maxWidth: .infinity, minHeight: 44)
                }
                .buttonStyle(.borderless).accessibilityIdentifier("preview-collapse")
            }
        } else {
            ScrollView(.horizontal) {
                LazyHStack(spacing: 10) {
                    ForEach(book.pages.prefix(12)) { page in
                        Button { open(book.card, book: book, at: page.number, preview: true) } label: {
                            previewCover(page).frame(width: 92, height: 132)
                        }
                        .buttonStyle(.plain).accessibilityLabel("第 \(page.number) 页")
                        .accessibilityValue(!store.privateMode && store.library[card.id]?.page == page.number ? "上次阅读" : "")
                        .accessibilityIdentifier("preview-strip-\(page.number)")
                    }
                }
            }
            .frame(height: 132)
            .contentMargins(.horizontal, 18, for: .scrollContent)
            .scrollIndicators(.hidden)
            .scrollBounceBehavior(.basedOnSize)
        }
    }

    private func previewCover(_ page: ComicPage) -> some View {
        PageThumbnail(page: page, pixels: 384)
            .aspectRatio(0.70, contentMode: .fit)
            .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
            .overlay(alignment: .bottomTrailing) {
                if !store.privateMode && store.library[card.id]?.page == page.number {
                    RoundedRectangle(cornerRadius: 7).strokeBorder(store.options.accent.color, lineWidth: 3)
                    Image(systemName: "book.fill").font(.caption.bold()).foregroundStyle(.white)
                        .padding(6).background(store.options.accent.color, in: Circle()).padding(5)
                }
            }
    }

    private func bookmarks(_ entry: Entry, book: Book) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("书签").font(.title2.bold()).padding(.horizontal, 18)
            ScrollView(.horizontal) {
                HStack {
                    ForEach(entry.bookmarks.sorted(), id: \.self) { number in
                        Button { open(book.card, book: book, at: number) } label: {
                            Label("第 \(number) 页", systemImage: "bookmark.fill")
                        }.buttonStyle(.bordered).buttonBorderShape(.capsule)
                    }
                }
            }.contentMargins(.horizontal, 18, for: .scrollContent)
        }
    }
}
