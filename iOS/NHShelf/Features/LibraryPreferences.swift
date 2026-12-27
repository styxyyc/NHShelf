import SwiftUI

struct ReadingSummary {
    var active = 0, favorites = 0, marked = 0, later = 0, finished = 0, downloaded = 0
    var seconds: TimeInterval = 0
}

extension Library {
    var summary: ReadingSummary {
        entries.values.reduce(into: ReadingSummary()) { result, item in
            guard item.sourceMissing != true else { return }
            if item.page > 0 && !item.finished { result.active += 1 }
            if item.finished { result.finished += 1 }
            if item.favorite { result.favorites += 1 }
            if !item.bookmarks.isEmpty { result.marked += 1 }
            if item.laterAt != nil { result.later += 1 }
            if item.downloaded { result.downloaded += 1 }
            result.seconds += item.readingSeconds ?? 0
        }
    }
}

struct ReadingStatistics: View {
    @Environment(ShelfStore.self) private var store
    var body: some View {
        let summary = store.library.summary
        let recent = store.library.items(.history).prefix(8)
        Form {
            Section {
                LabeledContent("阅读时长", value: duration(summary.seconds))
                LabeledContent("正在阅读", value: "\(summary.active) 本")
                LabeledContent("已读完", value: "\(summary.finished) 本")
                LabeledContent("已下载或导入", value: "\(summary.downloaded) 本")
            } footer: {
                Text("时长从本版开始统计，仅记录前台阅读时间，不计入无痕阅读。")
            }
            if !recent.isEmpty {
                Section("最近阅读") {
                    ForEach(recent, id: \.card.id) { entry in
                        Button { store.read(entry.card) } label: {
                            BookRow(card: entry.card, detail: detail(entry), progress: entry)
                                .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain).bookActions(entry.card)
                    }
                    Button("查看完整历史") { store.showShelf(.history) }
                }
            }
        }
    }

    private func duration(_ seconds: TimeInterval) -> String {
        Duration.seconds(seconds).formatted(.units(allowed: [.hours, .minutes, .seconds], width: .wide, maximumUnitCount: 2))
    }

    private func detail(_ entry: Entry) -> String {
        let when = entry.lastRead?.formatted(.relative(presentation: .named)) ?? ""
        if let time = entry.readingSeconds, time > 0 { return when + " · " + duration(time) }
        return when
    }
}

struct NetworkPreferences: View {
    @Environment(ShelfStore.self) private var store
    @State private var usage: StorageUsage?
    @State private var clearing = false
    @State private var prompt = false

    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                Toggle("自动加载下一页列表", isOn: $store.options.autoPage)
                    .accessibilityIdentifier("auto-next-page")
                Toggle("预载探索前后各两张封面", isOn: $store.options.preloadExplore)
                Toggle("自动同步在线收藏", isOn: $store.options.autoSyncFavorites)
                Toggle("自动刷新挂载目录", isOn: $store.options.refreshFolders)
                Toggle("仅 Wi-Fi 下载", isOn: $store.options.downloadWiFi).accessibilityIdentifier("download-wifi")
            } header: {
                Text("自动加载")
            } footer: {
                Text("访问收藏或本机书架时按需更新。关闭后可下拉刷新。在线漫画的预加载页数在「阅读与手势」中设置。")
            }

            Section {
                Picker("图片缓存上限", selection: $store.options.imageCacheMB) {
                    ForEach([64, 128, 256, 384, 512, 1024, 2048], id: \.self) { mb in
                        Text(mb < 1024 ? "\(mb) MB" : "\(mb / 1024) GB").tag(mb)
                    }
                }.accessibilityIdentifier("cache-limit")
                LabeledContent("浏览缓存", value: bytes(usage?.cache))
                LabeledContent("下载与导入", value: bytes(usage?.localBooks))
                Button { prompt = true } label: {
                    HStack {
                        Text("清理缓存")
                        if clearing { Spacer(); ProgressView().controlSize(.small) }
                    }
                }.disabled(clearing).accessibilityIdentifier("clear-cache")
            } header: {
                Text("本机存储")
            } footer: {
                Text("达到上限后优先清理较久未使用的图片。挂载文件夹中的原件保留在原位置，不计入应用占用。")
            }
            Section {
                NavigationLink(value: Route.folders) { PreferenceLabel(title: "挂载文件夹", symbol: "folder") }
                Button { store.select(.downloads) } label: { Label("管理下载和导入", systemImage: "arrow.down.circle") }
            }
        }
        .task(id: store.options.imageCacheMB) {
            await store.images.setCacheLimit(megabytes: store.options.imageCacheMB)
            usage = try? await store.disk.paths.storageUsage()
        }
        .confirmationDialog("清理浏览缓存？", isPresented: $prompt, titleVisibility: .visible) {
            Button("清理", role: .destructive) {
                clearing = true
                Task {
                    await store.clearCache()
                    usage = try? await store.disk.paths.storageUsage()
                    clearing = false
                    if store.notice == nil { store.hint("缓存已清理", symbol: "checkmark") }
                }
            }.accessibilityIdentifier("confirm-clear-cache")
            Button("取消", role: .cancel) {}
        } message: { Text("将清除缓存图片、列表和临时导出文件。保留下载、导入、挂载、书签和阅读进度。") }
    }

    private func bytes(_ count: Int64?) -> String {
        guard let count else { return "正在计算…" }
        if count == 0 { return "0 KB" }
        return ByteCountFormatter.string(fromByteCount: count, countStyle: .file)
    }
}

