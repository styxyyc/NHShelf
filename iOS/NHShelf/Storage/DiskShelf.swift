import Foundation
import CryptoKit

struct Paths: Sendable {
    let root: URL
    let cache: URL
    let localComics: URL
    let documents: URL
    let profile: Profile
    var imports: URL { documents.appendingPathComponent("导入作品", isDirectory: true) }
    var portable: URL { documents.appendingPathComponent("用户数据.nhbackup") }

    static func copyName(_ card: Card) -> String {
        let name = String(card.title.unicodeScalars.prefix(40)).components(separatedBy:
            CharacterSet(charactersIn: "/:\\").union(.controlCharacters)).joined(separator: "-")
        return "【\(name)】\(card.id.key).cbz"
    }
    let samples: SampleArt

    init(profile: Profile, sandbox: URL? = nil, samples: SampleArt = .bundled) {
        let fm = FileManager.default
        let documents = sandbox?.appendingPathComponent("Documents") ?? fm.urls(for: .documentDirectory, in: .userDomainMask)[0]
        self.profile = profile
        self.documents = documents.appendingPathComponent(profile.key, isDirectory: true)
        localComics = documents.appendingPathComponent("漫画", isDirectory: true)
        let data = sandbox?.appendingPathComponent("Data") ?? fm.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        let cache = sandbox?.appendingPathComponent("Cache") ?? fm.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        root = data.appendingPathComponent("NHShelf/\(profile.key)", isDirectory: true)
        self.cache = cache.appendingPathComponent("NHShelf/\(profile.key)", isDirectory: true)
        self.samples = samples
    }

    var snapshot: URL { root.appendingPathComponent("Library.json") }
    var books: URL { root.appendingPathComponent("Books", isDirectory: true) }
    var staging: URL { root.appendingPathComponent("Staging", isDirectory: true) }
    var exports: URL { cache.appendingPathComponent("Exports", isDirectory: true) }
    var images: URL { cache.appendingPathComponent("Images", isDirectory: true) }
    var lists: URL { cache.appendingPathComponent("Lists", isDirectory: true) }
    func book(_ id: BookID) -> URL { books.appendingPathComponent(id.key, isDirectory: true) }
    func page(_ id: BookID, _ number: Int) -> URL { book(id).appendingPathComponent("\(number).page") }
    func removalReceipt(_ id: BookID) -> URL { staging.appendingPathComponent(id.key + ".removed") }
    func partial(_ id: BookID) -> URL { staging.appendingPathComponent("\(id.key).part") }

    func prepare() throws {
        for folder in [root, books, staging, cache, lists, images, exports, localComics, documents, imports] {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        }
        #if os(iOS)
        var temp = staging
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try temp.setResourceValues(values)
        #endif
    }

    func clearPartial(_ id: BookID) {
        let file = partial(id)
        try? FileManager.default.removeItem(at: file)
        try? FileManager.default.removeItem(at: file.appendingPathExtension("validator"))
    }

    func localBook(_ id: BookID) throws -> Book {
        let data = try Data(contentsOf: book(id).appendingPathComponent("Book.json"))
        let value = try JSONDecoder().decode(Book.self, from: data).checked(for: id)
        guard value.pages.allSatisfy({ $0.image == .stored(id, $0.number) }) else { throw ShelfError.invalidBook }
        return value
    }
}

struct StorageUsage: Equatable, Sendable {
    let cache: Int64
    let localBooks: Int64
}

extension Paths {
    // Only count the app's own files. Don't resolve security bookmarks, walk
    // mounted folders or hold up the actor that saves reading position.
    @concurrent func storageUsage() async throws -> StorageUsage {
        func bytes(_ folder: URL) throws -> Int64 {
            let keys: Set<URLResourceKey> = [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey]
            guard let contents = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: Array(keys),
                                                               options: [.skipsHiddenFiles]) else { return 0 }
            var total: Int64 = 0
            for case let file as URL in contents {
                try Task.checkCancellation()
                guard let values = try? file.resourceValues(forKeys: keys),
                      values.isSymbolicLink != true, values.isRegularFile == true else { continue }
                total += Int64(values.fileSize ?? 0)
            }
            return total
        }
        return try StorageUsage(cache: bytes(images) + bytes(lists) + bytes(exports), localBooks: bytes(books))
    }
}

