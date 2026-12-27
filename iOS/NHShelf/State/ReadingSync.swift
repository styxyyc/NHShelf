import Foundation
import Observation
import Synchronization

/// One registration per shelf mutation, even across repeated sync runs.
/// Watching the observable library covers direct nested edits as well as
/// the debounced save path. The observer never retains a copy of the books.
final class SyncRevision: Sendable {
    let identity: UUID
    private let stale = Mutex(false)
    var current: Bool { stale.withLock { !$0 } }

    @MainActor init(_ store: ShelfStore) {
        identity = store.identity
        withObservationTracking {
            _ = store.library
        } onChange: { [weak self] in
            self?.stale.withLock { $0 = true }
        }
    }
}

/// A foreground-only exchange. Reads from a provider never block shelf
/// saves. Edits made while awaiting a file are captured before applying it.
@MainActor @Observable
final class ReadingSync {
    private let paths: Paths
    private let storage: SyncStorage
    private let permission = CachePrivacy()
    @ObservationIgnored private var waiting: Task<Void,Never>?
    @ObservationIgnored private var loaded = false
    private(set) var link: SyncConnection?
    private(set) var busy = false
    private(set) var pendingReview = false
    private(set) var invalid = false
    private(set) var error: String?
    private(set) var progress: String?
    private var dirty = false
    @ObservationIgnored private var observed: SyncRevision?

    func revision(of store: ShelfStore) -> SyncRevision {
        if let observed, observed.identity == store.identity, observed.current { return observed }
        let revision = SyncRevision(store)
        observed = revision
        return revision
    }

    init(paths: Paths) {
        self.paths = paths
        self.storage = SyncStorage(paths)
    }

    private func usable(_ store: ShelfStore) -> Bool {
        store.active && !store.readingBlocked && !store.replacing && !store.inBackground &&
        store.reader == nil && !store.privacyActive && store.profile == paths.profile
    }

    func pause() {
        waiting?.cancel()
        waiting = nil
        permission.set(true)
    }

    /// Cold launch can open an external file or a private session before the
    /// first foreground callback. Load the saved link once it is safe to do so.
    func resume(_ store: ShelfStore) {
        guard usable(store) else { return }
        if loaded { schedule(store,delay: 2); return }
        Task { [weak self, weak store] in
            guard let self, let store else { return }
            await self.foreground(store)
            self.schedule(store,delay: 2)
        }
    }

    func foreground(_ store: ShelfStore) async {
        guard usable(store), !busy else { return }
        permission.set(false)
        if !loaded {
            loaded = true
            if !FileManager.default.fileExists(atPath: paths.syncConnection.path) { return }
            busy = true
            defer { busy = false }
            do {
                link = try await storage.load()
                pendingReview = FileManager.default.fileExists(atPath: paths.reviewSync.path)
                error = link?.lastError
            } catch {
                invalid = true
                self.error = "本机同步设置无法读取，请停止并重新连接"
            }
        }
        if !pendingReview, let link, link.lastSuccess?.timeIntervalSinceNow ?? -300 < -45 || dirty {
            schedule(store,delay: 1)
        }
    }

    func schedule(_ store: ShelfStore, delay: Double = 7) {
        guard link != nil, !pendingReview, !invalid, usable(store) else { return }
        dirty = true
        guard !busy, waiting == nil else { return }
        waiting = Task(priority: .utility) { [weak self,weak store] in
            do { try await Task.sleep(for: .seconds(delay)) } catch { return }
            guard let self, let store else { return }
            self.waiting = nil
            await self.run(store)
        }
    }