struct PrivacyPreferences: View {
    @Environment(Accounts.self) private var accounts
    @Environment(ShelfStore.self) private var store
    @State private var action: Reset?
    private enum Reset: String, Identifiable {
        case searches = "清空搜索记录", history = "清除阅读记录", feedback = "重置推荐偏好", settings = "恢复本机偏好设置"
        var id: String { rawValue }
        var details: String {
            switch self {
            case .searches: "只影响当前书库在这台设备上保存的最近搜索。"
            case .history: "清除当前书库的阅读进度、时长和历史。保留收藏、待读、书签、文件和阅读方案。"
            case .feedback: "移除喜欢、跳过和屏蔽记录。保留收藏。"
            case .settings: "恢复本机的主题、导航、书架、操作、网络和隐私开关。保留应用图标、阅读方案、账号及书库数据。"
            }
        }
    }

    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                Toggle("全局隐私模式", isOn: $store.privateMode).accessibilityIdentifier("global-private")
                if store.privateMode {
                    Toggle("重新启动时退出隐私模式", isOn: $store.exitPrivate).accessibilityIdentifier("exit-private-next")
                }
                NavigationLink {
                    DeviceLockSettings(access: accounts.access)
                } label: {
                    LabeledContent("应用锁与后台遮盖", value: accounts.access.enabled ? "已开启" : "设置")
                }.accessibilityIdentifier("privacy-lock")
            } footer: {
                Text("隐私模式会隐藏最近内容，暂停阅读、搜索、探索记录、推荐学习、备份和同步。手动收藏、关注、书签和下载仍会保存，退出后恢复原偏好。应用锁只保护本机访问。")
            }
            Section {
                Toggle("保存阅读记录", isOn: $store.options.keepHistory)
                    .accessibilityIdentifier("save-history")
                Toggle("保存最近搜索", isOn: $store.options.keepSearches)
                    .accessibilityIdentifier("save-searches")
            } footer: {
                Text("关闭阅读记录后，默认使用无痕阅读，不更新进度、时长或历史。手动添加的书签仍会保存。关闭开关会保留已有记录。")
            }
            Section {
                Toggle("隐藏提示中的作品名", isOn: $store.hideTitles).accessibilityIdentifier("hide-hint-titles")
            }
            Section("当前书库") {
                reset(.searches).disabled(store.library.recentSearches?.isEmpty != false && store.library.recentTags?.isEmpty != false)
                reset(.history).disabled(!store.library.entries.values.contains { $0.page > 0 || $0.readingSeconds != nil })
                reset(.feedback).disabled(store.library.explore.feedback.isEmpty)
            }
            .disabled(store.privateMode)
            Section { reset(.settings) }
        }
        .confirmationDialog((action?.rawValue ?? "") + "？", isPresented: Binding(
            get: { action != nil }, set: { if !$0 { action = nil } }), titleVisibility: .visible, presenting: action) { target in
                Button(target.rawValue, role: .destructive) {
                    switch target {
                    case .history: store.clearReadingActivity()
                    case .searches: store.library.recentSearches = nil; store.library.recentTags = nil; store.persist()
                    case .feedback: store.resetExploreFeedback()
                    case .settings: store.options = AppOptions()
                    }
                    store.hint("已完成", symbol: "checkmark")
                }
                Button("取消", role: .cancel) {}
            } message: { Text($0.details) }
    }

    private func reset(_ item: Reset) -> some View {
        Button(item.rawValue) { action = item }.tint(.primary)
    }
}

private struct DeviceLockSettings: View {
    @Bindable var access: PrivacyAccess
    var body: some View {
        Form {
            Section {
                Toggle("使用应用锁", isOn: Binding(get: { access.enabled }, set: { value in
                    Task { await access.setEnabled(value) }
                })).disabled(access.evaluating).accessibilityIdentifier("enable-device-lock")
                if access.enabled {
                    Picker("离开后重新验证", selection: $access.delay) {
                        ForEach(LockDelay.allCases, id: \.self) { Text($0.title).tag($0) }
                    }
                    Button("立即锁定") { access.lockNow() }.disabled(access.evaluating)
                }
                if access.evaluating { ProgressView("正在验证…") }
                if let problem = access.problem { Text(problem).font(.callout).foregroundStyle(.secondary) }
            } footer: {
                Text("每次启动时通过面容 ID、触控 ID 或设备密码验证。系统选择可用的验证方式。开启和关闭应用锁都需要验证。")
            }
            Section {
                Toggle("后台遮盖书库", isOn: Binding(get: { access.cover || access.enabled || access.privacy },
                                                set: { access.cover = $0 }))
                    .disabled(access.enabled || access.privacy)
                    .accessibilityIdentifier("cover-switcher")
            } footer: { Text("使用应用锁或隐私模式时始终遮盖任务切换画面。") }
        }
        .navigationTitle("应用锁与后台遮盖").compactTitle()
    }
}

