import SwiftUI

struct ReadingProgress: View {
    let page: Int
    let total: Int
    var body: some View {
        ProgressView(value: Double(min(max(0, page), max(0, total))), total: Double(max(1, total)))
            #if os(iOS)
            .progressViewStyle(.linear)
            #endif
            .accessibilityLabel("阅读进度")
            .accessibilityValue("第 \(page) 页，共 \(total) 页")
    }
}

struct ContinueTile: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var typeSize
    @Environment(\.colorSchemeContrast) private var contrast
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency
    let entry: Entry
    var details: () -> Void = {}

    var body: some View {
        let usePage = store.options.useLastPage == true && store.options.keepHistory && !store.privateMode
        let increased = contrast == .increased
        HStack(spacing: 0) {
            Button(action: details) {
                HStack(spacing: typeSize.isAccessibilitySize ? 10 : 16) {
                    Group {
                        if usePage, let thumbnail = entry.continuationImage {
                            ArtworkView(source: thumbnail, pixels: 320)
                                .aspectRatio(0.72, contentMode: .fit)
                                .clipShape(RoundedRectangle(cornerRadius: 7))
                        } else { Poster(card: entry.card, radius: 7) }
                    }
                    .frame(width: typeSize.isAccessibilitySize ? 62 : 84)
                    .shadow(color: .black.opacity(0.27), radius: 7, y: 4)
                    VStack(alignment: .leading, spacing: 6) {
                        Text(entry.card.title).font(.title3.bold()).lineLimit(2)
                        HStack(spacing: 4) {
                            if entry.pinnedAt != nil { Image(systemName: "pin.fill") }
                            if entry.sourceMissing == true {
                                Image(systemName: "exclamationmark.triangle").accessibilityLabel("来源失效")
                            } else if entry.downloaded { Image(systemName: "arrow.down.circle.fill") }
                            let counter = Text(verbatim: "\(entry.page) / \(entry.card.pageCount)")
                                .lineLimit(1).minimumScaleFactor(0.65)
                            if typeSize.isAccessibilitySize {
                                // Use the available width for digits. Don't lay out
                                // an overlong sentence at the accessibility sizes.
                                counter
                            } else {
                                ViewThatFits(in: .horizontal) {
                                    Text("第 \(entry.page) 页，共 \(entry.card.pageCount) 页").fixedSize()
                                    counter
                                }
                            }
                        }.font(.subheadline).foregroundStyle(.white)
                        ReadingProgress(page: entry.lastVisible ?? entry.page, total: entry.card.pageCount)
                            .environment(\.colorScheme, .dark)
                            .tint(increased ? .white : store.options.accent.color)
                            .padding(.top, 6)
                    }.frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(.leading, 14).padding(.trailing, 11).padding(.vertical, 16)
                .contentShape(Rectangle())
            }
            .accessibilityLabel("查看《\(entry.card.title)》详情")
            .accessibilityValue(store.options.showLanguage && !usePage ? entry.card.languageLabels.joined(separator: "、") : "")
            .accessibilityIdentifier("continue-\(entry.card.id.key)")
            .accessibilityActions { ContinueActions(card: entry.card, store: store) }
            Button { store.read(entry.card) } label: {
                Image(systemName: "book.fill")
                    .font(.system(size: 16, weight: .medium))
                    .frame(width: 40, height: 40)
                    .background(.white.opacity(0.17), in: Circle())
                    .overlay { if increased { Circle().strokeBorder(.white,lineWidth: 1.5) } }
                    .frame(width: 50, height: 56).contentShape(Rectangle())
            }
            .padding(.trailing, 13)
            .accessibilityLabel("继续阅读《\(entry.card.title)》，第 \(entry.page) 页")
            .accessibilityIdentifier("resume-\(entry.card.id.key)")
            .accessibilityActions { ContinueActions(card: entry.card, store: store) }
            .layoutPriority(1)
        }
        .buttonStyle(.plain)
        .foregroundStyle(.white)
        .background {
            ZStack {
                if reduceTransparency {
                    Color(white: increased ? 0.09 : 0.19)
                } else {
                    Color.black
                    ArtworkView(source: store.artwork(for: entry.card), pixels: 300)
                        .scaleEffect(1.22).blur(radius: 26)
                    LinearGradient(colors: [.black.opacity(increased ? 0.72 : 0.58), .black.opacity(increased ? 0.81 : 0.66)],
                                   startPoint: .topLeading, endPoint: .bottomTrailing)
                }
            }
            // Only an unclaimed touch (the space around the book key)
            // reaches the background. Keep both real buttons as siblings.
            .contentShape(Rectangle())
            .onTapGesture(perform: details)
            .accessibilityHidden(true)
        }
        .clipShape(RoundedRectangle(cornerRadius: 21, style: .continuous))
        .accessibilityElement(children: .contain)
        .bookActions(entry.card)
    }
}