actor DiskShelf {
    nonisolated let privacy: CachePrivacy
    private(set) var backupIssue: String?
    nonisolated let paths: Paths
    private var saved = 0
    private var interruptedRemovals = Set<BookID>()
    private var recoveryKey: Data?
    private var archiveDigests = ArchiveDigests()
    private func portable(_ shelf: Library, options: AppOptions) throws -> PortableShelf {
        var copy = shelf
        // Folder grants are device-bound. A restore reuses local grants by
        // stable id and asks for authorization for all other mounts.
        copy.folders = shelf.folders.map { var folder = $0; folder.bookmark = Data(); return folder }
        return PortableShelf(profile: paths.profile.key, library: copy, options: options, credential: credential,
                             inventory: try archiveDigests.inventory(shelf, at: paths.imports))
    }
    private var credential: Data?

    nonisolated let backup: FolderBackup
    init(paths: Paths) {
        self.paths = paths
        let privacy = CachePrivacy()
        self.privacy = privacy
        self.backup = FolderBackup(paths: paths, privacy: privacy)
    }

    func open(demo: Bool) async throws -> Library {
        try paths.prepare()
        let fm = FileManager.default
        if fm.fileExists(atPath: RecoveryJournal.pending(paths).path) {
            try RecoveryJournal.recover(paths)
            recoveryKey = nil
            await backup.reloadAfterRecovery()
        }
        var shelf: Library
        if fm.fileExists(atPath: paths.snapshot.path) {
            let data = try Data(contentsOf: paths.snapshot)
            guard let decoded = try? JSONDecoder().decode(Library.self, from: data),
                  decoded.version == 1 else { throw ShelfError.damagedLibrary }
            shelf = decoded
        } else {
        #if DEBUG || os(macOS)
            shelf = demo ? DemoCatalog.initialLibrary : Library()
        #else
            shelf = Library()
        #endif
        }
        // Recover committed books if the app was terminated after an atomic
        // directory rename but before the shelf snapshot reached disk.
        let folders = try fm.contentsOfDirectory(at: paths.books, includingPropertiesForKeys: nil)
        let installed = Set(folders.map(\.lastPathComponent))
        for entry in shelf.entries.values where (entry.downloaded || entry.offline != nil) && !installed.contains(entry.card.id.key) {
            if entry.card.id.isImport, fm.fileExists(atPath: paths.removalReceipt(entry.card.id).path) {
                interruptedRemovals.insert(entry.card.id)
                shelf.forgetCopy(entry.card.id)
            } else if entry.card.id.isImport {
                // Missing private files are not a request to forget this work.
                // Its public CBZ may still be available for an explicit repair.
                shelf[entry.card.id]?.downloaded = false
                shelf[entry.card.id]?.offline = OfflineCoverage(total: entry.card.pageCount,saved: [])
            } else { shelf.forgetCopy(entry.card.id) }
        }
        for folder in folders {
            let key = folder.lastPathComponent
            guard let values = try? folder.resourceValues(forKeys: [.isDirectoryKey,.isSymbolicLinkKey]),
                  values.isDirectory == true, values.isSymbolicLink != true else { continue }
            // An interrupted range has a source manifest even before Book.json
            // is committed. Never infer a full download from a directory alone.
            let complete = folder.appendingPathComponent("Book.json")
            if let entry = shelf.entries[key], entry.downloaded && entry.card.pageCount > 0,
               fm.fileExists(atPath: complete.path) {
                let available = paths.availablePages(entry.card.id,total: entry.card.pageCount)
                if !available.complete {
                    shelf.entries[key]?.downloaded = false
                    shelf.entries[key]?.offline = available
                }
                continue
            }
            let manifest = fm.fileExists(atPath: complete.path) ? complete : folder.appendingPathComponent("Source.json")
            guard let data = try? Data(contentsOf: manifest),
                  let book = try? JSONDecoder().decode(Book.self, from: data),
                  book.id.key == key, (try? book.checked(for: book.id)) != nil else {
                if shelf.entries[key]?.downloaded == true {
                    shelf.entries[key]?.downloaded = false
                    let total = shelf.entries[key]?.card.pageCount ?? 1
                    shelf.entries[key]?.offline = OfflineCoverage(total: total,saved: [])
                }
                continue
            }
            var coverage = paths.availablePages(book.id, total: book.pages.count)
            let existing = shelf[book.id]
            if let known = existing?.offline, !known.complete, fm.fileExists(atPath: complete.path) {
                // A checksum failure can still be a perfectly decodable file.
                // Preserve the diagnosis until a successful explicit repair.
                coverage = OfflineCoverage(total: coverage.total,saved: coverage.saved.intersection(known.saved))
            }
            let full = coverage.complete && fm.fileExists(atPath: complete.path)
            if existing == nil && coverage.saved.isEmpty { continue }
            shelf.update(book.card) { item in
                if existing == nil || existing?.offline != nil && full {
                    item.card = item.fileLabels?.applying(to: book.card) ?? book.card
                }
                item.downloaded = full
                item.offline = full ? nil : coverage
            }
        }
        for folder in try fm.contentsOfDirectory(at: paths.staging, includingPropertiesForKeys: nil) {
            if ["unpacking", "removing"].contains(folder.pathExtension) { try? fm.removeItem(at: folder) }
            if folder.pathExtension == "removed" {
                let key = folder.deletingPathExtension().lastPathComponent
                if key.hasPrefix("local-"), let uuid = UUID(uuidString: String(key.dropFirst(6))),
                   !interruptedRemovals.contains(.local(uuid)) { try? fm.removeItem(at: folder) }
            }
        }
        for key in Array(shelf.entries.keys) where shelf.entries[key]?.page ?? 0 > 0 {
            shelf.entries[key]?.migrateReading()
        }
        let loadedEntries = shelf.entries
        shelf.transfers.removeAll { transfer in
            loadedEntries[transfer.id.key]?.downloaded == true
        }
        for index in shelf.transfers.indices where shelf.transfers[index].state == .active {
            shelf.transfers[index].state = .paused
        }
        shelf.indexVersions()
        return shelf
    }

    /// Preserve the newest snapshot even if Swift tasks reach this actor out of order.
    func save(_ shelf: Library, revision: Int, options: AppOptions = AppOptions(),
              publish: Bool = true, strictBackup: Bool = true) async throws {
        guard revision > saved else { return }
        let data = try JSONEncoder().encode(shelf)
        try data.write(to: paths.snapshot, options: .atomic)
        saved = revision
        for id in interruptedRemovals where shelf[id] == nil {
            try? FileManager.default.removeItem(at: paths.removalReceipt(id))
            interruptedRemovals.remove(id)
        }
        guard publish, let ticket = privacy.ticket, let recoveryKey else { return }
        do {
            let backup = try portable(shelf, options: options)
            let encrypted = try backup.seal(using: recoveryKey)
            try Task.checkCancellation()
            guard privacy.permits(ticket) else { throw CancellationError() }
            try FileManager.default.createDirectory(at: paths.documents, withIntermediateDirectories: true)
            try encrypted.write(to: paths.portable, options: .atomic)
            backupIssue = nil
            await self.backup.schedule(key: recoveryKey, encrypted: encrypted, shelf: shelf, ticket: ticket)
        } catch is CancellationError {
            if strictBackup { throw CancellationError() }
        } catch {
            // The local snapshot is already durable. A moved or unavailable
            // Files copy must not prevent reading, signing out or switching.
            backupIssue = ShelfError.message(error)
            if strictBackup { throw error }
        }
    }

    private func cacheURL(_ feed: Feed) -> URL? {
        switch feed {
        case .latest: paths.lists.appendingPathComponent("latest.json")
        case .popular: paths.lists.appendingPathComponent("popular.json")
        case .chart(let chart, nil): paths.lists.appendingPathComponent("ranking-\(chart.rawValue).json")
        default: nil
        }
    }

    func cached(_ feed: Feed) -> ShelfPage? {
        guard let url = cacheURL(feed) else { return nil }
        if feed.chart != nil {
            guard let date = try? url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate,
                  Calendar.current.isDateInToday(date) else { return nil }
        }
        guard let bytes = try? Data(contentsOf: url), bytes.count <= Limits.apiBytes else { return nil }
        return try? JSONDecoder().decode(ShelfPage.self, from: bytes)
    }

    func cache(_ page: ShelfPage, for feed: Feed, permission: Int?) {
        guard privacy.permits(permission), let url = cacheURL(feed),
              let data = try? JSONEncoder().encode(page), privacy.permits(permission) else { return }
        try? data.write(to: url, options: .atomic)
    }

    func clearLists() throws {
        let fm = FileManager.default
        if fm.fileExists(atPath: paths.lists.path) { try fm.removeItem(at: paths.lists) }
        try fm.createDirectory(at: paths.lists, withIntermediateDirectories: true)
    }
}