    func connect(_ store: ShelfStore, folder url: URL, joining: Bool, code: String, history: Bool) async {
        if !loaded { await foreground(store) }
        guard usable(store), !busy, link == nil, !invalid else { return }
        busy = true
        permission.set(false)
        let token = permission.ticket
        error = nil
        do {
            let key: Data
            if joining {
                guard let data = Data(base64Encoded: code.trimmingCharacters(in: .whitespacesAndNewlines)),
                      data.count == 32 else { throw ShelfError.syncMismatch }
                key = data
            } else { key = SyncFolder.newSecret() }
            let location = try BackupLocation.make(url, paths: paths)
            let folder = try SyncFolder(profile: paths.profile.key,location: location,secret: key)
            let start = SyncConnection(location: location,replica: SyncReplica(profile: paths.profile),
                                       history: history,keyID: UUID().uuidString)
            if joining { _ = try await folder.read() }
            guard usable(store), permission.permits(token) else { throw CancellationError() }
            try start.secureItem.write(key)
            do {
                try await storage.save(start, permission: permission,ticket: token)
                if !joining { try await folder.create(permission: permission,ticket: token) }
            } catch {
                try? await storage.stop()
                try? start.secureItem.removeSyncSecret()
                throw error
            }
            loaded = true
            link = start
        } catch is CancellationError {
        } catch { self.error = ShelfError.message(error) }
        busy = false
        if link != nil { await run(store) }
    }

    func code() throws -> String {
        guard let secret = try link?.secureItem.read() else { throw ShelfError.keychain }
        return secret.base64EncodedString()
    }

    func stop() async {
        guard !busy else { return }
        busy = true
        pause()
        defer { busy = false }
        do {
            let item = link?.secureItem
            try await storage.stop()
            link = nil
            invalid = false
            pendingReview = false
            progress = nil
            error = nil
            dirty = false
            try item?.removeSyncSecret()
        } catch { self.error = ShelfError.message(error) }
    }

    func run(_ store: ShelfStore, review: Bool = false, history: Bool? = nil,
             resolution: (UUID,Bool)? = nil) async {
        guard !busy, usable(store), !invalid, !pendingReview || review, var saved = link else { return }
        waiting?.cancel()
        waiting = nil
        permission.set(false)
        let ticket = permission.ticket
        busy = true
        dirty = false
        error = nil
        progress = "正在读取共享目录…"
        defer {
            busy = false
            progress = nil
            // A bookmark or preference may have changed after the second
            // capture, while the file provider was still writing the packet.
            if dirty, error == nil, !Task.isCancelled { schedule(store,delay: 1) }
        }
        if let history { saved.history = history }
        let allowed = saved.history && store.options.keepHistory
        var checkpoint = saved
        func validate() throws {
            try Task.checkCancellation()
            guard permission.permits(ticket), usable(store),
                  allowed == (saved.history && store.options.keepHistory) else { throw CancellationError() }
        }
        do {
            let folder = try saved.folder()
            let initial = revision(of: store)
            if !pendingReview {
                saved.replica = try await saved.replica.capturing(store.persistentSnapshot,history: allowed)
                try validate()
                checkpoint = saved
                // If the directory is offline, the version clock and local
                // edits are still available after a cold restart.
                try await storage.save(saved,permission: permission,ticket: ticket)
                link = saved
            }
            let packets = try await folder.read()
            try validate()
            // Optimistic commit. A selection, download, or bookmark can
            // change while the large dictionaries are being merged. Retry
            // against a fresh snapshot, then yield to an active user.
            var update: SyncUpdate?
            for _ in 0..<3 {
                let base = revision(of: store)
                let result = try await saved.replica.reconciled(with: packets, shelf: store.library,
                    history: allowed, recapture: base !== initial, review: pendingReview, resolution: resolution)
                try validate()
                if base.current { update = result; break }
            }
            guard let update else { throw CancellationError() }
            saved.replica = update.replica
            if let next = update.shelf {
                store.library = next
                store.tastesChanged()
                try await store.flush()
            }
            try validate()
            checkpoint = saved
            try await storage.save(saved,permission: permission,ticket: ticket)
            if pendingReview { try await storage.reviewed(); pendingReview = false }
            link = saved
            if let outgoing = update.outgoing {
                progress = "正在保存合并结果…"
                try await folder.write(outgoing,permission: permission,ticket: ticket)
            }
            guard permission.permits(ticket), usable(store) else { throw CancellationError() }
            saved.lastSuccess = Date()
            saved.lastError = nil
            try await storage.save(saved,permission: permission,ticket: ticket)
            link = saved
        } catch is CancellationError {
            dirty = true
        } catch {
            guard permission.permits(ticket) else { return }
            self.error = ShelfError.message(error)
            checkpoint.lastError = self.error
            link = checkpoint
            try? await storage.save(checkpoint,permission: permission,ticket: ticket)
        }
    }
}