struct ReadingNow: View {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    @State private var anchor: BookID?
    var body: some View {
        let recent = store.privateMode ? [] : Array(store.collection.continuing.prefix(8))
        if !recent.isEmpty {
            VStack(alignment: .leading, spacing: 2) {
                HStack {
                    Text("继续阅读").font(.title3.bold())
                    Spacer()
                    Button { store.showShelf(.active) } label: {
                        HStack(spacing: 3) {
                            Text("查看全部")
                            Image(systemName: "chevron.right").font(.caption2.weight(.semibold))
                        }.font(.subheadline)
                            .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
                    }.accessibilityIdentifier("continue-all")
                }.padding(.horizontal, 18)
                ScrollView(.horizontal) {
                    LazyHStack(spacing: 12) {
                        ForEach(recent, id: \.card.id) { entry in
                            ContinueTile(entry: entry) { navigation.show(entry.card,source: "continue-" + entry.card.id.key) }
                            .openSource("continue-" + entry.card.id.key)
                            .id(entry.card.id)
                            .containerRelativeFrame(.horizontal) { width, _ in
                                if width >= 650, recent.count > 1 {
                                    let columns = width >= 1120 && recent.count >= 3 ? 3 : 2
                                    return (width - 12 * CGFloat(columns - 1)) / CGFloat(columns)
                                }
                                return recent.count == 1 ? width : width - 22
                            }

                        }
                    }
                    .scrollTargetLayout()
                }
                .contentMargins(.horizontal, 18, for: .scrollContent)
                .scrollIndicators(.hidden)
                .scrollTargetBehavior(.viewAligned)
                .scrollPosition(id: $anchor, anchor: .leading)
            }
        }
    }
}

private struct RankNumber: View {
    let rank: Int

    var body: some View {
        Text(verbatim: String(rank))
            .font(.system(.headline, design: .rounded, weight: .bold).monospacedDigit())
            .foregroundStyle(rank <= 3 ? ShelfTint.link : .muted)
            .lineLimit(1).minimumScaleFactor(0.65)
            .accessibilityHidden(true)
    }
}

struct CoverTile: View {
    @Environment(ShelfStore.self) private var store
    let card: Card
    var rank: Int?

    var body: some View {
        let entry = store.collection[card.id]
        VStack(alignment: .leading, spacing: 6) {
            // Leave the language label at full contrast over dimmed artwork.
            Poster(card: card, dimmed: !store.privateMode && store.options.dimFinished == true && entry?.finished == true)
                .overlay(alignment: .bottomTrailing) {
                    if store.collection.versionGraph?.works[card.id.key] != nil {
                        Image(systemName: "books.vertical.fill").font(.caption.bold()).foregroundStyle(.white)
                            .padding(5).background(.black.opacity(0.62), in: Circle()).padding(7)
                            .accessibilityLabel("有其他版本").allowsHitTesting(false)
                    }
                }
                .overlay(alignment: .topTrailing) {
                    if store.options.showHeart {
                        RadialGradient(colors: [.black.opacity(0.48), .clear], center: .topTrailing,
                                       startRadius: 14, endRadius: 62)
                            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
                            .allowsHitTesting(false)
                    }
                }
                .overlay(alignment: .bottomLeading) {
                    if !store.privateMode, store.options.showProgress, let entry {
                        VStack(alignment: .leading, spacing: 4) {
                            if entry.downloaded || entry.card.id.folder != nil || entry.finished || entry.laterAt != nil {
                                let icon = entry.downloaded || entry.card.id.folder != nil ?
                                    store.sourceState(card).symbol : "clock.fill"
                                HStack(spacing: 3) {
                                    if entry.downloaded || entry.card.id.folder != nil || entry.laterAt != nil {
                                        Image(systemName: icon)
                                    }
                                    if entry.finished { Text("已读") }
                                }
                                .font(.caption2.bold()).foregroundStyle(.white).padding(.horizontal, 6).padding(.vertical, 4)
                                .background(.black.opacity(0.63), in: Capsule())
                            }
                            if entry.page > 0, !entry.finished {
                                ReadingProgress(page: entry.lastVisible ?? entry.page, total: card.pageCount)
                                    .environment(\.colorScheme, .dark)
                            }
                        }.padding(6)
                    }
                }
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                if let rank { RankNumber(rank: rank).layoutPriority(1) }
                VStack(alignment: .leading, spacing: 3) {
                    Text(card.title).font(.subheadline.weight(.medium)).lineLimit(store.options.twoLineTitles ? 2 : 1)
                    if store.options.showMetadata, !card.subtitle.isEmpty {
                        Text(card.subtitle).font(.caption).foregroundStyle(.shelfCaption)
                            .lineLimit(1).truncationMode(.middle)
                    }
                }
            }
        }
        .contentShape(Rectangle())
    }
}

