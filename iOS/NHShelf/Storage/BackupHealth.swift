import Foundation
import CryptoKit

struct BackupCounts: Codable, Sendable, Equatable {
    var works = 0
    var favorites = 0
    var marks = 0
    var imports = 0
    var unfinished = 0

    init(_ shelf: Library) {
        works = shelf.entries.count
        unfinished = shelf.transfers.count
        for item in shelf.entries.values {
            if item.favorite { favorites += 1 }
            marks += item.bookmarks.count
            if item.card.id.isImport && (item.downloaded || item.offline != nil) { imports += 1 }
        }
    }
}

struct BackupInventory: Codable, Sendable {
    var date: Date
    var counts: BackupCounts
    var digests: [String:String]
}

/// Avoid re-reading every archived book on every page turn. A manual
/// verification always bypasses this in-memory optimization.
struct ArchiveDigests: Sendable {
    private struct Stamp: Equatable, Sendable {
        let date: Date?
        let created: Date?
        let size: Int?
    }
    private var values = [URL:(Stamp,String)]()

    mutating func inventory(_ shelf: Library, at folder: URL) throws -> BackupInventory {
        var digests = [String:String]()
        for item in shelf.backupImports {
            try Task.checkCancellation()
            let name = Paths.copyName(item.unedited)
            let url = folder.appendingPathComponent(name)
            digests[item.card.id.key] = try digest(url)
        }
        return BackupInventory(date: Date(), counts: BackupCounts(shelf),digests: digests)
    }

    mutating func digest(_ file: URL) throws -> String {
        try FolderAccess.checkArchiveCopy(file)
        let meta = try file.resourceValues(forKeys: [.fileSizeKey,.contentModificationDateKey,.creationDateKey])
        let stamp = Stamp(date: meta.contentModificationDate, created: meta.creationDate, size: meta.fileSize)
        if let cached = values[file], cached.0 == stamp, stamp.date != nil { return cached.1 }
        let value = try Self.read(file)
        values[file] = (stamp,value)
        return value
    }

    static func read(_ file: URL) throws -> String {
        try FolderAccess.checkArchiveCopy(file)
        guard let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize,
              (1...Limits.archiveBytes).contains(size) else { throw ShelfError.oversized }
        let stream = try FileHandle(forReadingFrom: file)
        defer { try? stream.close() }
        var hash = SHA256()
        var total = 0
        while let bytes = try stream.read(upToCount: 512 * 1024), !bytes.isEmpty {
            try Task.checkCancellation()
            total += bytes.count
            guard total <= size else { throw ShelfError.corruptArchive }
            hash.update(data: bytes)
        }
        guard total == size else { throw ShelfError.corruptArchive }
        return Data(hash.finalize()).base64EncodedString()
    }
}

extension Library {
    var backupImports: [Entry] {
        entries.values.filter { $0.card.id.isImport && ($0.downloaded || $0.offline != nil) }
    }
}

extension PortableShelf {
    var owner: Profile? { Profile(key: profile) }
}

struct BackupAudit: Sendable {
    let profile: String
    var libraryName: String { Profile(key: profile)?.libraryName ?? "未识别的书库" }
    let date: Date?
    let summary: BackupCounts
    let legacy: Bool
    var verifiedImports = 0
    var missing = 0
    var damaged = 0
    var pending = 0
    var space: Int64 = 0
    var valid: Bool { verifiedImports == summary.imports && missing + damaged + pending == 0 }

    @concurrent static func verify(folder: URL, code: String) async throws -> Self {
        try inspect(folder: folder, code: code).audit
    }