/// A separate, authenticated snapshot for Files. The raw recovery key stays
/// in private Application Support, never alongside the portable copy.
struct PortableShelf: Codable, Sendable {
    let profile: String
    var library: Library
    let options: AppOptions
    let credential: Data?
    var inventory: BackupInventory? = nil

    func seal(using key: Data) throws -> Data {
        guard key.count == 32, let bytes = try AES.GCM.seal(JSONEncoder().encode(self),
            using: SymmetricKey(data: key)).combined else { throw ShelfError.disk }
        return bytes
    }

    @concurrent static func load(folder: URL, code: String) async throws -> Self {
        try await unlocked(folder: folder, code: code).0
    }

    @concurrent static func unlocked(folder: URL, code: String) async throws -> (Self, Data) {
        return try FolderAccess.scoped(folder) { root, archive in
            guard !archive else { throw ShelfError.folderAccess }
            let file = try FolderAccess.child(["用户数据.nhbackup"], of: root)
            return try FolderAccess.coordinated(file) { url in
                let attrs = try url.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
                guard attrs.isRegularFile == true, (attrs.fileSize ?? 0) <= 128 * 1024 * 1024 else { throw ShelfError.oversized }
                let bytes = try Data(contentsOf: url)
                return try BackupEnvelope.unlock(bytes, code: code)
            }
        }
    }
}

