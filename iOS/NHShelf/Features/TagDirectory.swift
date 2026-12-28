import SwiftUI

struct TagDirectory: View {
    @Environment(ShelfStore.self) private var store
    @Environment(\.dynamicTypeSize) private var typeSize
    @State private var group = TagGroup.tag
    @State private var batch = Batch(group: .tag, page: 1)
    @State private var tags = [Tag]()
    @State private var count = 1
    @State private var problem: String?
    @State private var fetching = false
    @State private var loaded = 0
    @State private var query = ""
    @State private var local = false
    @State private var cachedPage: TagPage?
    @Environment(BookNavigation.self) private var navigation

    private var shortcuts: [Tag] {
        var seen = Set<String>()
        let recents = store.options.keepSearches && !store.privateMode ? store.library.recentTags ?? [] : []
        return ((store.library.starredTags ?? []) + recents).filter { seen.insert($0.ruleKey).inserted }
    }

    private var matches: [Tag] {
        let needle = query.trimmingCharacters(in: .whitespacesAndNewlines)
        var seen = Set<Int>()
        return (tags + (cachedPage?.result ?? [])).filter { tag in
            seen.insert(tag.id).inserted && (needle.isEmpty || tag.name.localizedStandardContains(needle)
                || tag.titleForMenu.localizedStandardContains(needle))
        }
    }

    private struct Batch: Equatable {
        let group: TagGroup
        let page: Int
        let id = UUID()
    }

    var body: some View {
        List {
            let picker = Picker("类型", selection: $group) {
                ForEach(TagGroup.allCases, id: \.self) { type in Text(type.title).tag(type) }
            }
            Group {
                if typeSize.isAccessibilitySize { picker.pickerStyle(.menu) }
                else {
                    ViewThatFits(in: .horizontal) {
                        picker.pickerStyle(.segmented).frame(minWidth: 350, maxWidth: .infinity)
                        picker.pickerStyle(.menu)
                    }
                }
            }
            .listRowSeparator(.hidden)

            let items = matches
            #if DEBUG || os(macOS)
            let scope = local ? "含本机缓存" : store.profile == .demo ? "演示书库" : "已加载的在线结果"
            #else
            let scope = local ? "含本机缓存" : "已加载的在线结果"
            #endif
            Text("\(scope) · \(items.count) 项").font(.footnote).foregroundStyle(.secondary)
                .listRowSeparator(.hidden)
            if problem != nil && !items.isEmpty {
                Button { batch = Batch(group: group, page: loaded + 1) } label: {
                    Label("更新失败，点按重试", systemImage: "arrow.clockwise")
                }
            }
            ForEach(items) { tag in
                NavigationLink(value: Route.tag(tag)) {
                    HStack {
                        if let region = tag.languageMark?.region { LanguageFlag(region: region) }
                        Text(tag.titleForMenu)
                        if store.library.starredTags?.contains(where: { $0.ruleKey == tag.ruleKey }) == true {
                            Image(systemName: "star.fill").foregroundStyle(.tint).font(.caption)
                        }
                        Spacer()
                        if let count = tag.count, count > 0 {
                            Text(count.formatted()).font(.subheadline.monospacedDigit()).foregroundStyle(.secondary)
                        }
                    }
                }
                .accessibilityIdentifier("directory-tag-\(tag.id)")
                .accessibleMenu { TagCommands(tag: tag, store: store, navigation: navigation) }
            }
            if items.isEmpty && !query.isEmpty { ContentUnavailableView.search(text: query) }
            Group {
                if fetching { ProgressView().frame(maxWidth: .infinity) }
                else if let problem, items.isEmpty {
                    Button { batch = Batch(group: group, page: loaded + 1) } label: {
                        Label(problem, systemImage: "arrow.clockwise")
                    }
                } else if problem == nil && loaded < count {
                    Button("加载更多") { batch = Batch(group: group, page: loaded + 1) }
                } else if items.isEmpty && query.isEmpty {
                    ContentUnavailableView("暂无标签", systemImage: "tag")
                }
            }.listRowSeparator(.hidden)
        }
        .listStyle(.plain)
        .followsNavigationPreference()
        .navigationTitle("标签").compactTitle()
        .searchable(text: $query, placement: .shelfSearch, prompt: "仅筛选已加载的标签")
        .toolbar {
            if !shortcuts.isEmpty {
                ToolbarItem {
                    Menu {
                        if let pinned = store.library.starredTags, !pinned.isEmpty {
                            Section("常用") { shortcutItems(pinned) }
                        }
                        if store.options.keepSearches, !store.privateMode, let recents = store.library.recentTags, !recents.isEmpty {
                            Section("最近浏览") { shortcutItems(recents) }
                            Button("清空最近浏览", role: .destructive) { store.library.recentTags = nil; store.persist() }
                        }
                    } label: { Label("常用与最近", systemImage: "star") }.accessibilityIdentifier("directory-shortcuts")
                }
            }
        }
        .onChange(of: group) { _, group in
            tags = []
            cachedPage = nil
            local = false
            query = ""
            loaded = 0
            count = 1
            batch = Batch(group: group, page: 1)
        }
        .task(id: batch) { await fetch(batch) }
    }

