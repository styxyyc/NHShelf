import SwiftUI

/// Dragging updates the label locally. Only releasing seeks and starts image requests.
struct PageScrubber: View {
    let current: Int
    let total: Int
    let order: ReadingOrder
    let choose: (Int) -> Void
    @State private var draft: Int?
    @State private var dragging = false

    var body: some View {
        Slider(value: Binding(get: { Double(draft ?? current) }, set: {
            let target = min(total, max(1, Int($0.rounded())))
            if dragging { draft = target } else { choose(target) }
        }), in: 1...Double(max(2, total)), step: 1) { active in
            dragging = active
            if !active, let draft {
                choose(draft)
                self.draft = nil
            }
        }
        .environment(\.layoutDirection, order == .forward ? .leftToRight : .rightToLeft)
        .controlSize(.small)
        .tint(.white)
        .shadow(color: .black.opacity(0.32), radius: 4)
        .accessibilityLabel("阅读进度")
        .accessibilityValue("第 \(draft ?? current) 页，共 \(total) 页")
        .accessibilityIdentifier("reader-scrubber")
        .overlay(alignment: .top) {
            if let draft {
                Text("第 \(draft) 页").font(.headline.monospacedDigit())
                    .padding(.horizontal, 15).padding(.vertical, 8)
                    .background(.black.opacity(0.85), in: Capsule())
                    .offset(y: -46).allowsHitTesting(false)
            }
        }
    }
}

struct PageGrid: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(ShelfStore.self) private var store
    let book: Book
    let current: Int
    let choose: (Int) -> Void
    @State private var markedOnly = false
    @State private var initialScroll = true

    var body: some View {
        let marks = store.library[book.id]?.bookmarks ?? []
        let pages = markedOnly ? book.pages.filter { marks.contains($0.number) } : book.pages
        NavigationStack {
            ScrollViewReader { reader in
                ScrollView {
                    LazyVGrid(columns: [GridItem(.adaptive(minimum: 86), spacing: 14)], spacing: 16) {
                        ForEach(pages) { page in
                            Button {
                                dismiss()
                                choose(page.number)
                            } label: {
                                VStack(spacing: 7) {
                                    PageThumbnail(page: page, pixels: 384)
                                        .aspectRatio(0.70, contentMode: .fit)
                                        .clipShape(RoundedRectangle(cornerRadius: 6))
                                        .overlay {
                                            if current == page.number {
                                                RoundedRectangle(cornerRadius: 6).strokeBorder(store.options.accent.color, lineWidth: 3)
                                            }
                                        }
                                    HStack(spacing: 4) {
                                        if marks.contains(page.number) { Image(systemName: "bookmark.fill").foregroundStyle(.tint) }
                                        Text(String(page.number)).monospacedDigit()
                                    }.font(.caption)
                                }
                            }
                            .accessibilityLabel("第 \(page.number) 页")
                            .accessibilityIdentifier("page-\(page.number)")
                            .buttonStyle(.plain)
                            .accessibleMenu {
                                let marked = marks.contains(page.number)
                                Button { store.bookmark(book.card, page: page.number) } label: {
                                    Label(marked ? "移除书签" : "添加书签", systemImage: "bookmark")
                                }
                                let custom = store.library[book.id]?.coverPage?.number == page.number
                                Button { store.changeCover(book.card, page: custom ? nil : page) } label: {
                                    Label(custom ? "恢复默认封面" : "设为封面", systemImage: "book.closed")
                                }
                            }
                            .id(page.number)
                        }
                    }.padding(16)
                }
                .onScrollGeometryChange(for: Bool.self) { g in
                    g.containerSize.width > 0 && g.containerSize.height > 0 && g.contentSize.height > 1
                } action: { _, ready in
                    guard ready, initialScroll else { return }
                    initialScroll = false
                    if current > 0 { reader.scrollTo(current, anchor: .center) }
                }
            }
            .navigationTitle(markedOnly ? "书签" : "全部页面").compactTitle()
            .onChange(of: marks.isEmpty) { _, empty in if empty { markedOnly = false } }
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } }
                ToolbarItem {
                    if !marks.isEmpty {
                        Button { markedOnly.toggle() } label: {
                            Label("仅看书签", systemImage: markedOnly ? "bookmark.fill" : "bookmark")
                        }
                    }
                }
            }
        }
    }
}

struct ThumbTile: View {
    let page: ComicPage
    var selected: Bool
    var bookmarked: Bool

    var body: some View {
        PageThumbnail(page: page, pixels: 216)
            .frame(width: selected ? 40 : 31, height: selected ? 56 : 45)
            .clipShape(RoundedRectangle(cornerRadius: 4, style: .continuous))
            .overlay {
                if selected { RoundedRectangle(cornerRadius: 4).strokeBorder(.white, lineWidth: 1.8) }
            }
            .overlay(alignment: .topTrailing) {
                if bookmarked {
                    Image(systemName: "bookmark.fill").font(.caption2)
                        .foregroundStyle(.tint).padding(2)
                }
            }
            .shadow(color: .black.opacity(0.25), radius: 3, y: 1)
    }
}

struct PageRail: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let book: Book
    let current: Int
    let spread: [Int]
    let order: ReadingOrder
    let choose: (Int) -> Void
    let actions: (Int) -> [PageAction]

    var body: some View {
        ScrollViewReader { proxy in
            ScrollView(.horizontal) {
                LazyHStack(spacing: 4) {
                    ForEach(book.pages) { page in
                        let marked = store.library[book.id]?.bookmarks.contains(page.number) == true
                        Button { choose(page.number) } label: {
                            ThumbTile(page: page, selected: spread.contains(page.number), bookmarked: marked)
                                .frame(width: 40, height: 60).contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        .id(page.number)
                        .accessibilityLabel("第 \(page.number) 页")
                        .accessibilityIdentifier("rail-\(page.number)")
                        .accessibleMenu {
                            PageActionButtons(actions: actions(page.number))
                        }
                    }
                }
                .padding(.horizontal, 14)
            }
            .frame(height: 62)
            .defaultScrollAnchor(.center, for: .alignment)
            .scrollIndicators(.hidden)
            .environment(\.layoutDirection, order == .forward ? .leftToRight : .rightToLeft)
            .onAppear { proxy.scrollTo(current, anchor: .center) }
            .onChange(of: current) { _, number in
                withAnimation(reduceMotion ? nil : .snappy(duration: 0.23)) { proxy.scrollTo(number, anchor: .center) }
            }
        }
    }
}
