import SwiftUI
import UniformTypeIdentifiers

private struct BackupTotals: View {
    let counts: BackupCounts
    var body: some View {
        LabeledContent("作品与收藏", value: "\(counts.works) 本 · 收藏 \(counts.favorites) 本")
        LabeledContent("书签与导入", value: "\(counts.marks) 个 · 导入 \(counts.imports) 份")
        if counts.unfinished > 0 {
            LabeledContent("未完成的下载", value: "\(counts.unfinished) 项").foregroundStyle(.secondary)
        }
    }
}

struct BackupSheet: View {
    @Environment(Accounts.self) private var accounts
    @Environment(ShelfStore.self) private var store
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var code = ""
    @State private var input = ""
    @State private var picking = false
    @State private var issue: String?
    @State private var saving = false
    @State private var backupIssue: String?
    @State private var destination: BackupLocation?
    @State private var stop = false
    @State private var operation = Operation.select
    @State private var audit: BackupAudit?
    @State private var plan: RecoveryPlan?
    @State private var localPreview = false
    @State private var verifiedLocal = false
    @State private var action: Task<Void,Never>?
    private enum Operation { case select, verify, restore }

    private func perform(_ work: @escaping @MainActor () async throws -> Void) {
        guard !saving, !store.privacyActive else { return }
        saving = true
        issue = nil
        audit = nil
        verifiedLocal = false
        code = ""
        accounts.problem = nil
        action = Task {
            defer { saving = false }
            do { try await work() }
            catch is CancellationError {}
            catch ShelfError.cloudOnly { issue = "云端文件待核验。请在「文件」中下载后重试。" }
            catch { issue = ShelfError.message(error) }
        }
    }

    private func update(_ url: URL? = nil, reveal: Bool = false) {
        perform {
            try await store.books.copyExistingImports(store.persistentSnapshot,permission: store.disk.privacy)
            try Task.checkCancellation()
            guard !store.privacyActive, accounts.access.allowsContent else { throw CancellationError() }
            try await store.flush(strictBackup: true)
            backupIssue = await store.disk.backupIssue
            if let url { try await store.disk.selectBackup(url,shelf: store.persistentSnapshot, options: store.options) }
            else { await store.disk.backup.flush() }
            destination = await store.disk.backup.location
            if reveal && accounts.access.allowsContent { code = try await store.disk.recoveryCode() }
        }
    }

    private func pick(_ purpose: Operation) {
        operation = purpose
        picking = true
    }

    private func picked(_ result: Result<URL, Error>) {
        do {
            let url = try result.get()
            if operation == .select { update(url); return }
            let secret = input
            input = ""
            let purpose = operation
            perform {
                if purpose == .verify {
                    audit = try await BackupAudit.verify(folder: url, code: secret)
                } else {
                    localPreview = false
                    plan = try await accounts.prepareRecovery(folder: url, code: secret)
                }
            }
        } catch let error as CocoaError where error.code == .userCancelled {}
        catch { issue = ShelfError.message(error) }
    }