extension Card {
    var subtitle: String {
        if let source = mountedSource { return [source.format, pageLabel].filter { !$0.isEmpty }.joined(separator: " · ") }
        return caption
    }
}

struct CoverLayoutPicker: View {
    @Environment(ShelfStore.self) private var store
    var body: some View {
        @Bindable var store = store
        Picker("浏览方式", selection: $store.options.layout) {
            ForEach(CoverLayout.allCases, id: \.self) { layout in Label(layout.rawValue, systemImage: layout.symbol).tag(layout) }
        }
    }
}

struct LayoutButton: View {
    @Environment(ShelfStore.self) private var store
    var compact = false
    var body: some View {
        Menu { CoverLayoutPicker().pickerStyle(.inline).environment(store) } label: {
            let label = Label("浏览方式", systemImage: store.options.layout.symbol)
            if compact {
                label.labelStyle(.iconOnly)
                    .frame(minWidth: 44, minHeight: 44, alignment: .trailing)
                    .contentShape(Rectangle())
            } else { label }
        }.accessibilityIdentifier("layout-options")
    }
}

/// Each menu item and its named accessibility action share one title,
/// availability rule and handler, including the nested reading commands.
struct BookCommand: Identifiable {
    let id: String
    let title: String
    let symbol: String
    let enabled: Bool
    let perform: @MainActor () -> Void

    init(_ id: String, _ title: String, _ symbol: String, enabled: Bool = true,
         perform: @escaping @MainActor () -> Void) {
        self.id = id
        self.title = title
        self.symbol = symbol
        self.enabled = enabled
        self.perform = perform
    }

    @MainActor var button: some View {
        Button { perform() } label: { Label(title, systemImage: symbol) }
            .accessibilityIdentifier("cover-" + id)
            .disabled(!enabled)
    }
}

struct BookMenu: View {
    let read: BookCommand
    let primary: [BookCommand]
    let more: [BookCommand]
    let link: URL?

    init(card: Card, store: ShelfStore, details: @escaping @MainActor () -> Void, source: ReadingSequence?) {
        let entry = store.collection[card.id]
        let hasProgress = !store.privateMode && (entry?.page ?? 0) > 0
        let resume = hasProgress && entry?.finished == false
        read = BookCommand("read", resume ? "继续阅读" : "阅读", "book") {
            store.read(card, queue: source?.after(card))
        }
        var main = [BookCommand("details", "查看详情", "info.circle", perform: details)]
        if resume { main += ContinueActions(card: card, store: store).commands }
        main.append(BookCommand("similar", "以这本书探索", "sparkles") { store.exploreSimilar(to: card) })
        let selected = store.isFavorite(card.id)
        main.append(BookCommand("favorite", selected ? "取消收藏" : "收藏", selected ? "heart.slash" : "heart",
                                enabled: !store.favoritePending(card.id)) { store.heart(card) })
        main.append(BookCommand("list", "加入书单", "text.badge.plus") { store.listRequest = ListRequest(cards: [card]) })
        let later = entry?.laterAt != nil
        main.append(BookCommand("later", later ? "移出待读" : "加入待读", later ? "clock.badge.xmark" : "clock.badge.plus") {
            store.later(card, add: !later)
        })
        if entry?.downloaded != true && card.id.folder == nil &&
            !store.collection.transfers.contains(where: { $0.id == card.id }) {
            main.append(BookCommand("download", "下载", "arrow.down.circle") { store.enqueue(card) })
        }
        primary = main
        var extra = [BookCommand]()
        if hasProgress {
            extra.append(BookCommand("restart", "从头阅读", "backward.end") {
                store.read(card, at: 1, queue: source?.after(card))
            })
        }
        extra.append(BookCommand("private", "无痕阅读", "eye.slash") {
            store.read(card, privately: true, queue: source?.after(card))
        })
        if !store.privateMode, card.pageCount > 0, entry?.finished != true {
            extra.append(BookCommand("finish", "标为读完", "checkmark.circle") { store.setRead(card, finished: true) })
        }
        if hasProgress {
            extra.append(BookCommand("unread", "标为未读", "circle") { store.setRead(card, finished: false) })
        }
        if entry?.coverPage != nil {
            extra.append(BookCommand("restore", "恢复默认封面", "photo") { store.changeCover(card, page: nil) })
        }
        more = extra
        link = card.id.remote.flatMap { URL(string: "https://nhentai.net/g/\($0)/") }
    }

