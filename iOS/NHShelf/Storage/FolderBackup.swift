import Foundation
import CryptoKit
import Security

/// Separate services keep account credentials and backup unlock keys independent.
struct SecureItem: Sendable {
    let service: String
    let name: String

    private var query: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: (Bundle.main.bundleIdentifier ?? "NHShelf") + "." + service,
         kSecAttrAccount as String: name]
    }

    func read() throws -> Data? {
        var request = query
        request[kSecReturnData as String] = true
        request[kSecMatchLimit as String] = kSecMatchLimitOne
        var value: CFTypeRef?
        let status = SecItemCopyMatching(request as CFDictionary, &value)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = value as? Data else { throw ShelfError.keychain }
        return data
    }

    func removeWindowsPeer() throws {
        guard service == "windows-progress" else { throw ShelfError.keychain }
        let status = SecItemDelete(query as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw ShelfError.keychain }
    }

    func removeSyncSecret() throws {
        guard service == "reading-sync", UUID(uuidString: name) != nil else { throw ShelfError.keychain }
        let status = SecItemDelete(query as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw ShelfError.keychain }
    }

    #if DEBUG
    func removeFixture() {
        SecItemDelete(query as CFDictionary)
    }
    #endif

    func write(_ data: Data) throws {
        let attrs: [String: Any] = [kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleWhenUnlockedThisDeviceOnly]
        let status = SecItemUpdate(query as CFDictionary, attrs as CFDictionary)
        if status == errSecItemNotFound {
            let result = SecItemAdd(query.merging(attrs) { _, new in new } as CFDictionary, nil)
            guard result == errSecSuccess else { throw ShelfError.keychain }
        } else if status != errSecSuccess { throw ShelfError.keychain }
    }
}

struct BackupLocation: Codable, Sendable {
    let name: String
    let bookmark: Data
    var lastSuccess: Date?
    var error: String?
    var automaticUnlock = false
    var counts: BackupCounts?

    static func make(_ root: URL, paths: Paths) throws -> Self {
        try FolderAccess.scoped(root) { url, archive in
            let local = paths.documents.deletingLastPathComponent().resolvingSymlinksInPath().standardizedFileURL.path
            let path = url.resolvingSymlinksInPath().standardizedFileURL.path
            guard !archive, path != local, !path.hasPrefix(local + "/") else { throw ShelfError.backupInsideApp }
            let bookmark = try url.bookmarkData(options: .minimalBookmark, includingResourceValuesForKeys: nil, relativeTo: nil)
            return Self(name: url.lastPathComponent, bookmark: bookmark)
        }
    }
}

enum BackupEnvelope {
    static let magic = Data("NHSF1".utf8)
    static let filename = "用户数据.nhbackup"
    static func header(_ key: Data) -> Data { magic + Data(SHA256.hash(data: key)) }
    static func item(_ header: Data) -> SecureItem {
        SecureItem(service: "backup", name: header.base64EncodedString())
    }

    static func unlock(_ bytes: Data, code: String, cached: ((Data) throws -> Data?)? = nil) throws -> (PortableShelf, Data) {
        let count = bytes.starts(with: magic) ? magic.count + 32 : 0
        let header = Data(bytes.prefix(count))
        let input = code.trimmingCharacters(in: .whitespacesAndNewlines)
        let key: Data?
        if input.isEmpty {
            guard count > 0, header.count == count else { throw ShelfError.needRecoveryCode }
            if let cached { key = try cached(header) }
            else { key = try item(header).read() }
            guard key != nil else { throw ShelfError.needRecoveryCode }
        } else { key = Data(base64Encoded: input) }
        guard let key, key.count == 32, count == 0 || header == self.header(key),
              let box = try? AES.GCM.SealedBox(combined: bytes.dropFirst(count)),
              let data = try? AES.GCM.open(box, using: SymmetricKey(data: key)),
              let backup = try? JSONDecoder().decode(PortableShelf.self, from: data),
              backup.library.version == 1 else { throw ShelfError.badBackup }
        return (backup, key)
    }
}

