import SwiftUI

/// Typing filters the local shelf. Network search only follows an explicit
/// submit or a tap on the search row. Folder paths never enter the query.
struct SeedPicker: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @State private var section: ShelfSection = .history
    @State private var query = ""
    @State private var search: Task<Void, Never>?
    @State private var results: [Card]?
    @State private var issue: String?
    @State private var loading = false
    @State private var related: [Card] = []
    @State private var searchToken = UUID()

    private var phrase: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var scopes: [ShelfSection] {
        store.privateMode ? [.favorites, .later, .device] : [.history, .favorites, .later, .device]
    }

    private var scope: Binding<ShelfSection> {
        Binding(get: { scopes.contains(section) ? section : .favorites }, set: { section = $0 })
    }

    private func matches() -> [Card] {
        func titles(_ scope: ShelfSection) -> [Card] {
            store.library.shelf(scope, folder: nil, query: phrase,
                                sort: store.privateMode && scope == .device ? .title : .recent,
                                pinnedFavorites: store.favoriteVisitOrder).map(\.card)
        }
        if phrase.isEmpty { return titles(scope.wrappedValue) }
        var found = Set<BookID>()
        return scopes.flatMap(titles).filter { found.insert($0.id).inserted }
    }

    var body: some View {
        let items = matches()
        NavigationStack {
            List {
                if phrase.isEmpty {
                    Picker("选书范围", selection: scope) {
                        ForEach(scopes, id: \.self) { Text($0.rawValue).tag($0) }
                    }.pickerStyle(.segmented).listRowBackground(Color.clear)
                        .listRowInsets(EdgeInsets(top: 0, leading: 0, bottom: 0, trailing: 0))
                    if !store.privateMode, let seed = store.library.explore.lastSeed {
                        Section("上次选择") { row(seed) }
                    }
                } else {
                    Section {
                        Button { submit() } label: {
                            if loading { ProgressView().frame(maxWidth: .infinity) }
                            else {
                                #if DEBUG || os(macOS)
                                Label(store.profile == .demo ? "搜索演示书库" : "在线搜索「\(phrase)」", systemImage: "magnifyingglass").lineLimit(1)
                                #else
                                Label("在线搜索「\(phrase)」", systemImage: "magnifyingglass").lineLimit(1)
                                #endif
                            }
                        }.disabled(loading).accessibilityIdentifier("seed-search")
                        if let issue { Text(issue).foregroundStyle(.secondary) }
                    }
                    if let results {
                        Section("搜索结果") {
                            if results.isEmpty { Text("没有找到作品").foregroundStyle(.secondary) }
                            ForEach(results) { card in row(card, related: related) }
                        }
                    }
                }
                Section(phrase.isEmpty ? scope.wrappedValue.rawValue : "书架匹配") {
                    if items.isEmpty && phrase.isEmpty {
                        Text("这里还没有作品。可切换分类，或输入标题和编号搜索。")
                            .foregroundStyle(.secondary).font(.subheadline).padding(.vertical, 6)
                    } else {
                        ForEach(items) { card in row(card) }
                    }
                }
            }
            .navigationTitle("选择作品找相似").compactTitle()
            #if os(iOS)
            .contentMargins(.top, 12, for: .scrollContent)
            .listSectionSpacing(16)
            #endif
            .searchable(text: $query, placement: .shelfSearch, prompt: "标题、作品编号或链接")
            .scrollDismissesKeyboard(.immediately)
            .onSubmit(of: .search) { submit() }
            .onChange(of: query) { _, _ in cancel() }
            .onDisappear {
                cancel()
                store.favoriteVisitOrder = nil
            }
            .onAppear {
                store.keepFavoriteOrder()
                if store.privateMode || (store.library.items(.history).isEmpty && !store.library.items(.favorites).isEmpty) {
                    section = .favorites
                }
            }
            .task(id: section) {
                if section == .favorites { await store.loadInitialFavorites() }
            }
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } } }
        }
        .presentationDragIndicator(.visible)
    }

    private func row(_ card: Card, related: [Card] = []) -> some View {
        Button {
            dismiss()
            store.chooseSource(.similar, seed: card, related: related)
        } label: {
            HStack(spacing: 10) {
                BookRow(card: card, detail: card.caption)
                if card.id == store.library.explore.seed?.id {
                    Image(systemName: "checkmark").foregroundStyle(.tint)
                }
            }.contentShape(Rectangle())
        }
        .buttonStyle(.plain).accessibilityLabel(card.title).accessibilityIdentifier("seed-\(card.id.key)")
    }

    private func cancel() {
        searchToken = UUID()
        search?.cancel()
        loading = false
        issue = nil
        results = nil
        related = []
    }

    private func submit() {
        guard !phrase.isEmpty, !loading else { return }
        cancel()
        let term = phrase, token = searchToken
        loading = true
        search = Task {
            defer { if token == searchToken { loading = false } }
            do {
                let items: [Card]
                var matches = [Card]()
                switch try Lookup.parse(term) {
                case .book(let number, _):
                    let id: BookID = store.profile == .demo ? .sample(number - 1) : .site(number)
                    let book = try await store.book(id)
                    items = [book.card]
                    matches = book.related
                case .keywords(let value):
                    items = try await store.api.list(.search(value), page: 1).items
                }
                guard store.active, !Task.isCancelled, token == searchToken else { return }
                results = items
                related = matches
            } catch {
                guard store.active, !Task.isCancelled, token == searchToken else { return }
                issue = ShelfError.message(error)
            }
        }
    }
}
