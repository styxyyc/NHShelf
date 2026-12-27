import SwiftUI

struct RecommendationPreferences: View {
    @Environment(ShelfStore.self) private var store
    private var options: ExplorePreferences { store.library.explore.options }
    private func setting<T>(_ key: WritableKeyPath<ExplorePreferences, T>) -> Binding<T> {
        Binding(get: { options[keyPath: key] }, set: {
            var value = options
            value[keyPath: key] = $0
            store.applyExplorationOptions(value)
        })
    }

    var body: some View {
        Form {
            Section {
                Picker("每批作品", selection: setting(\.size)) {
                    ForEach([6, 12, 20], id: \.self) { Text("\($0) 本").tag($0) }
                }
                .accessibilityIdentifier("recommendation-size")
                Picker("作品语言", selection: setting(\.language)) {
                    ForEach(ExploreLanguage.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
                .accessibilityIdentifier("recommendation-language")
                Stepper("探索比例  \(options.variety)%", value: setting(\.variety), in: 0...50, step: 5)
                    .accessibilityIdentifier("recommendation-variety")
            } header: { Text("下一批") } footer: {
                Text("比例越高，越容易遇到不同作者和题材。语言设为自动时，优先参考所选作品或常收藏的语言。在线模式下，以本机作品找相似会用作品编号或标签向站点查询，不上传文件。")
            }
            Section {
                Toggle("参考阅读进度", isOn: setting(\.learnReading))
                    .accessibilityIdentifier("recommendation-reading")
                Toggle("过滤重复版本", isOn: setting(\.filterEditions))
                NavigationLink {
                    ExcludedTerms()
                } label: {
                    LabeledContent("排除标签", value: options.excluded.isEmpty ? "无" : "\(options.excluded.count) 项")
                }.accessibilityIdentifier("recommendation-exclusions")
            } footer: {
                Text("连续阅读至少四分之一后才会影响推荐。无痕阅读不参与。关闭后会清除已学习的阅读偏好，保留阅读进度。")
            }
            Section {
                NavigationLink {
                    ExploreActivity()
                } label: {
                    LabeledContent("偏好与屏蔽记录", value: "\(store.library.explore.feedback.count) 项")
                }.accessibilityIdentifier("recommendation-history")
            } footer: {
                Text("滑到下一本只记录看过，14 天内尽量不重复。多看、少看和屏蔽只保存在本机，不修改站点收藏。")
            }
        }.formStyle(.grouped)
    }
}

private struct ExcludedTerms: View {
    @Environment(ShelfStore.self) private var store
    @State private var query = ""
    private var term: String { query.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var items: [String] { store.library.explore.options.excluded }

    var body: some View {
        Form {
            Section {
                HStack {
                    TextField("标签、作者或组别", text: $query).onSubmit { add() }
                    Button { add() } label: { Label("添加", systemImage: "plus.circle.fill").labelStyle(.iconOnly) }
                        .disabled(term.isEmpty)
                }
            } footer: {
                Text("按完整名称排除，忽略大小写。输入 artist:作者名 可限定类型。有排除项时，会略过标签不完整的作品。")
            }
            if !items.isEmpty {
                Section("已排除") {
                    ForEach(items, id: \.self) { item in
                        HStack {
                            Text(item)
                            Spacer()
                            Button { set(items.filter { $0 != item }) } label: {
                                Image(systemName: "minus.circle").foregroundStyle(.secondary)
                            }.buttonStyle(.borderless).accessibilityLabel("移除 \(item)")
                        }
                    }.onDelete { offsets in
                        var next = items
                        next.remove(atOffsets: offsets)
                        set(next)
                    }
                }
            }
        }.formStyle(.grouped).navigationTitle("排除标签").compactTitle()
    }
    private func add() {
        let terms = term.components(separatedBy: CharacterSet(charactersIn: "，,、\n"))
        var updated = items
        for text in terms {
            let normalized = BookTraits.normalized(text)
            if !normalized.isEmpty && !updated.contains(where: { BookTraits.normalized($0) == normalized }) {
                updated.append(text.trimmingCharacters(in: .whitespacesAndNewlines))
            }
        }
        set(updated)
        query = ""
    }
    private func set(_ list: [String]) {
        var options = store.library.explore.options
        options.excluded = list
        store.applyExplorationOptions(options)
    }
}

private struct ExploreActivity: View {
    @Environment(ShelfStore.self) private var store
    @State private var clearing = false
    private var explore: Exploration { store.library.explore }
    var body: some View {
        let votes = explore.votes
        let keys = explore.feedback.keys.sorted { (votes[$0]?.time ?? .distantPast) > (votes[$1]?.time ?? .distantPast) }
        List {
            Section {
                Button("清除看过记录", role: .destructive) {
                    store.library.explore.clearExposures()
                    store.library.exploreVisits = nil
                    store.tastesChanged()
                    store.persist()
                    store.hint("已清除看过记录", symbol: "checkmark")
                }.disabled(!explore.hasHistory)
                Button("清除偏好与屏蔽", role: .destructive) { clearing = true }.disabled(keys.isEmpty)
            } footer: { Text("清除后从下一批开始生效。当前和上一批仍可回看。") }
            if !keys.isEmpty {
                Section("偏好与屏蔽") {
                    ForEach(keys, id: \.self) { key in
                        let item = votes[key]
                        let value = explore.feedback[key]
                        HStack {
                            if let card = item?.card {
                                Poster(card: card, radius: 5, pixels: 160).frame(width: 42)
                            }
                            VStack(alignment: .leading, spacing: 5) {
                                Text(item?.card.title ?? store.library.entries[key]?.card.title ?? key).lineLimit(2)
                                HStack {
                                    Text(value == .like ? "多看" : value == .skip ? "少看" : value == .seen ? "已看过" : "已屏蔽")
                                    if let date = item?.time { Text(date, style: .date) }
                                }.font(.caption).foregroundStyle(.secondary)
                                if value == .skip {
                                    Text(item?.lessDescription ?? "相似作品")
                                        .font(.subheadline).foregroundStyle(.secondary)
                                        .accessibilityIdentifier("less-history-\(key)")
                                }
                            }
                            Spacer()
                            Button("撤销") { store.resetExploreFeedback(key: key) }.buttonStyle(.borderless)
                                .accessibilityIdentifier("feedback-undo-\(key)")
                        }
                    }
                }
            }
        }
        .navigationTitle("偏好与屏蔽记录").compactTitle()
        .confirmationDialog("清除全部偏好与屏蔽？", isPresented: $clearing, titleVisibility: .visible) {
            Button("清除", role: .destructive) { store.resetExploreFeedback() }
            Button("取消", role: .cancel) {}
        }
    }
}

struct ExploreHistory: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @State private var filter = Period.today
    @State private var clear = false
    let choose: (ExploreVisit) -> Void
    private enum Period: String, CaseIterable { case today = "今天", week = "近 7 天", liked = "多看", later = "加入待读" }
    private var visits: [ExploreVisit] {
        let calendar = Calendar.current
        let since = calendar.date(byAdding: .day, value: -6, to: calendar.startOfDay(for: Date())) ?? .distantPast
        return (store.library.exploreVisits ?? []).filter { row in
            guard !store.privateMode, store.library[row.card.id]?.sourceMissing != true else { return false }
            switch filter {
            case .today: return calendar.isDateInToday(row.time)
            case .week: return row.time >= since
            case .liked: return store.library.explore.feedback[row.card.id.key] == .like
            case .later: return store.library[row.card.id]?.laterAt != nil
            }
        }
    }
    var body: some View {
        NavigationStack {
            List {
                Picker("筛选", selection: $filter) {
                    ForEach(Period.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }.pickerStyle(.segmented).listRowSeparator(.hidden)
                let items = visits
                if items.isEmpty { ContentUnavailableView("暂无探索记录", systemImage: "clock") }
                ForEach(items) { visit in
                    Button { choose(visit) } label: {
                        let stamp = visit.time.formatted(date: .abbreviated, time: .shortened)
                        BookRow(card: visit.card, detail: "\(visit.mode.title) · \(stamp)")
                            .contentShape(Rectangle())
                    }.buttonStyle(.plain).accessibilityIdentifier("visit-" + visit.card.id.key)
                }
            }
            .listStyle(.plain).navigationTitle("探索历史").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } }
                ToolbarItem {
                    Menu {
                        Toggle("记录探索历史", isOn: Binding(get: { store.library.pauseExploreHistory != true }, set: {
                            store.library.pauseExploreHistory = !$0
                            store.persist()
                        }))
                        Button("清空探索历史", role: .destructive) { clear = true }
                    } label: { Label("历史选项", systemImage: "ellipsis.circle") }
                }
            }
            .confirmationDialog("清除探索历史和曝光记录？", isPresented: $clear, titleVisibility: .visible) {
                Button("清空", role: .destructive) {
                    store.library.exploreVisits = nil
                    store.library.explore.clearExposures()
                    store.tastesChanged()
                    store.persist()
                }
            } message: { Text("保留阅读历史、推荐偏好和收藏。") }
        }
    }
}
