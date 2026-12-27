import Foundation
import CryptoKit

/// A user-selected provider is the transport. Each writer owns exactly
/// one file. Files made by another device are opened read-only.
struct SyncFolder: Sendable {
    private static let directory = "NHshelf-接续"
    private static let owner = "Channel.nhsync"
    private static let version = Data("NHsync1".utf8)
    private static let maxBytes = 96 * 1024 * 1024
    let profile: String
    private let location: BackupLocation
    private let secret: Data

    var name: String { location.name }
    init(profile: String, location: BackupLocation, secret: Data) throws {
        guard secret.count == 32 else { throw ShelfError.syncMismatch }
        self.profile = profile
        self.location = location
        self.secret = secret
    }

    static func newSecret() -> Data { SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) } }

    private func seal(_ bytes: Data, name: String) throws -> Data {
        let box = try AES.GCM.seal(bytes, using: SymmetricKey(data: secret),
                                  authenticating: Self.version + Data(name.utf8))
        guard let data = box.combined, data.count < Self.maxBytes else { throw ShelfError.oversized }
        return Self.version + data
    }

    private func open(_ url: URL) throws -> Data {
        let attrs = try url.resourceValues(forKeys: FolderAccess.keys)
        guard attrs.isRegularFile == true, attrs.isSymbolicLink != true, attrs.isAliasFile != true,
              let size = attrs.fileSize, (1...Self.maxBytes).contains(size) else { throw ShelfError.syncMismatch }
        guard !FolderAccess.needsDownload(url,attrs) else { throw ShelfError.cloudOnly }
        let data = try Data(contentsOf: url)
        guard data.starts(with: Self.version),
              let box = try? AES.GCM.SealedBox(combined: data.dropFirst(Self.version.count)),
              let decoded = try? AES.GCM.open(box, using: SymmetricKey(data: secret),
                  authenticating: Self.version + Data(url.lastPathComponent.utf8)) else { throw ShelfError.syncMismatch }
        return decoded
    }

    private func root<T>(write: Bool, _ block: (URL) throws -> T) throws -> T {
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: location.bookmark, options: [.withoutUI],
                                 relativeTo: nil, bookmarkDataIsStale: &stale) else { throw ShelfError.syncUnavailable }
        return try FolderAccess.scoped(url) { root, single in
            guard !single else { throw ShelfError.syncUnavailable }
            if !write { return try FolderAccess.coordinated(root, block) }
            var failure: NSError?
            var value: Result<T,Error>?
            NSFileCoordinator().coordinate(writingItemAt: root,options: .forMerging,error: &failure) { coordinated in
                value = Result { try block(coordinated) }
            }
            guard failure == nil, let value else { throw ShelfError.syncUnavailable }
            return try value.get()
        }
    }

    private func validate(_ root: URL) throws -> URL {
        let directory = try FolderAccess.child([Self.directory],of: root)
        let owner = try FolderAccess.child([Self.owner],of: directory)
        guard !FolderAccess.hasPlaceholder(owner) else { throw ShelfError.cloudOnly }
        guard try open(owner) == Data(profile.utf8) else { throw ShelfError.syncMismatch }
        return directory
    }

    @concurrent func create(permission: CachePrivacy, ticket: Int?) async throws {
        try root(write: true) { base in
            try Task.checkCancellation()
            guard permission.permits(ticket) else { throw CancellationError() }
            let fm = FileManager.default
            let directory = base.appendingPathComponent(Self.directory, isDirectory: true)
            guard !fm.fileExists(atPath: directory.path), !FolderAccess.hasPlaceholder(directory) else {
                throw ShelfError.syncMismatch
            }
            let temp = base.appendingPathComponent("." + UUID().uuidString, isDirectory: true)
            try fm.createDirectory(at: temp, withIntermediateDirectories: false)
            defer { try? fm.removeItem(at: temp) }
            try seal(Data(profile.utf8),name: Self.owner).write(to: temp.appendingPathComponent(Self.owner),options: .atomic)
            guard permission.permits(ticket) else { throw CancellationError() }
            try fm.moveItem(at: temp,to: directory)
        }
    }

    @concurrent func read() async throws -> [SyncDocument] {
        try root(write: false) { base in
            let folder = try validate(base)
            let files = try FileManager.default.contentsOfDirectory(at: folder,
                               includingPropertiesForKeys: Array(FolderAccess.keys))
            guard files.count <= 256 else { throw ShelfError.oversized }
            var results = [SyncDocument]()
            var total = 0
            for file in files.sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) {
                try Task.checkCancellation()
                let name = file.lastPathComponent
                if name.hasSuffix(".nhsync.icloud") { throw ShelfError.cloudOnly }
                guard name != Self.owner, file.pathExtension == "nhsync" else { continue }
                let expected = file.deletingPathExtension().lastPathComponent
                guard UUID(uuidString: expected) != nil else { throw ShelfError.syncMismatch }
                let bytes = try open(file)
                total += bytes.count
                guard total <= 160*1024*1024 else { throw ShelfError.oversized }
                guard let doc = try? JSONDecoder().decode(SyncDocument.self, from: bytes),
                      doc.profile == profile, doc.version == 1, doc.writer == expected else { throw ShelfError.syncMismatch }
                results.append(doc)
            }
            return results
        }
    }

    @concurrent func write(_ document: SyncDocument, permission: CachePrivacy, ticket: Int?) async throws {
        try Task.checkCancellation()
        guard permission.permits(ticket) else { throw CancellationError() }
        guard document.profile == profile, UUID(uuidString: document.writer) != nil else { throw ShelfError.syncMismatch }
        let name = document.writer + ".nhsync"
        let payload = try seal(JSONEncoder().encode(document), name: name)
        try root(write: true) { base in
            let folder = try validate(base)
            let target = folder.appendingPathComponent(name)
            if FileManager.default.fileExists(atPath: target.path) {
                _ = try FolderAccess.child([name],of: folder)
                _ = try open(target)
            }
            if FolderAccess.hasPlaceholder(target) { throw ShelfError.cloudOnly }
            try Task.checkCancellation()
            guard permission.permits(ticket) else { throw CancellationError() }
            try payload.write(to: target,options: .atomic)
        }
    }
}

