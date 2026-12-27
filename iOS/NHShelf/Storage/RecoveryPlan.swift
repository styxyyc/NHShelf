import Foundation
import Synchronization

/// The files in this plan are local copies. The original provider may
/// revoke access or change its contents while a user reads the preview.
final class RecoveryPlan: Identifiable, Sendable {
    let id = UUID()
    let folder: URL
    let paths: Paths
    let package: PortableShelf
    let key: Data
    let audit: BackupAudit
    let previous: BackupCounts
    let redownload: Int
    let reauthorize: Int
    private let previousLibrary: Library
    private let used = Mutex(false)
    var consumed: Bool { used.withLock { $0 } }
    private let scratch: URL
    private let ready: Paths
    private let restored: Library

    private init(folder: URL, paths: Paths, scratch: URL, ready: Paths, previous: Library, restored: Library,
                 source: (audit: BackupAudit, snapshot: PortableShelf, key: Data), redownload: Int, reauthorize: Int) {
        self.folder = folder
        self.paths = paths
        self.scratch = scratch
        self.ready = ready
        self.previous = BackupCounts(previous)
        self.previousLibrary = previous
        self.restored = restored
        self.package = source.snapshot
        self.audit = source.audit
        self.key = source.key
        self.redownload = redownload
        self.reauthorize = reauthorize
    }

    deinit {
        guard !consumed else { return }
        let scratch = scratch
        Task.detached(priority: .utility) { try? FileManager.default.removeItem(at: scratch) }
    }

    @concurrent static func prepare(folder: URL, code: String, sandbox: URL? = nil,
                                    available: Int64? = nil) async throws -> RecoveryPlan {
        let fm = FileManager.default
        let scratch = fm.temporaryDirectory.appendingPathComponent("NHShelf-restore-" + UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: scratch, withIntermediateDirectories: false)
        var handedOff = false
        defer { if !handedOff { try? fm.removeItem(at: scratch) } }
        let source = try BackupAudit.inspect(folder: folder, code: code, stage: scratch, available: available)
        guard source.audit.valid, let profile = source.snapshot.owner else { throw ShelfError.incompleteBackup }
        let ready = Paths(profile: profile,sandbox: scratch)
        try ready.prepare()
        let staged = LocalBooks(paths: ready)
        var value = source.snapshot.library
        value.transfers = []
        let paths = Paths(profile: profile,sandbox: sandbox)
        let prior = try current(paths)
        var redownload = 0
        var reauthorize = 0
        for item in value.backupImports {
            try Task.checkCancellation()
            let card = item.unedited
            let file = scratch.appendingPathComponent(Paths.copyName(card))
            let copy = try await staged.installArchive(file, card: card)
            if let expected = card.contentKey, expected != copy.card.contentKey { throw ShelfError.corruptArchive }
            let finalCopy = ready.imports.appendingPathComponent(Paths.copyName(card))
            if !fm.fileExists(atPath: finalCopy.path) { try fm.moveItem(at: file, to: finalCopy) }
            let existing = paths.imports.appendingPathComponent(Paths.copyName(card))
            // A hand-edited Files copy isn't ours to silently replace.
            if fm.fileExists(atPath: existing.path) {
                guard try ArchiveDigests.read(existing) == ArchiveDigests.read(finalCopy) else {
                    throw ShelfError.backupConflict
                }
            }
            value[card.id]?.downloaded = true
            value[card.id]?.offline = nil
        }
        for item in value.entries.values where !item.card.id.isImport && item.card.id.folder == nil &&
                                                  (item.downloaded || item.offline != nil) {
            let id = item.card.id
            if let book = try? paths.localBook(id), book.pages.count == item.card.pageCount,
               paths.availablePages(id,total: item.card.pageCount).complete {
                value[id]?.offline = nil
                value[id]?.downloaded = true
            } else {
                value.forgetCopy(id)
                redownload += 1
            }
        }
        // Keep actual local copies even when an older index predates them.
        for entry in prior.entries.values where entry.hasLocalPages {
            let id = entry.card.id
            if value[id] == nil { value[id] = entry }
            else if !id.isImport && value[id]?.card.pageCount == entry.card.pageCount {
                value[id]?.downloaded = entry.downloaded
                value[id]?.offline = entry.offline
            }
        }
        value.folders = value.folders.map { archived in
            var folder = archived
            if let same = prior.folders.first(where: { $0.id == archived.id }),
               (try? FolderAccess.resolve(same)) != nil { folder.bookmark = same.bookmark }
            else { folder.bookmark = Data(); reauthorize += 1 }
            return folder
        }
        for id in value.entries.keys where value.entries[id]?.page ?? 0 > 0 { value.entries[id]?.migrateReading() }
        value.indexVersions()
        try JSONEncoder().encode(value).write(to: ready.snapshot, options: .atomic)
        let keyFile = ready.root.appendingPathComponent("Recovery.key")
        #if os(iOS)
        try source.key.write(to: keyFile, options: [.atomic, .completeFileProtection])
        #else
        try source.key.write(to: keyFile, options: .atomic)
        #endif
        try source.snapshot.seal(using: source.key).write(to: ready.portable,options: .atomic)
        if fm.fileExists(atPath: paths.syncConnection.path) { try Data().write(to: ready.reviewSync,options: .atomic) }
        try Task.checkCancellation()
        handedOff = true
        return RecoveryPlan(folder: folder, paths: paths, scratch: scratch, ready: ready,
                            previous: prior, restored: value, source: source, redownload: redownload, reauthorize: reauthorize)
    }

