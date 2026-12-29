#if os(iOS) && canImport(NHShelfRust)
import Foundation
import Observation

@MainActor @Observable final class WindowsSync {
    struct Target: Codable, Equatable {
        let id, total: Int
        let media: String?
        let title: String
        var page: Int
        var point: WindowsPeer.Point?
        var includeShelf: Bool?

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

    func synchronize(_ entry: Entry, store: ShelfStore, upload: Bool, automatic: Bool, includeShelf: Bool = false) async throws {
        guard usable(store), var current = link, let base = remote,
              base.id == entry.card.id.remote, base.pages == entry.card.pageCount,
              base.edition == PublicShelf.edition(entry.card), base.profile == store.profile.key,
              store.library[entry.card.id] == entry else { throw ShelfError.syncMismatch }
        if automatic && includeShelf && (base.value.favorite != entry.favorite || base.value.later != (entry.laterAt != nil)) {
            throw ExchangeIssue("请先通过完整文件对齐这本作品的收藏和待读，再开启书架同步。")
        }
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
            current.target = Target(id: base.id, total: base.pages, media: base.edition, title: base.title, page: page,
                                    point: remote?.value, includeShelf: includeShelf)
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
                guard var current = link, let edition = target.media, !store.syncing,
                      !store.favoritePending(entry.card.id) else { return }
                // Upgrade previously confirmed progress-only selections with a fresh read.
                guard let prior = target.point else {
                    try await compare(entry, store: store)
                    guard let remote, remote.page == target.page else { message = "进度已变化，请重新核对。"; return }
                    current.target?.point = remote.value
                    try save(current)
                    schedule(store)
                    return
                }
                let base = WindowsPeer.Position(id: target.id, pages: target.total, title: target.title,
                                                profile: store.profile.key, edition: edition, value: prior)
                var next = prior
                next.page = entry.page
                next.furthest = max(entry.page, prior.furthest)
                if target.includeShelf == true {
                    next.favorite = entry.favorite
                    next.later = entry.laterAt != nil
                }
                let changed = next != prior
                let reply = try await current.peer.exchange(base, value: changed ? next : nil)
                try Task.checkCancellation()
                guard usable(store), automatic == target, store.library[entry.card.id] == entry,
                      !store.syncing, !store.favoritePending(entry.card.id) else { return }
                guard let (latest, conflict) = reply else { message = "没有可应用的变化。"; return }
                remote = latest
                let point = latest.value
                guard !conflict, point.page > 0 else { message = "两端进度不同，请手动核对。"; return }
                if point.page != entry.page && store.reader != nil { message = "退出阅读器后再同步。"; return }
                if point.page != entry.page { store.library.record(entry.card, page: point.page) }
                if target.includeShelf == true {
                    if point.favorite != entry.favorite { store.library.markFavorite(entry.card, point.favorite) }
                    if point.later != (entry.laterAt != nil) {
                        store.library[entry.card.id]?.laterAt = point.later ? Date() : nil
                    }
                }
                if store.library[entry.card.id] != entry {
                    store.tastesChanged()
                    try await store.flush(localOnly: true)
                    guard usable(store), automatic == target else { return }
                }
                current.target?.point = point
                current.target?.page = point.page
                try save(current)
                if store.library[entry.card.id] != entry { store.persist() }
                message = "已同步到第 \(point.page) 页。"
            }
        }
    }
}
#endif
