import Foundation
import Security
import Observation

struct CredentialVault {
    struct Record: Codable {
        let account: Account
        let secret: Data
    }

    struct Directory: Codable {
        var records: [Record] = []
        var current: Int?

        init() {}
        init(data: Data) throws {
            let decoder = PropertyListDecoder()
            if let list = try? decoder.decode(Self.self, from: data) { self = list }
            else if let old = try? decoder.decode(Record.self, from: data) {
                records = [old]
                current = old.account.id
            } else { throw ShelfError.keychain }
        }

        mutating func select(_ account: Account, key: AccessKey) {
            records.removeAll { $0.account.id == account.id }
            records.insert(Record(account: account, secret: key.data), at: 0)
            current = account.id
        }

        mutating func forget(_ id: Int) {
            records.removeAll { $0.account.id == id }
            if current == id { current = nil }
        }

        func credentials(_ id: Int? = nil) throws -> (Account, AccessKey)? {
            guard let target = id ?? current else { return nil }
            guard let record = records.first(where: { $0.account.id == target }),
                  let text = String(data: record.secret, encoding: .utf8) else { throw ShelfError.keychain }
            return (record.account, try AccessKey(text))
        }
    }

    private let item = SecureItem(service: "api", name: "current")
    func directory() throws -> Directory {
        guard let data = try item.read() else { return Directory() }
        return try Directory(data: data)
    }

    func save(_ account: Account, key: AccessKey) throws {
        var list = try directory()
        list.select(account, key: key)
        try item.write(PropertyListEncoder().encode(list))
    }

    func remove(_ id: Int) throws {
        var list = try directory()
        list.forget(id)
        try item.write(PropertyListEncoder().encode(list))
    }
}

/// An open-file event arriving during a switch belongs to the library
/// selected when the event was received. A cold launch has no owner yet.
struct IncomingBook: Sendable {
    let url: URL
    let owner: Profile?
    func document(for profile: Profile) -> URL? {
        owner == nil || owner == profile ? url : nil
    }
}

@MainActor @Observable
final class Accounts {
    private(set) var store: ShelfStore?
    private(set) var name: String?
    private(set) var savedAccounts = [Account]()

    func reloadAccounts() {
        guard !testing else { return }
        do { savedAccounts = try vault.directory().records.map(\.account) }
        catch { problem = ShelfError.message(error) }
    }

    func switchAccount(_ id: Int) async {
        guard !testing else { return }
        await change(.saved(id))
    }

    func forget(_ id: Int) async {
        guard !switching, !testing else { return }
        if store?.profile == .account(id) { await logout(); return }
        do { try vault.remove(id); reloadAccounts() }
        catch { problem = ShelfError.message(error) }
    }

    private(set) var switching = false
    var problem: String?
    private let vault = CredentialVault()
    private let rate: Throttle
    private let defaults = UserDefaults.standard
    private var preferences: UserDefaults = .standard
    @ObservationIgnored lazy var access = PrivacyAccess(defaults: preferences)
    private let sourceKey = "catalogMode"
    private let testRoot: URL?
    var testing: Bool { testRoot != nil }

