import SwiftUI

struct ListRequest: Identifiable {
    let id = UUID()
    let cards: [Card]
}

/// The same sheet is used by a cover, a detail screen and multi-select.
struct AddToBookList: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let cards: [Card]
    @State private var name = ""
    @State private var error = false
    var body: some View {
        NavigationStack {
            List {
                Section {
                    HStack {
                        TextField("新书单名称", text: $name).accessibilityIdentifier("list-name").onSubmit(create)
                        Button("新建", action: create).disabled(name.isEmpty)
                            .buttonStyle(.borderless).accessibilityIdentifier("list-create")
                    }
                    if error { Text("请输入不重复的名称，最多 48 个字。").foregroundStyle(.secondary) }
                } footer: { Text("加入 \(cards.count) 本。书单只保存引用，删除书单会保留作品。") }
                if !store.library.lists.isEmpty {
                    Section("已有书单") {
                        ForEach(store.library.lists) { list in
                            Button {
                                store.editList(list.id, cards: cards, adding: true)
                                dismiss()
                            } label: {
                                LabeledContent(list.title, value: "\(list.items.count) 本")
                            }
                        }
                    }
                }
            }
            .navigationTitle("加入书单").compactTitle()
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }
    private func create() {
        guard let id = store.createList(name) else { error = true; return }
        store.editList(id, cards: cards, adding: true)
        dismiss()
    }
}

struct ListsScreen: View {
    @Environment(ShelfStore.self) private var store
    @State private var removing: BookList?
    @State private var editing: BookList?
    @State private var name = ""
    @State private var naming = false
    @State private var error = false

    var body: some View {
        List {
            Section {
                ForEach(store.library.lists) { list in
                    NavigationLink {
                        ListTitles(id: list.id)
                    } label: {
                        HStack {
                            Label(list.title, systemImage: "books.vertical")
                            Spacer()
                            Text("\(list.items.count)").foregroundStyle(.secondary).monospacedDigit()
                        }
                    }
                    .accessibilityLabel(list.title)
                    .swipeActions(allowsFullSwipe: false) { actions(list) }
                    .accessibleMenu { actions(list) }
                }
                .onMove { from, to in
                    store.library.lists.move(fromOffsets: from, toOffset: to)
                    store.persist()
                }
                Button {
                    name = ""; editing = nil; naming = true
                } label: { Label("新建书单", systemImage: "plus") }
            } header: { Text("我的书单") } footer: {
                Text("在封面、详情或书架多选中加入作品。拖动调整顺序，左滑重命名或删除。")
            }
            Section("智能书单") {
                ForEach(store.privateMode ? [SmartList.offline] : SmartList.allCases, id: \.self) { filter in
                    NavigationLink { ListTitles(filter: filter) } label: { Label(filter.rawValue, systemImage: filter.symbol) }
                }
            }
        }
        .navigationTitle("书单").compactTitle()
        #if os(iOS)
        .toolbar { if !store.library.lists.isEmpty { EditButton() } }
        #endif
        .alert(editing == nil ? "新建书单" : "重命名", isPresented: $naming) {
            TextField("书单名称", text: $name)
            Button("保存") {
                if let editing { error = !store.renameList(editing.id, to: name) }
                else { error = store.createList(name) == nil }
            }
            Button("取消", role: .cancel) {}
        }
        .alert("请输入不重复的名称，最多 48 个字。", isPresented: $error) { Button("好") {} }
        .confirmationDialog("删除书单？", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }),
                            titleVisibility: .visible, presenting: removing) { list in
            Button("删除书单", role: .destructive) { store.deleteList(list.id) }
        } message: { list in Text("保留《\(list.title)》中的作品和文件。") }
    }
    @ViewBuilder private func actions(_ list: BookList) -> some View {
        Button("删除", role: .destructive) { removing = list }
        Button("重命名") { name = list.title; editing = list; naming = true }
    }
}

private struct ListTitles: View {
    @Environment(ShelfStore.self) private var store
    var id: UUID?
    var filter: SmartList?
    @State private var selecting = false
    @State private var selection = Set<BookID>()

    var body: some View {
        let list = store.library.lists.first { $0.id == id }
        let items = filter.map { store.library.smartList($0, hidingReading: store.privateMode) } ?? id.map { store.library.listCards($0) } ?? []
        let selected = items.filter { selection.contains($0.id) }
        List {
            if let list, list.items.count > items.count {
                Label("有 \(list.items.count - items.count) 本来源暂不可用", systemImage: "folder.badge.questionmark")
                    .font(.footnote).foregroundStyle(.secondary)
            }
            let sequence = ReadingSequence(items)
            ForEach(items.enumerated(), id: \.element.id) { index, card in
                HStack {
                    Button {
                        if selecting {
                            if !selection.insert(card.id).inserted { selection.remove(card.id) }
                        } else { store.read(card, queue: Array(items.dropFirst(index+1))) }
                    } label: {
                        HStack {
                            if selecting { Image(systemName: selection.contains(card.id) ? "checkmark.circle.fill" : "circle") }
                            BookRow(card: card, detail: card.subtitle, progress: store.privateMode || !store.options.showProgress ? nil : store.library[card.id])
                        }.contentShape(Rectangle())
                    }
                    .buttonStyle(.plain).accessibilityIdentifier("list-book-" + card.id.key)
                    if !selecting {
                        NavigationLink(value: Route.sequenced(card,sequence)) { Image(systemName: "info.circle") }
                            .accessibilityLabel("作品详情").buttonStyle(.borderless).frame(width: 44, height: 44)
                    }
                }
                .swipeActions {
                    if let id, !selecting { Button("移出", role: .destructive) { store.editList(id, cards: [card], adding: false) } }
                }
                .moveDisabled(selecting || id == nil)
            }
            .onMove { from, to in
                guard let i = store.library.lists.firstIndex(where: { $0.id == id }) else { return }
                var keys = items.map(\.id)
                keys.move(fromOffsets: from, toOffset: to)
                let visible = Set(keys)
                let missing = store.library.lists[i].items.filter { !visible.contains($0) }
                store.library.lists[i].items = keys + missing
                store.persist()
            }
        }
        .overlay { if items.isEmpty && list?.items.isEmpty != false { ContentUnavailableView("暂无作品", systemImage: "books.vertical") } }
        .navigationTitle(filter?.rawValue ?? list?.title ?? "书单").compactTitle()
        .toolbar {
            ToolbarItem {
                Button(selecting ? "完成" : "选择") { selecting.toggle(); selection.removeAll() }
                    .disabled(items.isEmpty).accessibilityIdentifier("list-select")
            }
            ToolbarItem {
                if selecting {
                    Menu("操作") {
                        Button(selection.count == items.count ? "取消全选" : "全选") {
                            selection = selection.count == items.count ? [] : Set(items.map(\.id))
                        }
                        Button("加入其他书单") { store.listRequest = ListRequest(cards: selected) }.disabled(selected.isEmpty)
                        if let id {
                            Button("移出书单", role: .destructive) {
                                store.editList(id, cards: selected, adding: false)
                                selection.removeAll()
                                selecting = false
                            }.disabled(selected.isEmpty)
                        }
                    }.accessibilityIdentifier("list-batch")
                } else {
                    Button {
                        if let card = items.randomElement() { store.read(card, queue: []) }
                    } label: { Label("随机读一本", systemImage: "shuffle") }.disabled(items.isEmpty)
                }
            }
            #if os(iOS)
            if !selecting && id != nil { ToolbarItem { EditButton() } }
            #endif
        }
    }
}