/// One writer per active library. Commit the encrypted index only after the
/// referenced archives exist. Files removed from the shelf are never unlinked here.
actor FolderBackup {
    let paths: Paths
    private let configuration: URL
    private(set) var location: BackupLocation?
    private var digests = ArchiveDigests()
    private var delayed: Task<Void, Never>?
    private let privacy: CachePrivacy
    private var pending: (Data, Data, Library, Int)?
    private let remember: @Sendable (Data, Data) throws -> Void

    init(paths: Paths, privacy: CachePrivacy = CachePrivacy(), remember: @escaping @Sendable (Data, Data) throws -> Void = {
        try BackupEnvelope.item($0).write($1)
    }) {
        self.paths = paths
        self.privacy = privacy
        self.remember = remember
        configuration = paths.root.appendingPathComponent("BackupLocation.plist")
        if let bytes = try? Data(contentsOf: configuration) {
            location = try? PropertyListDecoder().decode(BackupLocation.self, from: bytes)
        }
    }

    func reloadAfterRecovery() {
        suspendWrites()
        location = (try? Data(contentsOf: configuration)).flatMap {
            try? PropertyListDecoder().decode(BackupLocation.self, from: $0)
        }
    }

    func suspendWrites() {
        delayed?.cancel()
        delayed = nil
        pending = nil
    }

    func stop() throws {
        if FileManager.default.fileExists(atPath: configuration.path) {
            try FileManager.default.removeItem(at: configuration)
        }
        suspendWrites()
        location = nil
    }

    private func checkAccess(_ ticket: Int) throws {
        try Task.checkCancellation()
        guard privacy.permits(ticket) else { throw CancellationError() }
    }

    func connect(_ url: URL, key: Data, encrypted: Data, shelf: Library, ticket: Int? = nil) throws {
        guard let ticket = ticket ?? privacy.ticket else { throw CancellationError() }
        try checkAccess(ticket)
        var selected = try BackupLocation.make(url, paths: paths)
        try write(url, key: key, encrypted: encrypted, shelf: shelf, ticket: ticket)
        try checkAccess(ticket)
        selected.automaticUnlock = (try? remember(BackupEnvelope.header(key), key)) != nil
        selected.lastSuccess = .now
        selected.counts = BackupCounts(shelf)
        try PropertyListEncoder().encode(selected).write(to: configuration, options: .atomic)
        suspendWrites()
        location = selected
    }

    func schedule(key: Data, encrypted: Data, shelf: Library, ticket: Int? = nil) {
        guard location != nil, let ticket = ticket ?? privacy.ticket, privacy.permits(ticket) else { return }
        pending = (key, encrypted, shelf, ticket)
        guard delayed == nil else { return }
        delayed = Task(priority: .utility) {
            do { try await Task.sleep(for: .seconds(2)) } catch { return }
            delayed = nil
            flush()
        }
    }

    func flush() {
        delayed?.cancel()
        delayed = nil
        guard var current = location, let (key, encrypted, shelf, ticket) = pending else { return }
        do {
            try checkAccess(ticket)
            var stale = false
            let url = try URL(resolvingBookmarkData: current.bookmark, options: [.withoutUI],
                              relativeTo: nil, bookmarkDataIsStale: &stale)
            if stale { current = try BackupLocation.make(url, paths: paths) }
            try write(url, key: key, encrypted: encrypted, shelf: shelf, ticket: ticket)
            try checkAccess(ticket)
            if !current.automaticUnlock {
                current.automaticUnlock = (try? remember(BackupEnvelope.header(key), key)) != nil
            }
            pending = nil
            current.lastSuccess = .now
            current.counts = BackupCounts(shelf)
            current.error = nil
        } catch is CancellationError {
            pending = nil
            return
        } catch {
            guard privacy.permits(ticket) else { pending = nil; return }
            current.error = ShelfError.message(error)
        }
        location = current
        try? PropertyListEncoder().encode(current).write(to: configuration, options: .atomic)
    }

    private func write(_ url: URL, key: Data, encrypted: Data, shelf: Library, ticket: Int) throws {
        try checkAccess(ticket)
        try FolderAccess.scoped(url) { root, archive in
            guard !archive else { throw ShelfError.folderAccess }
            var failure: NSError?
            var outcome: Result<Void, Error>?
            NSFileCoordinator().coordinate(writingItemAt: root, options: .forMerging, error: &failure) { directory in
                outcome = Result {
                    try checkAccess(ticket)
                    let fm = FileManager.default
                    let index = directory.appendingPathComponent(BackupEnvelope.filename)
                    let header = BackupEnvelope.header(key)
                    if fm.fileExists(atPath: index.path) {
                        _ = try FolderAccess.child([index.lastPathComponent], of: directory)
                        let handle = try FileHandle(forReadingFrom: index)
                        defer { try? handle.close() }
                        if try handle.read(upToCount: header.count) != header {
                            // Upgrade a pre-folder backup only after authenticating it.
                            guard try handle.seekToEnd() <= 128 * 1024 * 1024 else { throw ShelfError.backupConflict }
                            try handle.seek(toOffset: 0)
                            guard let bytes = try handle.readToEnd(), !bytes.starts(with: BackupEnvelope.magic),
                                  let prior = try? BackupEnvelope.unlock(bytes, code: key.base64EncodedString()),
                                  prior.0.profile == paths.profile.key else { throw ShelfError.backupConflict }
                        }
                    }
                    let copies = directory.appendingPathComponent("导入作品", isDirectory: true)
                    if !fm.fileExists(atPath: copies.path) {
                        try fm.createDirectory(at: copies, withIntermediateDirectories: false)
                    }
                    _ = try FolderAccess.child(["导入作品"], of: directory)
                    for entry in shelf.backupImports {
                        try checkAccess(ticket)
                        let name = Paths.copyName(entry.unedited)
                        let target = copies.appendingPathComponent(name)
                        let source = paths.imports.appendingPathComponent(name)
                        try FolderAccess.checkArchiveCopy(source)
                        if fm.fileExists(atPath: target.path) {
                            try FolderAccess.checkArchiveCopy(target)
                            let expected = try digests.digest(source)
                            guard try digests.digest(target) == expected else { throw ShelfError.backupConflict }
                            continue
                        }
                        let temp = copies.appendingPathComponent(".\(UUID().uuidString).partial.cbz")
                        defer { try? fm.removeItem(at: temp) }
                        try fm.copyItem(at: source, to: temp)
                        let expected = try digests.digest(source)
                        // Check the copied bytes before the index is advanced.
                        guard try ArchiveDigests.read(temp) == expected else { throw ShelfError.corruptArchive }
                        try checkAccess(ticket)
                        try fm.moveItem(at: temp, to: target)
                    }
                    try checkAccess(ticket)
                    try (header + encrypted).write(to: index, options: .atomic)
                }
            }
            guard failure == nil, let outcome else { throw ShelfError.folderAccess }
            try outcome.get()
        }
    }
}
