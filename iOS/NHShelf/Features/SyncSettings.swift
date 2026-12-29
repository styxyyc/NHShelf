import SwiftUI
import UniformTypeIdentifiers

struct SyncSettings: View {
    @Environment(ShelfStore.self) private var store
    @Environment(Accounts.self) private var accounts
    @Environment(\.scenePhase) private var phase
    let sync: ReadingSync
    @State private var joining = false
    @State private var includeHistory = true
    @State private var selecting = false
    @State private var input = ""
    @State private var code = ""
    @State private var problem: String?
    @State private var stopping = false
    @State private var review = false

    var body: some View {
        Form {
            if store.privateMode {
                ContentUnavailableView("隐私模式已暂停同步", systemImage: "eye.slash",
                                       description: Text("退出隐私模式后可以查看同步状态。"))
            } else {
                if let problem = problem ?? sync.error {
                    Text(problem).foregroundStyle(.red)
                }
                if let status = sync.progress { ProgressView(status) }
                else if sync.busy { ProgressView("正在连接…") }
                if let link = sync.link {
                    active(link)
                } else if !sync.invalid { setup }
                if sync.link != nil || sync.invalid {
                    Section { Button("停止同步",role: .destructive) { stopping = true } }
                }
                scope
                #if os(iOS) && canImport(NHShelfRust)
                if store.profile != .demo {
                    Section { NavigationLink("Windows 阅读进度") { WindowsSettings(sync: store.windows) } }
                }
                #endif
            }
        }
        .preferencesForm()
        .disabled(sync.busy)
        .navigationTitle("设备间同步").compactTitle()
        .task { await sync.foreground(store) }
        .fileImporter(isPresented: $selecting,allowedContentTypes: [.folder]) { result in
            do {
                let folder = try result.get()
                let secret = input
                input = ""
                problem = nil
                Task { await sync.connect(store,folder: folder,joining: joining,code: secret,history: includeHistory) }
            } catch let error as CocoaError where error.code == .userCancelled {}
            catch { problem = ShelfError.message(error) }
        }
        .confirmationDialog("停止本机同步？共享目录和书库都会保留。请先另存同步码，以便重新连接。",isPresented: $stopping,
                            titleVisibility: .visible) {
            Button("停止同步",role: .destructive) { code = ""; Task { await sync.stop() } }
        }
        .confirmationDialog("保留已有接续进度，只从恢复的书库加入新记录？相同项目的差异可逐项选择。",isPresented: $review,
                            titleVisibility: .visible) {
            Button("核对并合并") { Task { await sync.run(store,review: true) } }
        }
        .onChange(of: phase) { _, stage in
            if stage != .active { code = "" }
            if stage == .background { input = "" }
        }
        .onDisappear { code = ""; input = "" }
    }

    @ViewBuilder private var setup: some View {
        Section {
            Picker("连接方式",selection: $joining) {
                Text("创建").tag(false)
                Text("加入").tag(true)
            }.pickerStyle(.segmented).accessibilityIdentifier("sync-mode")
            if joining {
                SecureField("从另一台设备取得的同步码",text: $input).normalTextEntry()
                    .accessibilityIdentifier("sync-join-code")
            }
            Toggle("同步阅读进度和历史",isOn: $includeHistory)
                .accessibilityIdentifier("sync-history")
        } header: { Text("自选文件夹 · " + store.profile.libraryName) } footer: {
            Text(joining ? "选择第一台设备使用的同一目录。首次会合并双方记录，重叠的阅读位置可以回退。"
                 : "选择可由两台设备访问的专用目录。设置完成后，在另一台设备打开相同书库，选择「加入」并输入同步码。")
        }
        Section {
            Button(joining ? "选择文件夹并加入" : "选择文件夹并开启同步") { selecting = true }
                .disabled(joining && input.isEmpty).accessibilityIdentifier("sync-choose")
        } footer: {
            Text("使用「文件」中的本机或共享目录。首次开启会合并进度、书签等记录，保留两端不同的书签。需要跨设备时，请选择两端可用的共享位置并等待文件传输完成。")
        }
    }

