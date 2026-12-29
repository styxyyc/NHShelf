#if canImport(NHShelfRust)
import SwiftUI
import UniformTypeIdentifiers

private struct ExchangeDocument: FileDocument {
    static let readableContentTypes = [UTType.data]
    let bytes: Data
    init(_ bytes: Data) { self.bytes = bytes }
    init(configuration: ReadConfiguration) throws {
        guard let bytes = configuration.file.regularFileContents else { throw ShelfError.badBackup }
        self.bytes = bytes
    }
    func fileWrapper(configuration: WriteConfiguration) throws -> FileWrapper {
        FileWrapper(regularFileWithContents: bytes)
    }
}

extension ShelfStore {
    func applyExchange(_ plan: ExchangePlan) async throws {
        guard active, !privacyActive, !readingBlocked, !replacing, !syncing, reader == nil,
              profile.key == plan.profile, library == plan.original,
              try await disk.exchangeBaseline() == plan.prior, active, !privacyActive, library == plan.original else {
            throw ExchangeIssue("书库已变化，请重新预览。")
        }
        try Task.checkCancellation()
        library = plan.library
        do {
            try await flush(localOnly: true)
            try await disk.commitExchange(plan)
        } catch {
            if library == plan.library {
                library = plan.original
                try await flush(localOnly: true)
            }
            throw error
        }
        persist()
    }
}

struct ExchangeSettings: View {
    @Environment(ShelfStore.self) private var store
    @Environment(Accounts.self) private var accounts
    @Environment(\.scenePhase) private var phase
    @State private var code = ""
    @State private var encrypted = true
    @State private var delta = false
    @State private var importing = false
    @State private var exporting = false
    @State private var document: ExchangeDocument?
    @State private var preview: ExchangePlan?
    @State private var output: ExchangePlan?
    @State private var busy = false
    @State private var status = ""
    @State private var issue = ""

    private func run(_ work: @escaping @MainActor () async throws -> Void) {
        guard !busy, store.active, !store.privacyActive else { return }
        busy = true
        issue = ""
        status = ""
        Task {
            defer { busy = false }
            do { try await work() }
            catch is CancellationError {}
            catch let error as CocoaError where error.code == .userCancelled {}
            catch { issue = (error as? ExchangeIssue)?.message ?? ShelfError.message(error) }
        }
    }

    var body: some View {
        Form {
            Section {
                LabeledContent("当前书库", value: store.profile.libraryName)
                SecureField("加密文件恢复码", text: $code)
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
                Button("生成新恢复码") { code = ExchangeFile.newCode() }
                if !code.isEmpty {
                    Button("复制恢复码") {
                        UIPasteboard.general.setItems([["public.utf8-plain-text": code]],
                            options: [.localOnly: true, .expirationDate: Date().addingTimeInterval(120)])
                        status = "已复制，请另行保存。剪贴板将在两分钟后清除。"
                    }
                }
            } footer: { Text("加密导出前请保存恢复码。导入时填写来源设备的恢复码，明文文件无需填写。") }
            Section {
                Toggle("加密导出", isOn: $encrypted)
                Toggle("仅导出上次交换后的变化", isOn: $delta)
                Button("导出公共书架") {
                    run {
                        let (plan, bytes) = try await store.disk.prepareExchange(store.library,
                            code: encrypted ? code : "", delta: delta)
                        guard store.active, !store.privacyActive, accounts.access.allowsContent else { return }
                        output = plan
                        document = ExchangeDocument(bytes)
                        exporting = true
                    }
                }.disabled(encrypted && code.isEmpty)
                Button("选择文件导入") { importing = true }
            } footer: {
                Text("交换站点作品编号、收藏、待读和进度。首次交换或对方未收到上次交换内容时，请导出完整文件。仅合并当前账号已知的作品，不修改站点收藏。明文文件请妥善保管。")
            }
            if busy { ProgressView("正在处理…") }
            if !issue.isEmpty { Text(issue).foregroundStyle(.red) }
            if !status.isEmpty { Text(status) }
        }
        .navigationTitle("公共书架交换").compactTitle()
        .disabled(busy || accounts.switching || store.privacyActive)
        .interactiveDismissDisabled(busy)
        .fileImporter(isPresented: $importing, allowedContentTypes: [.data]) { result in
            run {
                let url = try result.get()
                let plan = try await store.disk.prepareExchange(store.library, input: url, code: code).0
                guard store.active, !store.privacyActive, accounts.access.allowsContent else { return }
                preview = plan
            }
        }
        .fileExporter(isPresented: $exporting, document: document,
                      contentType: encrypted ? (UTType(filenameExtension: "nhbackup") ?? .data) : .json,
                      defaultFilename: encrypted ? "NHShelf.nhbackup" : "NHShelf.json") { result in
            guard let plan = output else { return }
            output = nil
            document = nil
            run {
                _ = try result.get()
                try await store.disk.commitExchange(plan)
                status = plan.summary
            }
        }
        .alert("确认合并公共书架？", isPresented: Binding(get: { preview != nil },
            set: { if !$0 { preview = nil } }), presenting: preview) { plan in
            Button("取消", role: .cancel) {}
            Button("合并") {
                run {
                    guard accounts.access.allowsContent else { return }
                    try await store.applyExchange(plan)
                    status = "已合并到本机\n" + plan.summary
                }
            }
        } message: { plan in Text("版本 1 · \(plan.profile)\n\(plan.summary)") }
        .onChange(of: phase) { _, value in if value == .background { code = "" } }
        .onDisappear { code = "" }
    }
}
#endif