    private static func current(_ paths: Paths) throws -> Library {
        guard FileManager.default.fileExists(atPath: paths.snapshot.path) else { return Library() }
        return try JSONDecoder().decode(Library.self, from: Data(contentsOf: paths.snapshot))
    }

    /// One commit per confirmed preview. A journal restores all moved
    /// destinations on failure and on first launch after an interruption.
    @concurrent func commit(installIdentity: @escaping @Sendable () throws -> Void = {}) async throws -> Library {
        try Task.checkCancellation()
        // Once replacement starts, staging files may move even if the
        // transaction is rolled back. Never attempt a second swap from them.
        let available = used.withLock { value in
            guard !value else { return false }
            value = true
            return true
        }
        guard available else { throw ShelfError.changedBackup }
        defer { try? FileManager.default.removeItem(at: scratch) }
        try paths.prepare()
        try RecoveryJournal.recover(paths)
        let prior = try Self.current(paths)
        // A queue edit or a changed preference is just as important as a new
        // bookmark. Compare the full decoded state, including optional fields.
        guard previousLibrary == prior else { throw ShelfError.changedBackup }
        var targets: [RecoveryJournal.Item] = [.snapshot, .key, .backup, .connection]
        if FileManager.default.fileExists(atPath: ready.reviewSync.path) { targets.append(.review) }
        for entry in package.library.backupImports {
            guard case .local(let uuid) = entry.card.id else { throw ShelfError.badBackup }
            let name = Paths.copyName(entry.unedited)
            let file = paths.imports.appendingPathComponent(name)
            if !FileManager.default.fileExists(atPath: file.path) { targets.append(.archive(name)) }
            else if try ArchiveDigests.read(file) != ArchiveDigests.read(ready.imports.appendingPathComponent(name)) {
                throw ShelfError.backupConflict
            }
            targets.append(.book(uuid))
        }
        let journal = try RecoveryJournal(paths: paths, targets: targets)
        do {
            try journal.replace(paths: paths, source: ready, installIdentity: installIdentity)
        } catch {
            try RecoveryJournal.recover(paths)
            throw error
        }
        return restored
    }
}

struct RecoveryJournal: Codable, Sendable {
    enum Item: Codable, Sendable {
        case snapshot, key, backup, connection, review, book(UUID), archive(String)
        func file(_ paths: Paths) throws -> URL {
            switch self {
            case .snapshot: return paths.snapshot
            case .review: return paths.reviewSync
            case .key: return paths.root.appendingPathComponent("Recovery.key")
            case .backup: return paths.portable
            case .connection: return paths.root.appendingPathComponent("BackupLocation.plist")
            case .book(let uuid): return paths.book(.local(uuid))
            case .archive(let name):
                guard !name.hasPrefix("."), name.hasSuffix(".cbz"), !name.contains("/"), !name.contains("\\")
                else { throw ShelfError.badBackup }
                return paths.imports.appendingPathComponent(name)
            }
        }
    }

    private let items: [Item]
    private let present: Set<Int>
    static func pending(_ paths: Paths) -> URL { paths.root.appendingPathComponent("Recovery.pending") }
    init(paths: Paths, targets: [Item]) throws {
        items = targets
        let fm = FileManager.default
        present = Set(try targets.indices.filter { fm.fileExists(atPath: try targets[$0].file(paths).path) })
        let root = Self.pending(paths)
        try fm.createDirectory(at: root, withIntermediateDirectories: false)
        try PropertyListEncoder().encode(self).write(to: root.appendingPathComponent("journal.plist"), options: .atomic)
    }

    func replace(paths: Paths, source: Paths, installIdentity: () throws -> Void) throws {
        let root = Self.pending(paths)
        let fm = FileManager.default
        for (n,item) in items.enumerated() {
            try Task.checkCancellation()
            let target = try item.file(paths)
            if present.contains(n) { try fm.moveItem(at: target,to: root.appendingPathComponent(String(n))) }
            if case .connection = item { continue }
            try fm.moveItem(at: item.file(source),to: target)
        }
        try Task.checkCancellation()
        try installIdentity()
        // A single atomic rename makes recovery unambiguous, even if the
        // process is terminated while removing the retired files.
        let retired = paths.staging.appendingPathComponent(UUID().uuidString + ".removing")
        try fm.moveItem(at: root,to: retired)
        try? fm.removeItem(at: retired)
    }

    static func recover(_ paths: Paths) throws {
        let fm = FileManager.default
        let root = pending(paths)
        guard fm.fileExists(atPath: root.path) else { return }
        let index = root.appendingPathComponent("journal.plist")
        guard fm.fileExists(atPath: index.path) else {
            guard try fm.contentsOfDirectory(atPath: root.path).isEmpty else { throw ShelfError.disk }
            try fm.removeItem(at: root)
            return
        }
        let journal = try PropertyListDecoder().decode(Self.self, from: Data(contentsOf: index))
        for (n,item) in journal.items.enumerated().reversed() {
            let target = try item.file(paths)
            let previous = root.appendingPathComponent(String(n))
            let saved = fm.fileExists(atPath: previous.path)
            if saved || !journal.present.contains(n) {
                if fm.fileExists(atPath: target.path) { try fm.removeItem(at: target) }
                if saved { try fm.moveItem(at: previous,to: target) }
            }
        }
        try fm.removeItem(at: root)
    }
}