    var body: some View {
        NavigationStack {
            Form {
                if store.privacyActive {
                    ContentUnavailableView("隐私模式已暂停备份",systemImage: "eye.slash",
                        description: Text("退出后可以验证和恢复。已有备份会保留。"))
                } else {
                    status
                    external
                    local
                    restoreSection
                    #if canImport(NHShelfRust)
                    if store.profile != .demo {
                        Section { NavigationLink("公共书架交换") { ExchangeSettings() } }
                    }
                    #endif
                }
            }
            .disabled(saving || accounts.switching)
            .navigationTitle("备份与恢复").compactTitle()
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("完成") { dismiss() }.disabled(accounts.switching || saving)
                }
                if saving {
                    ToolbarItem(placement: .cancellationAction) { Button("取消") { action?.cancel() } }
                }
            }
            .task {
                while !Task.isCancelled {
                    let current = await store.disk.backup.location
                    if destination?.lastSuccess != current?.lastSuccess { audit = nil }
                    destination = current
                    backupIssue = await store.disk.backupIssue
                    do { try await Task.sleep(for: .seconds(2)) } catch { return }
                }
            }
            .confirmationDialog("停止自动备份并保留已有文件？", isPresented: $stop) {
                Button("停止自动备份", role: .destructive) {
                    perform { try await store.disk.backup.stop(); destination = nil }
                }
            }
            .fileImporter(isPresented: $picking, allowedContentTypes: [.folder], onCompletion: picked)
            .sheet(item: $plan) { recovery in RecoveryPreview(plan: recovery, local: localPreview) }
        }
        .interactiveDismissDisabled(accounts.switching || saving)
        .onChange(of: phase) { _, value in
            if value != .active { code = "" }
            if value == .background { input = "" }
        }
        .onDisappear { action?.cancel(); input = ""; code = "" }
    }

    @ViewBuilder private var status: some View {
        if saving { ProgressView("正在处理…") }
        if let message = issue ?? accounts.problem { Text(message).foregroundStyle(.red) }
        if let result = audit {
            Section {
                if result.valid {
                    Label("校验通过",systemImage: "checkmark.circle").foregroundStyle(.green)
                        .accessibilityIdentifier("backup-verified")
                    if verifiedLocal {
                        Button("预览本机恢复范围") {
                            perform {
                                localPreview = true
                                let value = try await store.disk.recoveryCode()
                                plan = try await accounts.prepareRecovery(folder: store.disk.paths.documents, code: value)
                            }
                        }.accessibilityIdentifier("backup-preview-local")
                    }
                } else {
                    Label(result.pending > 0 ? "仍有文件待核验" : "校验未通过",systemImage: "exclamationmark.triangle")
                        .foregroundStyle(.orange)
                    Text("缺件 \(result.missing) · 损坏 \(result.damaged) · 待核验 \(result.pending)")
                }
                if let date = result.date { LabeledContent("备份时间", value: date.formatted(date: .abbreviated,time: .standard)) }
                BackupTotals(counts: result.summary)
                Text("已校验 \(result.verifiedImports) / \(result.summary.imports) 个导入文件")
                if result.legacy { Text("旧包没有文件摘要，已核对可读取的压缩包、页数与图片。").foregroundStyle(.secondary) }
            } header: { Text("本次验证 · " + result.libraryName) }
        }
    }

    @ViewBuilder private var external: some View {
        Section {
            if let destination {
                LabeledContent("文件夹", value: destination.name)
                if let time = destination.lastSuccess {
                    LabeledContent("上次成功", value: time.formatted(date: .abbreviated, time: .standard))
                }
                if let counts = destination.counts { BackupTotals(counts: counts) }
                if let error = destination.error { Text(error).foregroundStyle(.red) }
                if !destination.automaticUnlock { Text("未能保存自动解锁记录，请另存恢复码。").foregroundStyle(.orange) }
                Button("立即备份") { update() }
                Button("验证自动备份") {
                    perform {
                        var stale = false
                        let folder = try URL(resolvingBookmarkData: destination.bookmark, options: [.withoutUI],
                                             relativeTo: nil, bookmarkDataIsStale: &stale)
                        let recovery = try await store.disk.recoveryCode()
                        let checked = try await BackupAudit.verify(folder: folder,code: recovery)
                        guard checked.profile == store.profile.key else { throw ShelfError.backupConflict }
                        audit = checked
                    }
                }
                Button("停止自动备份", role: .destructive) { stop = true }
            }
            Button(destination == nil ? "选择自动备份文件夹" : "更换备份文件夹") { pick(.select) }
                .accessibilityIdentifier("choose-auto-backup")
        } header: { Text("自动备份 · " + store.profile.libraryName) } footer: {
            Text("每个书库需指定一个独立的外部文件夹。变更后自动写入，停止或更换目录会保留原文件。")
        }
    }

    @ViewBuilder private var local: some View {
        Section {
            BackupTotals(counts: BackupCounts(store.library))
            if let backupIssue {
                Label("上次更新未完成。\(backupIssue) 请检查「文件」中的导入作品，再更新备份。",systemImage: "exclamationmark.triangle")
                    .foregroundStyle(.orange)
            }
            Button("验证本机备份") { perform { audit = try await store.disk.verifyCurrentBackup(); verifiedLocal = true } }
                .accessibilityIdentifier("backup-verify-local")
            Button("更新备份并显示恢复码") { update(reveal: true) }
            if !code.isEmpty {
                Text(code).font(.body.monospaced()).textSelection(.enabled).privacySensitive()
            }
        } header: { Text("当前书库") } footer: {
            Text("记录、设置与已登录账号的 API Key 一起加密。导入 CBZ 可单独打开，文件名与图片不加密。请把恢复码另存至密码管理器，持有码和备份即可读取加密内容。")
        }
    }

    @ViewBuilder private var restoreSection: some View {
        Section {
            SecureField("恢复码（无法自动解锁时填写）", text: $input).normalTextEntry()
            Button("验证备份") { pick(.verify) }.accessibilityIdentifier("backup-verify")
            Button("选择文件夹恢复") { pick(.restore) }.accessibilityIdentifier("backup-restore")
        } header: { Text("其他备份") } footer: {
            Text("选择含「用户数据.nhbackup」和「导入作品」的目录。验证只读取文件，恢复会先在隔离区检查并显示预览，确认后才替换。")
        }
    }
}