    @ViewBuilder private func active(_ link: SyncConnection) -> some View {
        Section {
            LabeledContent("同步文件夹",value: link.location.name)
            LabeledContent("所属书库",value: Profile(key:link.replica.profile)?.libraryName ?? "未识别的书库")
            LabeledContent("上次交换",value: link.lastSuccess?.formatted() ?? "尚未完成")
            if sync.pendingReview {
                Text("刚恢复了书库，自动同步已暂停。").foregroundStyle(.secondary)
                Button("核对恢复后的差异") { review = true }
            } else {
                Toggle("同步阅读进度和历史",isOn: Binding(get: { link.history },
                      set: { value in Task { await sync.run(store,history: value) } }))
                if link.history && !store.options.keepHistory {
                    Text("本机已关闭阅读记录。阅读进度和历史暂不同步。")
                        .font(.footnote).foregroundStyle(.secondary)
                }
                Button(sync.error == nil ? "立即同步" : "重试同步") { problem = nil; Task { await sync.run(store) } }
                    .accessibilityIdentifier("sync-now")
            }
            Button(code.isEmpty ? "显示同步码" : "隐藏同步码") {
                guard accounts.access.allowsContent else { return }
                if !code.isEmpty { code = ""; return }
                do { code = try sync.code() } catch { problem = ShelfError.message(error) }
            }
            if !code.isEmpty { Text(code).font(.body.monospaced()).privacySensitive().textSelection(.enabled) }
        } footer: {
            Text("同步码用于解密共享记录，请妥善另存。上次交换时间仅代表本机读写完成。文件传输进度由所选服务决定。")
        }
        let choices = link.replica.pendingChoices(history:link.history && store.options.keepHistory)
        if !sync.pendingReview && !choices.isEmpty {
            Section("可恢复的差异") {
                ForEach(choices) { conflict in
                    VStack(alignment: .leading,spacing: 6) {
                        Text(conflict.title).font(.headline)
                        if let id = conflict.field.listID, let list = store.library.lists.first(where: { $0.id == id }) {
                            Text("书单 · " + list.title).font(.caption).foregroundStyle(.secondary)
                        }
                        if conflict.title != conflict.field.title { Text(conflict.field.title).font(.caption).foregroundStyle(.secondary) }
                        if conflict.versionsDiffer, let kept = conflict.kept.book, let other = conflict.alternative.book {
                            Text("当前 · \(conflict.kept.label) · \(versionLabel(kept))")
                            Text("另一份 · \(conflict.alternative.label) · \(versionLabel(other))")
                            Label("版本不同。选择只影响共享记录，不会更换本机文件。页码仅用于匹配的版本。",
                                  systemImage:"exclamationmark.triangle").font(.footnote)
                        } else {
                            Text("当前 · " + conflict.kept.label)
                            Text("另一份 · " + conflict.alternative.label)
                        }
                        Menu("选择保留的记录") {
                            Button("保留当前") { Task { await sync.run(store,resolution: (conflict.id,false)) } }
                            Button("改用另一份") { Task { await sync.run(store,resolution: (conflict.id,true)) } }
                        }.frame(minHeight: 44)
                    }
                }
            }
        }
    }

    private func versionLabel(_ reference: SyncBook) -> String {
        if let local = store.library.entries[reference.code]?.card, local.pageCount == reference.count,
           reference.media == local.mediaID {
            return "本机版本 · \(reference.count) 页"
        }
        return (reference.title.map { "《\($0)》· " } ?? "") + "\(reference.count) 页"
    }

    @ViewBuilder private var scope: some View {
        Section {
            Text("合并书签、待读、书单、推荐偏好和单书阅读设置。官网收藏由网站管理。阅读记录可单独关闭，隐私模式、无痕和试读不会产生新进度。")
            Text("不传输下载文件、挂载路径、缓存、设备锁与 API Key。本机文件需两端都有且内容一致。")
            if !store.options.keepHistory { Text("本机已暂停保存阅读记录，阅读历史不会参与交换。") }
        } header: { Text("同步范围") } footer: {
            Text("在前台打开书库、修改记录或点「立即同步」时交换数据。断网时可以继续阅读。重新连网后可手动重试。同步和自动备份互相独立。")
        }
    }
}