    @ViewBuilder private var share: some View {
        if let link { ShareLink(item: link) { Label("分享链接", systemImage: "square.and.arrow.up") } }
    }

    var body: some View {
        read.button
        ForEach(primary) { $0.button }
        Menu {
            ForEach(more) { $0.button }
            share
        } label: { Label("更多操作", systemImage: "ellipsis.circle") }
    }

    // Rebuilding the complete context menu to extract its buttons makes
    // scrolling a large grid expensive. A ShareLink has its own system action.
    func accessible<V: View>(_ content: V) -> some View {
        // SwiftUI prepends each new named action in the system list.
        // Register in reverse so reading and details stay ahead of sharing.
        let base = content.accessibilityActions { share }
        let enabled = (primary + more).filter(\.enabled)
        guard let last = enabled.last else {
            return base.accessibilityAction(named: read.title) { read.perform() }
        }
        var result = base.accessibilityAction(named: last.title) { last.perform() }
        for item in enabled.dropLast().reversed() {
            result = result.accessibilityAction(named: item.title) { item.perform() }
        }
        return result.accessibilityAction(named: read.title) { read.perform() }
    }
}

struct ContinueActions: View {
    let card: Card
    let store: ShelfStore

    var commands: [BookCommand] {
        let pinned = store.collection[card.id]?.pinnedAt != nil
        let hidden = store.collection[card.id]?.hiddenFromContinue == true
        var actions = [BookCommand]()
        if !hidden {
            actions.append(BookCommand("pin", pinned ? "取消固定" : "固定到继续阅读", pinned ? "pin.slash" : "pin") {
                store.library[card.id]?.pinnedAt = pinned ? nil : Date()
                store.persist()
            })
        }
        actions.append(BookCommand("hide", hidden ? "恢复到继续阅读" : "从继续阅读隐藏", hidden ? "eye" : "eye.slash") {
            store.library[card.id]?.hiddenFromContinue = hidden ? nil : true
            store.persist()
            store.hint(hidden ? "已恢复显示" : "已隐藏，可从书架「在读」恢复", symbol: hidden ? "eye" : "eye.slash")
        })
        return actions
    }

    var body: some View { ForEach(commands) { $0.button } }
}

private struct QuickLookBook: ViewModifier {
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    let card: Card
    var source: ReadingSequence?

    func body(content: Content) -> some View {
        let menu = BookMenu(card: card, store: store, details: { navigation.show(card, sequence: source) }, source: source)
        let preview = content.contextMenu {
            menu
        } preview: {
            // A context menu preview has a separate hosting hierarchy on iOS.
            // All descendants (including Poster and ArtworkView) need this injection.
            VStack(spacing: 9) {
                Poster(card: card, radius: 9, pixels: 720).frame(width: 152, height: 211)
                Text(card.title).font(.headline).lineLimit(2).multilineTextAlignment(.center)
                if !store.privateMode, let entry = store.collection[card.id], let date = entry.lastRead {
                    Text(date, style: .relative).font(.caption).foregroundStyle(.shelfCaption)
                    Text("剩余 \(max(0, card.pageCount - (entry.lastVisible ?? entry.page))) 页")
                        .font(.caption).foregroundStyle(.shelfCaption)
                }
                if !card.subtitle.isEmpty {
                    Text(card.subtitle).font(.caption).foregroundStyle(.shelfCaption).lineLimit(1)
                }
            }
            .frame(width: 204).padding(14)
            .environment(store)
            .onAppear { store.feedback(.hold) }
        }
        return menu.accessible(preview)
    }
}

extension View {
    func bookActions(_ card: Card, source: ReadingSequence? = nil) -> some View {
        modifier(QuickLookBook(card: card, source: source))
    }
}

struct BookGrid: View {
    @Environment(\.shelfWide) private var wide
    @Environment(ShelfStore.self) private var store
    @Environment(BookNavigation.self) private var navigation
    @Environment(\.dynamicTypeSize) private var typeSize
    let cards: [Card]
    var ranks: [BookID: Int] = [:]
    var selection: Binding<Set<BookID>>?
    var shelfLayout: CoverLayout?
    var source: ReadingSequence?
    var onBrowse: ((Int, Int) -> Void)?