    private func shortcutItems(_ tags: [Tag]) -> some View {
        ForEach(tags, id: \.ruleKey) { tag in
            Button(tag.titleForMenu) { navigation.path.append(Route.tag(tag)) }
        }
    }

    private func fetch(_ request: Batch) async {
        guard request.page > loaded else { return }
        fetching = true
        problem = nil
        let permission = store.disk.privacy.ticket
        if permission != nil, let cache = await store.disk.cachedTags(request.group, page: request.page),
           store.active, !Task.isCancelled, request == batch {
            cachedPage = cache
            local = true
        }
        guard store.active, !Task.isCancelled, request == batch else { return }
        defer { if request == batch { fetching = false } }
        do {
            let result = try await store.api.directory(request.group, page: request.page)
            try Task.checkCancellation()
            guard store.active, request == batch else { return }
            var seen = Set(tags.map(\.id))
            tags.append(contentsOf: result.result.filter { seen.insert($0.id).inserted })
            count = result.numPages
            loaded = request.page
            local = false
            cachedPage = nil
            await store.disk.cacheTags(result, group: request.group, page: request.page, permission: permission)
        } catch {
            if !Task.isCancelled && request == batch { problem = ShelfError.message(error) }
        }
    }
}

struct TagCommands: View {
    let tag: Tag
    let store: ShelfStore
    var navigation: BookNavigation?
    var body: some View {
        let favorite = store.library.starredTags?.contains(where: { $0.ruleKey == tag.ruleKey }) == true
        let followed = store.library.follows?.contains(where: { $0.keys == [tag.ruleKey] }) == true
        let excluded = store.library.explore.options.excluded.contains {
            BookTraits.normalized($0) == BookTraits.normalized(tag.typedName)
        }
        Button { store.togglePinnedTag(tag) } label: {
            Label(favorite ? "移出常用标签" : "加入常用标签", systemImage: favorite ? "star.slash" : "star")
        }
        Button { store.toggleFollow([tag]) } label: {
            let title = followed ? "取消关注" : "关注"
            Label(store.privateMode ? title + "并保存" : title, systemImage: followed ? "bell.slash" : "bell")
        }
        Button { store.toggleExclusion(tag) } label: {
            let title = excluded ? "解除排除" : "从探索中排除"
            Label(store.privateMode ? "本次" + title : title, systemImage: excluded ? "eye" : "eye.slash")
        }
        if let navigation {
            Button {
                let query = store.profile == .demo ? tag.localized : tag.siteQuery ?? tag.name
                navigation.path.append(Route.query(query))
            } label: { Label("搜索此标签", systemImage: "magnifyingglass") }
        }
    }
}