private struct RecoveryPreview: View {
    @Environment(Accounts.self) private var accounts
    @Environment(\.dismiss) private var dismiss
    let plan: RecoveryPlan
    let local: Bool
    @State private var reconnect = false
    @State private var confirm = false
    var body: some View {
        NavigationStack {
            Form {
                Section {
                    LabeledContent("所属书库",value: plan.audit.libraryName)
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel("所属书库")
                        .accessibilityValue(plan.audit.libraryName)
                        .accessibilityIdentifier("restore-owner")
                    if let date = plan.audit.date { LabeledContent("备份时间", value: date.formatted()) }
                    BackupTotals(counts: plan.audit.summary)
                    LabeledContent("需重新下载", value: "\(plan.redownload) 本")
                    LabeledContent("挂载待授权", value: "\(plan.reauthorize) 个")
                } header: { Label("隔离校验通过",systemImage: "checkmark.circle") }
                Section {
                    BackupTotals(counts: plan.previous)
                    Text("将替换该书库的进度、书签、收藏记录、书单、关注、版本关联和偏好。已有本机副本保留，旧下载任务不会自动重启。")
                        .accessibilityIdentifier("restore-affected-records")
                    if plan.paths.profile.signedIn { Text("确认后先联网核对所属账号。") }
                    if !local { Toggle("继续在此文件夹自动备份", isOn: $reconnect) }
                    if accounts.switching { ProgressView() }
                    if let issue = accounts.problem {
                        Text(issue).foregroundStyle(.red)
                        if plan.consumed { Text("请关闭本页，重新预览备份后再试。") }
                    }
                } header: { Text("将被替换的本机记录") } footer: {
                    Text("恢复不修改网站收藏。原自动备份将暂停，同步需重新核对差异。")
                }
            }
            .disabled(accounts.switching)
            .navigationTitle("恢复预览").compactTitle()
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("取消") { dismiss() }.disabled(accounts.switching)
                        .accessibilityIdentifier("restore-dismiss")
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("恢复",role: .destructive) { confirm = true }
                        .disabled(accounts.switching || plan.consumed)
                        .accessibilityIdentifier("confirm-restore")
                        .confirmationDialog("确认替换\(plan.audit.libraryName)的记录和设置？",isPresented: $confirm,
                                            titleVisibility: .visible) {
                            Button("确认替换",role: .destructive) { Task { await accounts.restore(plan,reconnect: reconnect) } }
                            Button("取消",role: .cancel) {}
                        } message: {
                            Text("当前 \(plan.previous.works) 本作品的记录会被替换。保留本机文件，需重下 \(plan.redownload) 本，重新授权 \(plan.reauthorize) 个挂载。")
                        }
                }
            }
        }
        .presentationSizing(.page)
        .interactiveDismissDisabled(accounts.switching)
    }
}