    var body: some View {
        let layout = shelfLayout ?? store.options.layout
        let list = layout == .list || typeSize.isAccessibilitySize
        let gap: CGFloat = layout == .compact ? 10 : 14
        let column: GridItem = list ? GridItem(.flexible()) :
            GridItem(.adaptive(minimum: layout.width(wide: wide)), spacing: gap, alignment: .top)
        LazyVGrid(columns: [column], alignment: .leading, spacing: list ? 15 : 18) {
            ForEach(cards.enumerated(), id: \.element.id) { index, card in
                ZStack(alignment: list ? .trailing : .topTrailing) {
                    if let selection {
                        let chosen = selection.wrappedValue.contains(card.id)
                        Button {
                            if chosen { selection.wrappedValue.remove(card.id) }
                            else { selection.wrappedValue.insert(card.id) }
                        } label: { tile(card, list: list).opacity(chosen ? 0.75 : 1) }
                        .buttonStyle(.plain).accessibilityLabel(card.title)
                        .accessibilityValue(chosen ? "已选中" : "未选中")
                        .accessibilityIdentifier("select-" + card.id.key)
                        Image(systemName: chosen ? "checkmark.circle.fill" : "circle")
                            .font(.title3.bold()).symbolRenderingMode(.palette)
                            .foregroundStyle(chosen ? store.options.accent.color : .white, .white)
                            .background(.black.opacity(0.45), in: Circle()).padding(9).allowsHitTesting(false)
                    } else {
                        Button {
                            if store.options.coverOpensReader { store.read(card, queue: source?.after(card)) }
                            else { navigation.show(card, sequence: source,source: "tile-" + card.id.key) }
                        } label: {
                            tile(card, list: list)
                        }
                        .buttonStyle(.plain).accessibilityLabel(card.title)
                        .accessibilityValue(([ranks[card.id].map { "第 \($0) 名" }].compactMap { $0 }
                                             + card.languageLabels).joined(separator: "、"))
                        .accessibilityIdentifier("book-\(card.id.key)")
                        .bookActions(card, source: source)
                        .openSource("tile-" + card.id.key)
                        .hoverBook(card)
                        .overlay {
                            if navigation.selected?.id == card.id {
                                RoundedRectangle(cornerRadius: 12).strokeBorder(store.options.accent.color,lineWidth: 2)
                                    .allowsHitTesting(false)
                            }
                        }
                        .accessibilityAddTraits(navigation.selected?.id == card.id ? .isSelected : [])
                        if store.options.showHeart { FavoriteButton(card: card, overCover: !list).buttonStyle(.plain) }
                    }
                }
                .shelfTarget(card.id.key, tracking: shelfLayout != nil)
                .onAppear { onBrowse?(index, list ? 240 : 640) }
            }
        }
        .padding(.horizontal, 18)
    }

    @ViewBuilder private func tile(_ card: Card, list: Bool) -> some View {
        if list {
            let entry = store.collection[card.id]
            BookRow(card: card, detail: card.subtitle, progress: !store.privateMode && store.options.showProgress ? entry : nil, rank: ranks[card.id])
                .padding(.trailing, 44).contentShape(Rectangle())
        } else { CoverTile(card: card, rank: ranks[card.id]) }
    }
}
struct BookRow: View {
    let card: Card
    var detail: String
    var progress: Entry?
    var rank: Int?
    var body: some View {
        HStack(spacing: 13) {
            if let rank { RankNumber(rank: rank).frame(minWidth: 26, alignment: .center) }
            Poster(card: card, radius: 6, pixels: 240).frame(width: 52)
            VStack(alignment: .leading, spacing: 5) {
                Text(card.title).font(.headline).lineLimit(2)
                if !detail.isEmpty { Text(detail).font(.subheadline).foregroundStyle(.shelfCaption).lineLimit(2) }
                if let progress, progress.page > 0 {
                    let gauge = ReadingProgress(page: progress.lastVisible ?? progress.page, total: card.pageCount)
                        .frame(maxWidth: 112)
                    let position = Text(progress.finished ? "读完" : "第 \(progress.page) 页")
                        .font(.caption).foregroundStyle(.shelfCaption)
                    ViewThatFits(in: .horizontal) {
                        HStack(spacing: 8) {
                            gauge.frame(minWidth: 52)
                            position.fixedSize(horizontal: true, vertical: false)
                        }
                        VStack(alignment: .leading, spacing: 5) {
                            position
                            gauge
                        }
                    }
                }
            }
            Spacer(minLength: 0)
        }
    }
}