extension DiskShelf {
    func selectBackup(_ url: URL, shelf: Library, options: AppOptions) async throws {
        guard let recoveryKey, let ticket = privacy.ticket else { throw ShelfError.disk }
        let data = try portable(shelf,options: options).seal(using: recoveryKey)
        try await backup.connect(url, key: recoveryKey, encrypted: data, shelf: shelf, ticket: ticket)
    }

    func enableBackup(key: AccessKey?, restored: Data? = nil) throws {
        let file = paths.root.appendingPathComponent("Recovery.key")
        let fm = FileManager.default
        let data: Data
        if let restored {
            guard restored.count == 32 else { throw ShelfError.badBackup }
            data = restored
            #if os(iOS)
            try data.write(to: file, options: [.atomic, .completeFileProtection])
            #else
            try data.write(to: file, options: .atomic)
            #endif
        } else if fm.fileExists(atPath: file.path) {
            data = try Data(contentsOf: file)
            guard data.count == 32 else { throw ShelfError.disk }
        } else {
            // A folder copied back before first launch may contain the only
            // surviving snapshot. Preserve it before starting a new key.
            if fm.fileExists(atPath: paths.portable.path) {
                let previous = paths.documents.appendingPathComponent("重装前-" + UUID().uuidString + ".nhbackup")
                try fm.copyItem(at: paths.portable, to: previous)
            }
            data = SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }
            #if os(iOS)
            try data.write(to: file, options: [.withoutOverwriting, .completeFileProtection])
            #else
            try data.write(to: file, options: .withoutOverwriting)
            #endif
        }
        recoveryKey = data
        credential = key?.data
    }

    func useRestoredKey(_ data: Data, credential: AccessKey?) {
        recoveryKey = data
        self.credential = credential?.data
    }

    func verifyCurrentBackup() async throws -> BackupAudit {
        guard privacy.ticket != nil else { throw ShelfError.unavailable }
        let result = try await BackupAudit.verify(folder: paths.documents, code: recoveryCode())
        guard result.profile == paths.profile.key else { throw ShelfError.badBackup }
        return result
    }

    func recoveryCode() throws -> String {
        guard let recoveryKey else { throw ShelfError.disk }
        return recoveryKey.base64EncodedString()
    }
}

