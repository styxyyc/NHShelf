import SwiftUI

/// A sheet always targets the book that was visible when it was opened.
/// Explicit choices never change the user's favorites or site account.
struct ExploreLess: View {
    private enum Scope: String, CaseIterable {
        case work = "仅此作品", similar = "相似作品", traits = "指定标签", language = "语言"
    }

    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @Environment(\.dynamicTypeSize) private var type
    let card: Card
    private let previous: Vote?
    @State private var scope: Scope
    @State private var chosen: Set<Int>
    @State private var language: String
    @State private var detent: PresentationDetent
    @State private var fetching = false
    @State private var retry = 0

    init(card: Card, previous: Vote?) {
        self.card = card
        self.previous = previous
        let ids = previous?.lessTagIDs ?? []
        let selected: Scope = !ids.isEmpty ? .traits : previous != nil && previous?.lessTagIDs == nil ? .similar : .work
        _scope = State(initialValue: previous?.language != nil ? .language : selected)
        _language = State(initialValue: previous?.language ?? card.languages.first ?? "")
        _chosen = State(initialValue: ids)
        _detent = State(initialValue: selected == .traits ? .large : .medium)
    }

    private var activeCard: Card? {
        guard let now = store.library.explore.deck.current, now.id == card.id else { return nil }
        return now
    }

    private var details: String {
        switch scope {
        case .language: "降低所选语言的推荐权重，仍可能出现。永久排除请使用标签菜单。"
        case .work: "之后的推荐会跳过这本作品。其他作品不受影响。"
        case .similar: "跳过这本作品，并减少题材、作者相近的推荐。"
        case .traits: "跳过这本作品，同时减少含所选作者或标签的推荐。可以多选。"
        }
    }

    var body: some View {
        let work = activeCard ?? card
        let available = Set(work.feedbackTraits.map(\.id))
        let incomplete = work.id.remote != nil && !work.tagsComplete
        let valid = activeCard != nil && !store.exploration.loading
        NavigationStack {
            Form {
                Section {
                    HStack(spacing: 14) {
                        Poster(card: work, radius: 7, pixels: 220).frame(width: 54)
                        VStack(alignment: .leading, spacing: 6) {
                            Text(work.title).font(.headline).lineLimit(3).accessibilityIdentifier("less-title")
                            if !work.caption.isEmpty {
                                Text(work.caption).font(.subheadline).foregroundStyle(.secondary)
                            }
                        }
                    }.padding(.vertical, 3)
                    let picker = Picker("少看范围", selection: $scope) {
                        ForEach(Scope.allCases, id: \.self) { option in
                            if (option != .language || !work.languages.isEmpty) &&
                                (option != .traits || !available.isEmpty || incomplete || scope == .traits) {
                                Text(option.rawValue).tag(option)
                            }
                        }
                    }.accessibilityIdentifier("less-scope")
                    if type.isAccessibilitySize { picker.pickerStyle(.menu) }
                    else { picker.pickerStyle(.segmented) }
                } footer: {
                    Text(activeCard == nil ? "当前推荐已更新，请返回后重新选择。" : details)
                }
                if scope == .language {
                    Picker("降低权重", selection: $language) {
                        ForEach(work.languages, id: \.self) { Text($0).tag($0) }
                    }.accessibilityIdentifier("less-language")
                }
                if previous != nil {
                    Button {
                        store.resetExploreFeedback(key: card.id.key)
                        store.hint("已撤销少看", symbol: "arrow.uturn.backward")
                        dismiss()
                    } label: { Label("撤销少看", systemImage: "arrow.uturn.backward") }
                    .accessibilityIdentifier("less-undo")
                }
                if scope == .traits {
                    if incomplete {
                        if fetching { ProgressView("正在获取标签…") }
                        else {
                            Button("重试加载其余标签") { retry += 1 }
                        }
                    }
                    ForEach(work.tagSections) { section in
                        let tags = section.tags.filter { available.contains($0.id) }
                        if !tags.isEmpty {
                            Section(section.title) {
                                ForEach(tags) { tag in
                                    Toggle(tag.localized, isOn: Binding(get: { chosen.contains(tag.id) }, set: { enabled in
                                        if enabled { chosen.insert(tag.id) } else { chosen.remove(tag.id) }
                                    }))
                                    .accessibilityIdentifier("less-tag-\(tag.id)")
                                }
                            }
                        }
                    }
                }
            }
            .formStyle(.grouped)
            .navigationTitle("少看").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }.accessibilityIdentifier("less-cancel")
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("确定") {
                        let ids: Set<Int>? = switch scope {
                        case .work, .language: []
                        case .similar: nil
                        case .traits: chosen.intersection(available)
                        }
                        store.reactToRecommendation(.skip, for: card.id, lessTagIDs: ids,
                                                    language: scope == .language ? language : nil)
                        dismiss()
                    }
                    .disabled(!valid || (scope == .language && !work.languages.contains(language)) || (scope == .traits && chosen.isDisjoint(with: available)))
                    .accessibilityIdentifier("less-apply")
                }
            }
            .onChange(of: scope) { _, value in
                if value == .traits { detent = .large }
            }
            .task(id: scope == .traits ? retry : nil) {
                guard scope == .traits, incomplete, activeCard != nil else { return }
                fetching = true
                await store.resolveExploreTags(for: card.id)
                fetching = false
            }
        }
        .presentationDetents([.medium, .large], selection: $detent)
        .presentationDragIndicator(.visible)
        .presentationBackground(Color.canvas)
    }
}