    init() {
        #if DEBUG
        if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests") {
            rate = Throttle()
            let suite = "NHShelf-UITests-Settings"
            let isolated = UserDefaults(suiteName: suite) ?? .standard
            preferences = isolated
            let root = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("NHShelf-UITests")
            if ProcessInfo.processInfo.arguments.contains("-ResetTestShelf") {
                try? FileManager.default.removeItem(at: root)
                isolated.removePersistentDomain(forName: suite)
            }
            if ProcessInfo.processInfo.arguments.contains("-TestLocked") {
                isolated.set(true, forKey: "device.lockEnabled")
            }
            Self.coldStart(isolated)
            testRoot = root
            if ProcessInfo.processInfo.arguments.contains("-OpenTestCBZ") {
                do {
                    try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
                    let file = root.appendingPathComponent("海边来信.cbz")
                    try ComicArchive.write(to: file, count: 2) { (try SampleArt.bundled.data($0 + 1), "png") }
                    openDocument(file)
                } catch { problem = ShelfError.message(error) }
            }
            return
        }
        #endif
        testRoot = nil
        Self.coldStart(defaults)
        let timer = "NHshelf.serverUntil"
        rate = Throttle(resumeUntil: UserDefaults.standard.object(forKey: timer) as? Date) { deadline in
            UserDefaults.standard.set(deadline, forKey: timer)
        }
    }

    static func coldStart(_ defaults: UserDefaults) {
        if defaults.bool(forKey: "device.exitPrivate") {
            defaults.set(false, forKey: "device.private")
        }
    }

    func authenticated() async {
        guard access.allowsContent else { return }
        await start()
        guard access.allowsContent else { return }
        if store?.inBackground == true { store?.foreground() }
        await drainDocuments()
        #if os(iOS) && canImport(NHShelfRust)
        if let store, store.profile != .demo, !store.privacyActive {
            store.windows.restore()
            store.windows.schedule(store)
        }
        #endif
        if let store { await store.readingSync.foreground(store) }
    }

    private var pendingDocuments = [IncomingBook]()
    private var opening = false

    func openDocument(_ url: URL) {
        guard url.isFileURL, ["cbz", "zip"].contains(url.pathExtension.lowercased()) else { return }
        pendingDocuments.append(IncomingBook(url: url, owner: store?.profile))
        Task { await authenticated() }
    }

    private func drainDocuments() async {
        guard access.allowsContent, !opening, !switching, let store else { return }
        opening = true
        defer {
            opening = false
            if !pendingDocuments.isEmpty, !switching, self.store !== store { Task { await drainDocuments() } }
        }
        while access.allowsContent, store.active, !switching, !pendingDocuments.isEmpty {
            if store.importing {
                do { try await Task.sleep(for: .milliseconds(100)) } catch { return }
                continue
            }
            let incoming = pendingDocuments.removeFirst()
            guard let url = incoming.document(for: store.profile) else {
                store.hint("书库已切换，请重新打开文件",symbol: "doc")
                continue
            }
            await store.importArchiveCopy(url, open: true)
        }
    }

    func start() async {
        guard access.allowsContent, store == nil else { return }
        #if DEBUG || os(macOS)
        let mode = testing ? "demo" : defaults.string(forKey: sourceKey) ?? "demo"
        if mode == "demo" { await chooseDemo() }
        else { await chooseOnline() }
        #else
        await chooseOnline()
        #endif
    }

    #if DEBUG || os(macOS)
    func chooseDemo() async { await change(.demo) }
    #endif
    func chooseOnline() async { await change(.online) }
    func connect(_ input: String) async { await change(.login(input)) }
    func logout() async { await change(.logout) }

    func prepareRecovery(folder: URL, code: String) async throws -> RecoveryPlan {
        guard let store, !switching, !store.privacyActive, access.allowsContent else { throw ShelfError.unavailable }
        try await store.flush(localOnly: true)
        let plan = try await RecoveryPlan.prepare(folder: folder, code: code, sandbox: testRoot)
        guard self.store === store, !store.privacyActive, access.allowsContent else { throw ShelfError.canceled }
        return plan
    }

    func restore(_ plan: RecoveryPlan, reconnect: Bool) async { await change(.restore(plan, reconnect)) }

    private enum Choice { case demo, online, login(String), logout, saved(Int), restore(RecoveryPlan, Bool) }

    private func change(_ choice: Choice) async {
        guard access.allowsContent, !switching else { return }
        switching = true
        problem = nil
        defer {
            switching = false
            access.switching = false
            if !pendingDocuments.isEmpty { Task { await drainDocuments() } }
        }
        do {
            let credentials: (Account, AccessKey)?
            let profile: Profile
            var restore: RecoveryPlan?
            var reconnect = false
            switch choice {
            case .restore(let plan, let resume):
                guard store?.privacyActive == false, plan.audit.valid else { throw ShelfError.unavailable }
                let backup = plan.package
                if let data = backup.credential {
                    guard !testing, let text = String(data: data, encoding: .utf8) else { throw ShelfError.badBackup }
                    let key = try AccessKey(text)
                    let verified = try await SiteCatalog(key: key, rate: rate).verify()
                    credentials = (verified, key)
                    profile = .account(verified.id)
                } else {
                    credentials = nil
                    #if DEBUG || os(macOS)
                    profile = backup.profile == "demo" ? .demo : .guest
                    #else
                    profile = .guest
                    #endif
                }
                guard backup.profile == profile.key else { throw ShelfError.badBackup }
                restore = plan
                reconnect = resume
            case .demo:
                #if DEBUG || os(macOS)
                credentials = nil
                #if DEBUG
                let fixture = ProcessInfo.processInfo.arguments.contains { ["-TestFavoriteScroll", "-TestProfileAvatar"].contains($0) }
                profile = testing && fixture ? .account(0) : .demo
                #else
                profile = .demo
                #endif
                #else
                throw ShelfError.unavailable
                #endif
            case .online:
                credentials = try vault.directory().credentials()
                profile = credentials.map { .account($0.0.id) } ?? .guest
            case .saved(let id):
                guard let existing = try vault.directory().credentials(id) else { throw ShelfError.keychain }
                credentials = existing
                profile = .account(id)
            case .login(let input):
                let key = try AccessKey(input)
                let verified = try await SiteCatalog(key: key, rate: rate).verify()
                credentials = (verified, key)
                profile = .account(verified.id)
            case .logout:
                credentials = nil
                profile = .guest
            }
            let service: any Catalog
            #if DEBUG || os(macOS)
            if profile == .demo || (testing && profile == .account(0)) {
                var demo = DemoCatalog()
                #if DEBUG
                if testing, ProcessInfo.processInfo.arguments.contains("-TestRequestQueue") {
                    let status = RequestStatus()
                    status.waiting(UUID(), until: .now.addingTimeInterval(180))
                    demo.requestStatus = status
                }
                #endif
                service = demo
            }
            else { service = SiteCatalog(key: credentials?.1, rate: rate) }
            #else
            service = SiteCatalog(key: credentials?.1, rate: rate)
            #endif
            let paths = Paths(profile: profile, sandbox: testRoot)
            var disk = DiskShelf(paths: paths)
            if let store { try await store.flush(localOnly: true) }
            let initial: Library
            if let restore, let old = store {
                guard access.allowsContent, !old.privacyActive,
                      !old.importing, !old.removing, !old.indexing, !old.readingSync.busy, old.inspecting == nil,
                      old.running == nil, old.favoriteTasks.isEmpty, !old.syncing,
                      restore.paths.root == paths.root else { throw ShelfError.unavailable }
                access.switching = true
                old.readingSync.pause()
                old.replacing = true
                if old.profile == profile { await old.disk.backup.suspendWrites() }
                do {
                    initial = try await restore.commit { [vault] in
                        if let (account, key) = credentials { try vault.save(account,key: key) }
                    }
                } catch {
                    old.replacing = false
                    old.persist()
                    throw error
                }
                disk = DiskShelf(paths: paths)
                await disk.useRestoredKey(restore.key,credential: credentials?.1)
            } else if let prior = store, prior.profile == profile {
                initial = prior.persistentSnapshot
            } else {
                initial = try await disk.open(demo: profile == .demo)
            }
            if restore == nil {
                try Task.checkCancellation()
                try await disk.enableBackup(key: credentials?.1)
            }
            if case .login = choice, let (account, key) = credentials { try vault.save(account, key: key) }
            if case .saved = choice, let (account, key) = credentials { try vault.save(account, key: key) }
            if case .logout = choice, case .account(let id) = store?.profile { try vault.remove(id) }
            if let store {
                access.switching = true
                await store.deactivate()
            }
            restore?.package.options.save(preferences)
            let current = store.flatMap { restore == nil && $0.profile == profile ? $0.persistentSnapshot : nil } ?? initial
            let next = ShelfStore(profile: profile, service: service, disk: disk, library: current, defaults: preferences)
            #if DEBUG
            if testing, profile == .account(0) {
                next.library = ProcessInfo.processInfo.arguments.contains("-TestProfileAvatar")
                    ? DemoCatalog.initialLibrary : DemoCatalog.scrollFixture
            }
            if let testRoot, profile == .demo, ProcessInfo.processInfo.arguments.contains("-TestPanels") {
                let file = testRoot.appendingPathComponent("月下读书.cbz")
                try ComicArchive.write(to: file, count: 3) { (try PanelFixture.page($0 - 1), "png") }
                next.library.settings.mode = .single
                next.library.settings.translation = ReaderTranslationOptions(enabled: true, source: .traditional)
                openDocument(file)
            }
            if let testRoot, profile == .demo, ProcessInfo.processInfo.arguments.contains("-MountTestBooks") {
                let folder = testRoot.appendingPathComponent("海风书库")
                let images = folder.appendingPathComponent("第一卷")
                try FileManager.default.createDirectory(at: images, withIntermediateDirectories: true)
                for (i, tile) in [0, 12, 13, 14].enumerated() {
                    try SampleArt.bundled.data(tile).write(to: images.appendingPathComponent("\(i + 1).png"))
                }
                try ComicArchive.write(to: folder.appendingPathComponent("第二卷.cbz"), count: 4) {
                    (try SampleArt.bundled.data($0 + 3), "png")
                }
                let extras = folder.appendingPathComponent("番外篇")
                try FileManager.default.createDirectory(at: extras, withIntermediateDirectories: true)
                try ComicArchive.write(to: extras.appendingPathComponent("海边小记.cbz"), count: 2) {
                    (try SampleArt.bundled.data($0 + 7), "png")
                }
                await next.indexFolder(folder)
                next.showShelf(.device)
                if ProcessInfo.processInfo.arguments.contains("-TestMissingMount"),
                   let mount = next.library.folders.first,
                   let first = next.library.items(.device).first(where: { $0.card.title == "第一卷" })?.card {
                    next.library.record(first,page: 3)
                    next.library[first.id]?.pinnedAt = .now
                    try FileManager.default.moveItem(at: images,to: testRoot.appendingPathComponent("移出书库的第一卷"))
                    await next.indexFolder(replacing: mount)
                    next.select(.discover)
                }
                try await next.flush()
            }
            if let testRoot, profile == .demo, ProcessInfo.processInfo.arguments.contains("-ReturnTestMount") {
                let folder = testRoot.appendingPathComponent("海风书库")
                try FileManager.default.moveItem(at: testRoot.appendingPathComponent("移出书库的第一卷"),
                                                 to: folder.appendingPathComponent("第一卷"))
            }
            #endif
            name = credentials?.0.username
            #if DEBUG
            if testing, profile == .account(0) { name = "演示读者" }
            #endif
            reloadAccounts()
            if !testing { defaults.set(profile == .demo ? "demo" : "online", forKey: sourceKey) }
            access.privacy = next.privateMode
            store = next
            next.readingBlocked = access.locked
            next.inBackground = !access.active
            next.startQueue()
            if restore == nil { next.persist() }
            Task {
                do {
                    if next.active && !next.privacyActive {
                        try await next.books.copyExistingImports(current, permission: next.disk.privacy)
                    }
                    if let restore, next.active {
                        let folder = restore.folder
                        try await next.flush()
                        guard reconnect else { next.hint("已恢复书库", symbol: "checkmark"); return }
                        do {
                            try await disk.selectBackup(folder, shelf: next.library, options: next.options)
                            next.hint("已恢复书库并继续自动备份", symbol: "checkmark")
                        } catch {
                            next.notice = Notice(title: "已恢复书库。自动备份未开启，请重新选择目录。")
                        }
                    }
                } catch { next.report(error) }
            }
        } catch is CancellationError {
        } catch {
            problem = ShelfError.message(error)
        }
    }
}