extension LocalBooks {
    func copyExistingImports(_ shelf: Library, permission: CachePrivacy? = nil) throws {
        let ticket = permission?.ticket
        if permission != nil && ticket == nil { throw CancellationError() }
        for entry in shelf.entries.values where entry.downloaded && entry.card.id.isImport {
            try Task.checkCancellation()
            let id = entry.card.id
            if FileManager.default.fileExists(atPath: paths.imports.appendingPathComponent(Paths.copyName(entry.unedited)).path) { continue }
            guard permission?.permits(ticket) != false else { throw CancellationError() }
            try Self.makeCopy(paths.localBook(id), from: paths.book(id), paths: paths, permission: permission, ticket: ticket)
        }
    }

    func restoreImports(_ backup: PortableShelf, from folder: URL) throws -> Library {
        guard backup.profile == paths.profile.key else { throw ShelfError.badBackup }
        var shelf = backup.library
        // Never resume old network jobs or assume an external grant survived.
        shelf.transfers = []
        try FolderAccess.scoped(folder) { root, _ in
            for entry in backup.library.entries.values where entry.downloaded {
                let id = entry.card.id
                guard id.isImport else {
                    if (try? paths.localBook(id)) == nil { shelf.forgetCopy(id) }
                    continue
                }
                if (try? paths.localBook(id)) != nil { continue }
                let file = try FolderAccess.child(["导入作品", Paths.copyName(entry.unedited)], of: root)
                try FolderAccess.coordinated(file) { url in
                    try FolderAccess.checkArchiveCopy(url)
                    _ = try installArchive(url, card: entry.unedited)
                }
            }
        }
        return shelf
    }
}

extension DiskShelf {
    private func tagURL(_ group: TagGroup, page: Int) -> URL {
        paths.lists.appendingPathComponent("tags-\(group.rawValue)-\(page).json")
    }

    func cacheTags(_ content: TagPage, group: TagGroup, page: Int, permission: Int?) {
        guard privacy.permits(permission), (1...8).contains(page), content.result.count <= 1000,
              let data = try? JSONEncoder().encode(content), data.count <= 512 * 1024,
              privacy.permits(permission) else { return }
        try? data.write(to: tagURL(group, page: page), options: .atomic)
    }

    func cachedTags(_ group: TagGroup, page: Int) -> TagPage? {
        let url = tagURL(group, page: page)
        guard (1...8).contains(page),
              let props = try? url.resourceValues(forKeys: [.contentModificationDateKey,.fileSizeKey]),
              let date = props.contentModificationDate, Date().timeIntervalSince(date) < 7 * 86400,
              let size = props.fileSize, size <= 512 * 1024, let data = try? Data(contentsOf: url),
              let value = try? JSONDecoder().decode(TagPage.self, from: data),
              (0...100_000).contains(value.numPages), value.result.count <= 1000,
              value.result.allSatisfy({ $0.id > 0 && !$0.name.isEmpty }) else { return nil }
        return value
    }
}
