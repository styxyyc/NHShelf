import SwiftUI

struct VersionChoice {
    let card: Card
    let page: Int?
}

struct VersionPicker: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let source: Card
    var related: [Card] = []
    let page: Int
    var readOnly = false
    let choose: (VersionChoice) -> Void
    @State private var suggestions = [Card]()
    @State private var align: Card?
    @State private var picked: Card?
    @State private var split: Card?
    @State private var destination = ""
    @State private var presenter = UUID()
    private var mutable: Bool { !readOnly && !store.privateMode }
    private var known: [Card] { store.library.alternatives(for: source) }

    var body: some View {
        NavigationStack {
            List {
                Section("当前版本") { BookRow(card: source, detail: source.versionSummary) }
                if !known.isEmpty {
                    Section {
                        ForEach(known) { target in version(target) }
                    } header: {
                        Text("其他版本 · \(known.count)")
                    } footer: {
                        Text(store.privateMode ? "仅使用本次阅读的对应页码。无法对应时从第 1 页开始，原进度已隐藏。" :
                             "仅在页面内容和顺序一致或已手动对齐此页时对应页码。其余版本从各自的进度打开。收藏、书签与下载保持独立。")
                    }
                    if mutable {
                        let languages = Set(([source] + known).flatMap(\.languageLabels)).sorted()
                        if languages.count > 1 {
                            Picker("优先语言", selection: Binding(get: { store.library.versionLanguage ?? "" }, set: {
                                store.library.versionLanguage = $0.isEmpty ? nil : $0
                                store.persist()
                            })) {
                                Text("原顺序").tag("")
                                ForEach(languages, id: \.self) { Text($0).tag($0) }
                            }
                        }
                    }
                }
                if mutable {
                    let candidates = suggestions.filter { !store.library.versions.related($0.id, source.id) }
                    if !candidates.isEmpty {
                        Section("可能相关 · 待确认") {
                            ForEach(candidates) { other in
                                Button { picked = other } label: { BookRow(card: other, detail: other.versionSummary) }
                                    .buttonStyle(.plain)
                            }
                        }
                    }
                    Section {
                        NavigationLink {
                            LinkPicker(source: source, related: related) { picked = $0 }
                        } label: { Label("选择作品关联", systemImage: "link") }
                            .accessibilityIdentifier("version-link")
                    } footer: { Text("请核对书名和卷号。关联只在书库中记录关系，原件保持不变。") }
                }
            }
            .navigationTitle("版本与来源").compactTitle()
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("完成") { dismiss() } } }
            .task(id: source.id) {
                guard mutable else { return }
                let items = await store.library.versionSuggestions(for: source, extra: related)
                if !Task.isCancelled { suggestions = items }
            }
            .confirmationDialog("关联为同一作品？", isPresented: Binding(get: { picked != nil }, set: { if !$0 { picked = nil } }),
                                titleVisibility: .visible, presenting: picked) { item in
                Button("确认关联") { store.changeVersion(source, other: item, link: true) }
            } message: { item in Text("《\(source.title)》和《\(item.title)》将列为其他版本。") }
            .confirmationDialog("拆分这个版本？", isPresented: Binding(get: { split != nil }, set: { if !$0 { split = nil } }),
                                titleVisibility: .visible, presenting: split) { item in
                Button("拆分", role: .destructive) { store.changeVersion(source, other: item, link: false) }
            } message: { item in Text("《\(item.title)》将独立显示，保留文件和进度。") }
            .alert("手动对齐第 \(page) 页", isPresented: Binding(get: { align != nil }, set: { if !$0 { align = nil } }),
                   presenting: align) { target in
                TextField("对应页码", text: $destination).numberEntry()
                Button("对齐并阅读") {
                    if let n = Int(destination), n > 0, n <= target.pageCount {
                        store.alignPage(page, from: source, with: n, in: target)
                        open(target, at: n)
                    }
                }.disabled(!((1...max(1, target.pageCount)).contains(Int(destination) ?? 0)))
                Button("取消", role: .cancel) {}
            } message: { target in Text("输入《\(target.title)》中对应的页码，范围 1–\(target.pageCount)。只记录这一对页面。") }
        }
        .onAppear { store.hintPresenter = presenter }
        .onDisappear { if store.hintPresenter == presenter { store.hintPresenter = nil } }
        .overlay(alignment: .top) { HintOverlay() }
    }

    private func version(_ target: Card) -> some View {
        let mapped = store.library.versions.page(page, from: source, to: target)
        let entry = store.privateMode ? nil : store.library[target.id]
        let current = entry?.finished == true ? 1 : max(1, entry?.page ?? 0)
        return HStack {
            Button { open(target, at: mapped) } label: {
                VStack(alignment: .leading, spacing: 5) {
                    BookRow(card: target, detail: target.versionSummary)
                    Text(mapped.map { "对应第 \($0) 页" } ?? "从此版本第 \(current) 页开始")
                        .font(.caption).foregroundStyle(.secondary)
                }.contentShape(Rectangle())
            }
            .buttonStyle(.plain).accessibilityIdentifier("version-open-" + target.id.key)
            if mutable {
                Menu {
                    if target.pageCount > 0 && page > 0 {
                        Button { destination = ""; align = target } label: {
                            Label("手动对齐当前页", systemImage: "arrow.left.arrow.right")
                        }
                    }
                    if mapped != nil {
                        Button { open(target, at: nil) } label: {
                            Label("使用此版本原进度", systemImage: "book")
                        }
                    }
                    Button(role: .destructive) { split = target } label: {
                        Label("拆分版本", systemImage: "link.badge.plus")
                    }
                } label: { ShelfIcon("ellipsis") }
                .accessibilityLabel("版本操作").accessibilityIdentifier("version-options-" + target.id.key)
            }
        }
    }

    private func open(_ target: Card, at page: Int?) {
        choose(VersionChoice(card: target, page: page))
        dismiss()
    }
}

private struct LinkPicker: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let source: Card
    let related: [Card]
    let select: (Card) -> Void
    @State private var query = ""
    @State private var results = [Card]()

    var body: some View {
        List(results) { card in
            Button {
                dismiss()
                select(card)
            } label: { BookRow(card: card, detail: card.versionSummary) }
                .buttonStyle(.plain).accessibilityIdentifier("link-" + card.id.key)
        }
        .overlay { if results.isEmpty { ContentUnavailableView("没有其他可关联作品", systemImage: "books.vertical") } }
        .searchable(text: $query, prompt: "在书库和相关作品中查找")
        .navigationTitle("选择作品").compactTitle()
        .task(id: query) {
            let available = await store.library.linkChoices(for: source.id, query: query, extra: related)
            if !Task.isCancelled { results = available }
        }
    }
}

extension Library {
    @concurrent func linkChoices(for id: BookID, query: String, extra: [Card]) async -> [Card] {
        var seen = Set<BookID>()
        let cards = entries.values.compactMap { $0.sourceMissing == true ? nil : $0.card }.sorted(by: Card.titleAscending)
        return (extra + cards).filter {
            !Task.isCancelled && seen.insert($0.id).inserted && !versions.related($0.id, id) &&
                (query.isEmpty || $0.title.localizedStandardContains(query) || $0.author?.localizedStandardContains(query) == true ||
                 $0.galleryNumber.map(String.init) == query)
        }
    }
}
