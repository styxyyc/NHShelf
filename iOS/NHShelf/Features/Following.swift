import SwiftUI

struct FollowResults<Header: View>: View {
    @Environment(ShelfStore.self) private var store
    @ViewBuilder var header: () -> Header
    @State private var editing = false
    var body: some View {
        let cards = store.library.following?.cards ?? []
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 12) {
                header()
                HStack {
                    Button { editing = true } label: {
                        Label("管理关注", systemImage: "person.2").frame(minHeight: 44)
                    }.accessibilityIdentifier("follow-edit")
                    Spacer()
                    if store.loadingFollows { ProgressView().controlSize(.small) }
                    Button {
                        store.library.markFollowsSeen()
                        store.persist()
                    } label: {
                        Text("标为已看").frame(minHeight: 44).contentShape(Rectangle())
                    }.disabled(cards.isEmpty)
                }.font(.subheadline).padding(.horizontal, 18)
                if let error = store.followError {
                    Button { Task { await store.refreshFollows(.retry) } } label: {
                        Label(error + " · 重试", systemImage: "arrow.clockwise").font(.subheadline)
                            .frame(minHeight: 44).contentShape(Rectangle())
                    }.disabled(store.loadingFollows).padding(.horizontal, 18)
                }
                if !cards.isEmpty {
                    BookGrid(cards: cards)
                } else if !store.loadingFollows {
                    ContentUnavailableView("暂无符合关注条件的作品", systemImage: "bell")
                }
                if store.library.following?.more.isEmpty == false {
                    Button { Task { await store.refreshFollows(.next) } } label: {
                        Text("加载更多").frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
                    }.disabled(store.loadingFollows)
                }
            }.padding(.top, 6).padding(.bottom, 18)
        }
        .followsNavigationPreference()
        .refreshable { await store.refreshFollows(.refresh) }
        .task(id: store.library.follows?.map(\.id)) { await store.refreshFollows() }
        .sheet(isPresented: $editing) { FollowEditor() }
    }
}

struct FollowEditor: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    var extra: [Tag] = []
    @State private var selected = Set<String>()
    @State private var text = ""
    @State private var tags = [Tag]()
    private var matches: [Tag] {
        tags.filter { text.isEmpty || $0.localized.localizedStandardContains(text) || $0.name.localizedStandardContains(text) }
    }

    var body: some View {
        let picked = tags.filter { selected.contains($0.ruleKey) }
        let existing = store.library.follows?.contains { $0.keys == selected } == true
        NavigationStack {
            List {
                if let rules = store.library.follows, !rules.isEmpty {
                    Section("已关注") {
                        ForEach(rules) { rule in
                            HStack {
                                Text(rule.title).lineLimit(3)
                                Spacer()
                                Button("取消关注", role: .destructive) { store.toggleFollow(rule.tags) }
                                    .buttonStyle(.borderless).font(.subheadline)
                                    .frame(minHeight: 44).fixedSize()
                            }
                        }
                    }
                }
                Section {
                    ForEach(matches, id: \.ruleKey) { tag in
                        Button {
                            if !selected.insert(tag.ruleKey).inserted { selected.remove(tag.ruleKey) }
                        } label: {
                            HStack {
                                Text(tag.titleForMenu).foregroundStyle(.primary)
                                Spacer()
                                Text(TagGroup(rawValue: tag.type)?.title ?? "本机").font(.caption).foregroundStyle(.secondary)
                                if selected.contains(tag.ruleKey) { Image(systemName: "checkmark") }
                            }.contentShape(Rectangle())
                        }
                        .accessibilityAddTraits(selected.contains(tag.ruleKey) ? .isSelected : [])
                        .accessibilityIdentifier("follow-tag-" + String(tag.id))
                    }
                } header: {
                    Text("新建关注 · 已选 \(picked.count) 项")
                } footer: {
                    Text("选择多个标签时，作品需要同时满足全部条件。本机独有的标签仅用于本地匹配。")
                }
            }
            .searchable(text: $text, prompt: "在已有标签中查找")
            .navigationTitle("管理关注").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("关闭") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(existing ? "已关注" : "关注") {
                        store.toggleFollow(picked)
                        dismiss()
                    }.disabled(picked.isEmpty || existing)
                    .accessibilityIdentifier("follow-save")
                }
            }
            .task {
                var seen = Set<String>()
                let choices = extra + (store.library.follows ?? []).flatMap(\.tags) + (store.library.starredTags ?? [])
                let recents = store.options.keepSearches && !store.privateMode ? store.library.recentTags ?? [] : []
                #if DEBUG || os(macOS)
                let available = choices + recents + (store.profile == .demo ? DemoCatalog.all.flatMap(\.tags) : [])
                #else
                let available = choices + recents
                #endif
                tags = (available + store.library.entries.values.flatMap(\.card.tags)).filter {
                    !$0.name.isEmpty && seen.insert($0.ruleKey).inserted
                }
            }
        }
    }
}