struct SyncConnection: Codable, Sendable {
    var location: BackupLocation
    var replica: SyncReplica
    var history: Bool
    var lastSuccess: Date?
    var lastError: String?
    var keyID: String

    var secureItem: SecureItem { SecureItem(service: "reading-sync",name: keyID) }

    func folder() throws -> SyncFolder {
        guard let key = try secureItem.read() else { throw ShelfError.keychain }
        return try SyncFolder(profile: replica.profile,location: location,secret: key)
    }
}

extension Paths {
    var syncConnection: URL { root.appendingPathComponent("DeviceSync.json") }
    var reviewSync: URL { root.appendingPathComponent("ReviewSync") }
}

/// This file belongs to the local installation. It is never part of a
/// portable backup. The pairing secret is stored separately in the Keychain.
actor SyncStorage {
    let paths: Paths
    init(_ paths: Paths) { self.paths = paths }

    func load() throws -> SyncConnection? {
        guard FileManager.default.fileExists(atPath: paths.syncConnection.path) else { return nil }
        let connection = try JSONDecoder().decode(SyncConnection.self,from: Data(contentsOf: paths.syncConnection))
        guard connection.replica.profile == paths.profile.key else { throw ShelfError.syncMismatch }
        return connection
    }

    func save(_ value: SyncConnection, permission: CachePrivacy, ticket: Int?) throws {
        guard value.replica.profile == paths.profile.key else { throw ShelfError.syncMismatch }
        let bytes = try JSONEncoder().encode(value)
        guard permission.permits(ticket) else { throw CancellationError() }
        #if os(iOS)
        try bytes.write(to: paths.syncConnection,options: [.atomic,.completeFileProtection])
        #else
        try bytes.write(to: paths.syncConnection,options: .atomic)
        #endif
    }

    func reviewed() throws {
        if FileManager.default.fileExists(atPath: paths.reviewSync.path) { try FileManager.default.removeItem(at: paths.reviewSync) }
    }

    func stop() throws {
        if FileManager.default.fileExists(atPath: paths.syncConnection.path) {
            try FileManager.default.removeItem(at: paths.syncConnection)
        }
        try reviewed()
    }
}