    /// Only the confirmation flow retains the unlocked material. Neither
    /// success nor failure writes a single byte to the selected directory.
    static func inspect(folder: URL, code: String, stage: URL? = nil,
                        available: Int64? = nil) throws -> (audit: Self, snapshot: PortableShelf, key: Data) {
        try FolderAccess.scoped(folder) { root, single in
            guard !single else { throw ShelfError.folderAccess }
            let index = try FolderAccess.child([BackupEnvelope.filename], of: root)
            try requireResident(index)
            let (package, key, date) = try FolderAccess.coordinated(index) { value in
                let meta = try value.resourceValues(forKeys: [.fileSizeKey,.isRegularFileKey,.contentModificationDateKey])
                guard meta.isRegularFile == true, let size = meta.fileSize, size > 0 && size <= 128*1024*1024
                else { throw ShelfError.badBackup }
                let (package,key) = try BackupEnvelope.unlock(Data(contentsOf: value),code: code)
                return (package,key,meta.contentModificationDate)
            }
            try Task.checkCancellation()
            let shelf = package.library
            guard let profile = package.owner, profile.signedIn == (package.credential != nil),
                  shelf.entries.allSatisfy({ id, entry in
                      id == entry.card.id.key && !id.contains("/") && !id.contains("\\") &&
                      (0...Limits.pageCount).contains(entry.card.pageCount)
                  }) else { throw ShelfError.badBackup }
            let totals = BackupCounts(shelf)
            let imports = shelf.backupImports
            if let inventory = package.inventory {
                guard inventory.counts == totals, Set(inventory.digests.keys) == Set(imports.map(\.card.id.key))
                else { throw ShelfError.badBackup }
            }
            var audit = Self(profile: package.profile, date: package.inventory?.date ?? date,
                             summary: totals, legacy: package.inventory == nil)
            for entry in imports {
                try Task.checkCancellation()
                let name = Paths.copyName(entry.unedited)
                do {
                    let path = try FolderAccess.child(["导入作品", name], of: root)
                    try requireResident(path)
                    let amount: Int64 = try FolderAccess.coordinated(path) { url in
                        try FolderAccess.checkArchiveCopy(url)
                        let archive = try ComicArchive(url: url)
                        let bytes = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
                        let required = archive.entries.reduce(Int64(bytes)*2) { $0 + Int64($1.uncompressed) }
                        if let stage {
                            if let available { try OfflineCapacity.check(available: available, bytes: audit.space+required) }
                            else { try OfflineCapacity.require(at: stage, bytes: required) }
                        }
                        guard archive.entries.count == entry.card.pageCount else { throw ShelfError.corruptArchive }
                        let source: URL
                        if let stage {
                            source = stage.appendingPathComponent(name)
                            try FileManager.default.copyItem(at: url,to: source)
                        } else { source = url }
                        if let expected = package.inventory?.digests[entry.card.id.key] {
                            guard try ArchiveDigests.read(source) == expected else { throw ShelfError.corruptArchive }
                        }
                        // On a restore, installArchive performs the full CRC,
                        // image decode and content hash inside the staging area.
                        if stage == nil {
                            var hash = SHA256()
                            for i in archive.entries.indices {
                                try Task.checkCancellation()
                                try autoreleasepool {
                                    let bytes = try archive.contents(at: i)
                                    _ = try PictureCodec.info(bytes,verify: true)
                                    hash.update(data: Data(SHA256.hash(data: bytes)))
                                }
                            }
                            if let key = entry.unedited.contentKey, key != Data(hash.finalize()).base64EncodedString() {
                                throw ShelfError.corruptArchive
                            }
                        }
                        return required
                    }
                    audit.verifiedImports += 1
                    audit.space += amount
                } catch is CancellationError { throw CancellationError() }
                catch ShelfError.insufficientSpace { throw ShelfError.insufficientSpace }
                catch let error as CocoaError where error.code == .fileWriteOutOfSpace { throw ShelfError.insufficientSpace }
                catch ShelfError.cloudOnly { audit.pending += 1 }
                catch ShelfError.folderAccess { audit.pending += 1 }
                catch ShelfError.folderChanged { audit.missing += 1 }
                catch where error is URLError { audit.pending += 1 }
                catch { audit.damaged += 1 }
            }
            return (audit,package,key)
        }
    }

    private static func requireResident(_ url: URL) throws {
        guard !FolderAccess.hasPlaceholder(url) else { throw ShelfError.cloudOnly }
        let attrs = try url.resourceValues(forKeys: FolderAccess.keys)
        guard !FolderAccess.needsDownload(url,attrs) else { throw ShelfError.cloudOnly }
    }
}

