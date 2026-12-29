#if os(iOS) && canImport(NHShelfRust)
import SwiftUI

struct WindowsSettings: View {
    @Environment(ShelfStore.self) private var store
    @Environment(Accounts.self) private var accounts
    @Environment(\.scenePhase) private var phase
    let sync: WindowsSync
    @State private var host = ""
    @State private var code = ""
    @State private var remember = false
    @State private var selected: BookID?
    @State private var automatic = false
    @State private var includeShelf = false
    @State private var remove = false

    private func run(_ action: @escaping @MainActor () async throws -> Void) {
        Task {
            guard accounts.access.allowsContent, !store.privacyActive, store.active else { return }
            await sync.perform(action)
        }
    }

    var body: some View {
        Form {
            if let address = sync.address {
                Section {
                    LabeledContent("电脑", value: address)
                    Button("解除配对", role: .destructive) { remove = true }
                }
                if let target = sync.automatic {
                    Section("自动同步中的作品") {
                        Text(target.title)
                        Button("停止自动同步") { run { try sync.stopAutomatic() } }
                    }
                }
                if store.options.keepHistory {
                    Section {
                        Picker("选择阅读记录", selection: $selected) {
                            Text("未选择").tag(nil as BookID?)
                            ForEach(store.library.items(.history).filter { $0.card.id.remote != nil }, id: \.card.id) { entry in
                                Text(entry.card.title).tag(Optional(entry.card.id))
                            }
                        }
                        if let selected, let entry = store.library[selected] {
                            Button("读取电脑进度") { run { try await sync.compare(entry, store: store) } }
                            if let remote = sync.remote, remote.id == selected.remote {
                                Text(remote.title)
                                LabeledContent("站点编号", value: String(remote.id))
                                LabeledContent("本机 / 电脑", value: "\(entry.page) / \(remote.page) · 共 \(remote.pages) 页")
                                Toggle("自动同步这本作品", isOn: $automatic)
                                if automatic { Toggle("同时同步本机收藏和待读", isOn: $includeShelf) }
                                Button("确认同一版本，用电脑进度") {
                                    run { try await sync.synchronize(entry, store: store, upload: false, automatic: automatic, includeShelf: includeShelf) }
                                }.disabled(remote.page == 0)
                                Button("确认同一版本，用本机进度") {
                                    run { try await sync.synchronize(entry, store: store, upload: true, automatic: automatic, includeShelf: includeShelf) }
                                }.disabled(entry.page == 0)
                            }
                        }
                    } footer: {
                        Text("需要支持书架同步的 Windows 版本，双方账号和作品版本须一致。确认同步后自动选项生效，仅限这一本，替换之前的选择。收藏和待读需先对齐，仅同步本地状态，不操作站点。")
                    }
                } else { Text("请先开启阅读记录。") }
            } else {
                Section {
                    TextField("电脑地址，例如 192.168.1.5:8787", text: $host)
                        .keyboardType(.URL).textInputAutocapitalization(.never).autocorrectionDisabled()
                    SecureField("电脑显示的一次性配对码", text: $code)
                    Toggle("请求电脑长期信任", isOn: $remember)
                    Button("配对") {
                        let proof = code
                        code = ""
                        run { try await sync.pair(host, code: proof, remember: remember) }
                    }.disabled(host.isEmpty || code.isEmpty)
                } footer: {
                    Text("请仅在可信局域网使用。电脑通过未加密的 HTTP 提供服务。授权保存在本机钥匙串，可随时解除。")
                }
            }
            if sync.busy { ProgressView() }
            if !sync.message.isEmpty { Text(sync.message) }
        }
        .navigationTitle("Windows 阅读进度").compactTitle()
        .disabled(sync.busy || accounts.switching || store.privacyActive)
        .onAppear { sync.restore() }
        .onChange(of: selected) { _, id in
            automatic = sync.automatic?.id == id?.remote && id != nil
            includeShelf = automatic && sync.automatic?.includeShelf == true
        }
        .onChange(of: phase) { _, value in if value == .background { code = "" } }
        .confirmationDialog("解除与这台电脑的配对？", isPresented: $remove) {
            Button("解除配对", role: .destructive) { run { try await sync.disconnect() } }
        }
    }
}
#endif
