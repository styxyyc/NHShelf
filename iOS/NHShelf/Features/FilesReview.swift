import SwiftUI

enum CopyStatus: String {
    case online = "在线", stored = "已下载", imported = "已导入", mounted = "挂载可用"
    case partial = "部分离线"
    case cloud = "云端待下载", missing = "来源失效", authorize = "待授权", unchecked = "待检查"

    var symbol: String {
        switch self {
        case .stored: "arrow.down.circle.fill"
        case .partial: "circle.lefthalf.filled"
        case .imported: "internaldrive.fill"
        case .mounted: "folder.fill"
        case .cloud: "icloud.and.arrow.down"
        case .missing, .unchecked: "exclamationmark.triangle"
        case .authorize: "key.fill"
        case .online: "globe"
        }
    }
}

extension ShelfStore {
    func sourceState(_ card: Card) -> CopyStatus {
        let item = library[card.id]
        if item?.sourceMissing == true { return .missing }
        if let folder = card.id.folder {
            guard folderErrors[folder] == nil && library.folders.contains(where: { $0.id == folder }) else { return .authorize }
            let source = item?.card.mountedSource ?? card.mountedSource
            if source?.cloudOnly == true { return .cloud }
            return (item?.card.pageCount ?? card.pageCount) > 0 ? .mounted : .unchecked
        }
        if item?.offline != nil { return .partial }
        if card.id.isImport { return item?.downloaded == true ? .imported : .missing }
        return item?.downloaded == true ? .stored : .online
    }
}

struct FileLabelEditor: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let cards: [Card]
    @State private var titles = [BookID: String]()
    @State private var artist = ""
    @State private var applyArtist = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField(cards.count > 1 ? "批量设置作者" : "作者", text: $artist)
                        .autocorrectionDisabled().submitLabel(.done)
                        .accessibilityIdentifier("edit-artist")
                        .onChange(of: artist) { _, _ in applyArtist = true }
                    if cards.count > 1 { Toggle("应用至全部所选作品", isOn: $applyArtist) }
                } header: { Text("作者") }
                Section {
                    ForEach(cards) { card in
                        HStack(spacing: 4) {
                            TextField(store.library[card.id]?.unedited.title ?? card.title,
                                      text: Binding(get: { titles[card.id] ?? card.title }, set: { titles[card.id] = $0 }))
                                .autocorrectionDisabled().accessibilityIdentifier("edit-file-title")
                            if !(titles[card.id] ?? card.title).isEmpty {
                                Button { titles[card.id] = "" } label: {
                                    Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary).frame(width: 44, height: 44)
                                }.buttonStyle(.plain).accessibilityLabel("清空显示名称").accessibilityIdentifier("edit-file-clear")
                            }
                        }
                    }
                } header: { Text("显示名称") } footer: {
                    Text("只在书库内显示，原文件和文件名保持不变。清空名称可恢复原名。")
                }
                Button("恢复原始名称和作者", role: .destructive) {
                    for card in cards { store.library.setFileLabels(card.id, title: nil, artist: nil) }
                    finish()
                }
            }
            .navigationTitle("编辑展示信息").compactTitle()
            .onAppear {
                if cards.count == 1, let card = cards.first { artist = card.author ?? "" }
            }
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) { Button("保存") { save() }.accessibilityIdentifier("edit-file-save") }
            }
        }
    }

    private func save() {
        func clean(_ value: String?) -> String? {
            let trimmed = value?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
            return trimmed.isEmpty ? nil : String(trimmed.prefix(160))
        }
        for card in cards {
            let entry = store.library[card.id]
            let title = titles[card.id].map { clean($0) } ?? entry?.fileLabels?.title
            let name = applyArtist && (cards.count > 1 || card.author != artist) ? clean(artist) : entry?.fileLabels?.artist
            store.library.setFileLabels(card.id, title: title, artist: name)
        }
        finish()
    }
    private func finish() { store.tastesChanged(); store.persist(); dismiss() }
}

struct FileReview: View {
    @Environment(ShelfStore.self) private var store
    @State private var reconnect: Card?
    var body: some View {
        let report = store.library.fileMatches
        List {
            if !report.missing.isEmpty {
                Section {
                    ForEach(report.missing) { item in
                        Button { reconnect = item } label: {
                            Label(item.title, systemImage: "link").frame(minHeight: 44)
                        }
                    }
                    NavigationLink(value: Route.folders) { Label("管理挂载与授权", systemImage: "key") }
                } header: { Text("暂时失效") } footer: {
                    Text("重新授权原文件夹，或选择移动后的文件沿用书签和进度。已有记录的目标会受到保护。")
                }
            }
            groups("逐页内容相同", report.copies)
            groups("压缩包目录相同 · 待核对", report.possible)
            groups("同名作品 · 待核对", report.names)
        }
        .overlay {
            if report.empty { ContentUnavailableView("未发现重复或失效的文件", systemImage: "checkmark.circle") }
        }
        .navigationTitle("检查本机文件").compactTitle()
        .sheet(item: $reconnect) { card in ReconnectSheet(old: card) }
    }

    @ViewBuilder private func groups(_ title: String, _ groups: [[Card]]) -> some View {
        ForEach(groups.indices, id: \.self) { number in
            Section {
                ForEach(groups[number]) { item in
                    NavigationLink(value: Route.book(item)) {
                        BookRow(card: item, detail: item.mountedSource?.path.joined(separator: "/") ?? item.versionSummary)
                    }
                }
            } header: { Text(title) } footer: { Text("可在详情中关联或拆分版本。这里会保留所有副本。") }
        }
    }
}

private struct ReconnectSheet: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    let old: Card
    @State private var target: Card?
    @State private var error = false
    var body: some View {
        let candidates = store.library.items(.device).filter { entry in
            entry.card.id.folder == old.id.folder && entry.card.mountedSource?.kind == old.mountedSource?.kind
        }
        NavigationStack {
            List {
                Section {
                    ForEach(candidates, id: \.card.id) { entry in
                        let locked = entry.hasEdits || store.library.referenced(entry.card.id)
                        Button { target = entry.card } label: {
                            BookRow(card: entry.card, detail: locked ? "已有独立记录" : entry.card.mountedSource?.path.joined(separator: "/") ?? "")
                        }.disabled(locked)
                    }
                } header: { Text("为《\(old.title)》选择文件") } footer: {
                    Text("请核对页码和内容。只允许选择同一挂载位置中还没有独立记录的文件。")
                }
            }
            .navigationTitle("重新关联文件").compactTitle()
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("取消") { dismiss() } } }
            .confirmationDialog("沿用原作品的进度与书签？", isPresented: Binding(get: { target != nil }, set: { if !$0 { target = nil } }),
                                titleVisibility: .visible, presenting: target) { card in
                Button("确认关联") {
                    if store.library.reconnect(old.id, to: card.id) { store.persist(); dismiss() }
                    else { error = true }
                }
            } message: { item in Text(item.title) }
            .alert("此来源已有记录、页数不足或文件已发生变化。", isPresented: $error) { Button("好") {} }
        }
    }
}
