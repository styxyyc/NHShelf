#if os(iOS) && canImport(NHShelfRust)
import Foundation
import Observation

@MainActor @Observable final class WindowsSync {
    struct Target: Codable, Equatable {
        let id, total: Int
        let media: String?
        let title: String
        var page: Int

        func matches(_ entry: Entry) -> Bool {
            entry.card.id.remote == id && entry.card.pageCount == total && PublicShelf.edition(entry.card) == media
        }
    }

    private struct Connection: Codable {
        let peer: WindowsPeer
        var target: Target?
    }

    private let key: SecureItem
    private var link: Connection?
    private var scheduled: Task<Void, Never>?
    private(set) var busy = false
    private(set) var message = ""
    private(set) var remote: WindowsPeer.Position?
    var address: String? { link?.peer.address.absoluteString }
    var automatic: Target? { link?.target }

    init(profile: Profile) {
        key = SecureItem(service: "windows-progress", name: profile.key)
    }

    func restore() {
        guard link == nil else { return }
        do {
            if let data = try key.read() { link = try JSONDecoder().decode(Connection.self, from: data) }
        } catch { message = "无法读取配对信息，请解锁后重试。" }
    }

    private func save(_ value: Connection) throws {
        try key.write(JSONEncoder().encode(value))
        link = value
    }

    func perform(_ work: () async throws -> Void) async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        do { try await work() }
        catch is CancellationError {}
        catch { message = (error as? ExchangeIssue)?.message ?? ShelfError.message(error) }
    }

    func pair(_ host: String, code: String, remember: Bool) async throws {
        let peer = try await WindowsPeer(host).pair(code: code.trimmingCharacters(in: .whitespacesAndNewlines), remember: remember)
        do { try save(Connection(peer: peer)) }
        catch { try? await peer.logout(); throw error }
        message = "已配对。请选择作品核对电脑进度。"
    }

    func disconnect() async throws {
        pause()
        let peer = link?.peer
        try key.removeWindowsPeer()
        link = nil
        remote = nil
        do {
            try await peer?.logout()
            message = "已解除配对。"
        } catch { message = "已移除本机授权。电脑未确认，请在电脑端撤销信任。" }
    }

    private func usable(_ store: ShelfStore) -> Bool {
        store.active && !store.replacing && !store.inBackground && !store.readingBlocked &&
        !store.privacyActive && store.options.keepHistory && store.profile.key == key.name
    }

    func compare(_ entry: Entry, store: ShelfStore) async throws {
        guard usable(store), let peer = link?.peer, let id = entry.card.id.remote,
              (1...999_999_999).contains(id), entry.card.pageCount > 0 else { throw ShelfError.syncUnavailable }
        remote = nil
        let value = try await peer.read(entry.card, profile: store.profile.key)
        guard usable(store), store.library[entry.card.id]?.card == entry.card else { throw CancellationError() }
        remote = value
        message = "电脑已核对账号和作品版本。"
    }

    func synchronize(_ entry: Entry, store: ShelfStore, upload: Bool, automatic: Bool) async throws {
        guard usable(store), var current = link, let base = remote,
              base.id == entry.card.id.remote, base.pages == entry.card.pageCount,
              base.edition == PublicShelf.edition(entry.card), base.profile == store.profile.key,
              store.library[entry.card.id] == entry else { throw ShelfError.syncMismatch }
        var page = base.page
        if upload && entry.page != page {
            let (latest, conflict) = try await current.peer.submit(base, page: entry.page)
            remote = latest
            if conflict {
                message = "电脑进度已变化，已重新读取。请核对后选择方向。"
                return
            }
            page = latest.page
        } else if !upload {
            guard store.reader == nil, page > 0 else { throw ShelfError.syncUnavailable }
            if page != entry.page {
                store.library.record(entry.card, page: page)
                store.persist()
            }
        }
        if automatic {
            current.target = Target(id: base.id, total: base.pages, media: base.edition, title: base.title, page: page)
        } else if current.target?.id == base.id { current.target = nil }
        try save(current)
        message = "已同步到第 \(page) 页。"
    }

    func stopAutomatic() throws {
        pause()
        guard var current = link else { return }
        current.target = nil
        try save(current)
        message = "已停止自动同步。"
    }

    func pause() { scheduled?.cancel(); scheduled = nil }

    // One explicitly confirmed edition. Never move a live reader or overwrite a
    // changed desktop cursor. Reconcile only against the last acknowledged page.
    func schedule(_ store: ShelfStore, book: BookID? = nil) {
        guard let target = automatic, book == nil || book == .site(target.id), usable(store) else { return }
        pause()
        scheduled = Task { [weak self, weak store] in
            do { try await Task.sleep(for: .seconds(2)) } catch { return }
            guard let self, let store, !busy, automatic == target, usable(store),
                  let entry = store.library[.site(target.id)], target.matches(entry), entry.page > 0 else { return }
            await perform {
                try await compare(entry, store: store)
                try Task.checkCancellation()
                guard let remote, remote.title == target.title, store.library[entry.card.id] == entry else { return }
                if remote.page == target.page && entry.page == target.page { message = "进度一致。"; return }
                if remote.page == target.page {
                    try await synchronize(entry, store: store, upload: true, automatic: true)
                } else if (entry.page == target.page || entry.page == remote.page), remote.page > 0, store.reader == nil {
                    try await synchronize(entry, store: store, upload: false, automatic: true)
                } else { message = "两端进度不同，请手动核对。" }
            }
        }
    }
}
#endif
