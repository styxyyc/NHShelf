import SwiftUI

struct FilterSheet: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(ShelfStore.self) private var store
    @State private var filter: Filters
    let ranked: Bool
    let apply: (Filters) -> Void
    init(initial: Filters, ranked: Bool = false, apply: @escaping (Filters) -> Void) {
        self.apply = apply
        self.ranked = ranked
        self.filter = initial
    }

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Picker("语言", selection: $filter.language) {
                        Text("全部").tag("")
                        ForEach(["中文", "英文", "日文", "韩文", "无字"], id: \.self) { Text($0).tag($0) }
                    }
                    .accessibilityIdentifier("filter-language")
                    if !ranked {
                        Picker("顺序", selection: $filter.sort) {
                            ForEach(Filters.Sort.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                        }
                    }
                    TextField("标题或编号", text: $filter.keyword).normalTextEntry()
                } footer: {
                    Text(ranked ? "筛选已载入的作品，保留榜单原始名次。" : "筛选已载入的作品，翻页时保留条件。")
                }
                Section {
                    limits("页数", minimum: $filter.minPages, maximum: $filter.maxPages)
                    limits("收藏数", minimum: $filter.minLikes, maximum: $filter.maxLikes)
                    if !filter.valid { Text("请检查数值范围").foregroundStyle(.red) }
                }
                Section {
                    Picker("书库", selection: $filter.state) {
                        ForEach(Filters.State.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                    if !store.privateMode {
                        Picker("进度", selection: $filter.progress) {
                            ForEach(Filters.Progress.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                        }
                    }
                }
                Section {
                    TextField("作者", text: $filter.author).normalTextEntry()
                    TextField("包含标签", text: $filter.include).normalTextEntry()
                    TextField("排除标签", text: $filter.exclude).normalTextEntry()
                } footer: { Text("多项用逗号分隔") }
                Button("重置") { filter = Filters() }
            }
            .scrollDismissesKeyboard(.interactively)
            .navigationTitle("筛选").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") { apply(filter); dismiss() }.disabled(!filter.valid)
                }
            }
        }
        .presentationDetents([.medium, .large])
        .presentationDragIndicator(.visible)
    }

    private func limits(_ label: String, minimum: Binding<Int?>, maximum: Binding<Int?>) -> some View {
        LabeledContent(label) {
            HStack {
                TextField("最少", value: minimum, format: .number.grouping(.never)).numberEntry()
                    .accessibilityLabel("\(label)下限")
                Text("–").foregroundStyle(.secondary)
                TextField("最多", value: maximum, format: .number.grouping(.never)).numberEntry()
                    .accessibilityLabel("\(label)上限")
            }.multilineTextAlignment(.center)
            .frame(maxWidth: 214)
        }
    }
}
