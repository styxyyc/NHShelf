import Foundation

extension ShelfStore {
    private func validName(_ text: String, except: UUID? = nil) -> String? {
        let value = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard active, (1...48).contains(value.count),
              !library.lists.contains(where: { $0.id != except && $0.title.localizedCaseInsensitiveCompare(value) == .orderedSame })
        else { return nil }
        return value
    }

    @discardableResult func createList(_ text: String) -> UUID? {
        guard let name = validName(text) else { return nil }
        let list = BookList(title: name)
        library.lists.append(list)
        persist()
        return list.id
    }

    @discardableResult func renameList(_ id: UUID, to text: String) -> Bool {
        guard let name = validName(text, except: id), let i = library.lists.firstIndex(where: { $0.id == id }) else { return false }
        library.lists[i].title = name
        persist()
        return true
    }

    func deleteList(_ id: UUID) {
        guard let i = library.lists.firstIndex(where: { $0.id == id }) else { return }
        let removed = library.lists.remove(at: i)
        persist()
        hint("书单已删除，作品已保留", symbol: "books.vertical") { store in
            guard !store.library.lists.contains(where: { $0.id == id }) else { return }
            let target = min(store.library.lists.count, i)
            store.library.lists.insert(removed, at: target)
            store.persist()
        }
    }

    func editList(_ id: UUID, cards: [Card], adding: Bool) {
        guard active, let i = library.lists.firstIndex(where: { $0.id == id }) else { return }
        var ids = library.lists[i].items
        if adding {
            var present = Set(ids)
            for card in cards where present.insert(card.id).inserted {
                if library[card.id] == nil { library.update(card) { _ in } }
                if library[card.id] != nil { ids.append(card.id) }
            }
        } else {
            let removing = Set(cards.map(\.id))
            ids.removeAll { removing.contains($0) }
        }
        let delta = abs(ids.count - library.lists[i].items.count)
        library.lists[i].items = ids
        persist()
        hint(adding ? "已加入 \(delta) 本" : "已移出 \(delta) 本", symbol: "books.vertical")
    }

    func updateKnownFollows(_ cards: [Card]) {
        guard active, !privacyActive, !readingBlocked, !replacing, let rules = library.follows, !rules.isEmpty else { return }
        let matches = cards.filter { card in rules.contains { $0.matches(card) } }
        guard !matches.isEmpty else { return }
        var updated = library
        updated.mergeFollows(matches)
        guard updated.following != library.following else { return }
        library.following = updated.following
        persist()
    }

    /// Removing a rule, locking or changing privacy must also free the
    /// next request. An old network response may outlive its cancellation.
    func stopFollowRefresh() {
        followJob?.cancel()
        followJob = nil
        failedFollowPages.removeAll()
        followError = nil
    }

    enum FollowLoad { case open, refresh, next, retry }

    /// Plan just one request per distinct tag. An unchanged visit during
    /// cooldown should neither trigger a spinner nor rewrite the library.
    func refreshFollows(_ action: FollowLoad = .open) async {
        guard active, !privacyActive, !readingBlocked, !replacing, !Task.isCancelled,
              let permission = disk.privacy.ticket, let rules = library.follows, !rules.isEmpty else { return }
        if let followJob, !followJob.isCancelled { return }
        if action == .open || action == .refresh {
            let existing = library.entries.values.filter { $0.sourceMissing != true }.map(\.card)
            updateKnownFollows(existing)
        }
        var seen = Set<Int>()
        let requests: [(tag:Tag,page:Int)] = rules.compactMap { rule in
            guard let tag = rule.siteTag, seen.insert(tag.id).inserted else { return nil }
            let key = String(tag.id)
            let page: Int?
            switch action {
            case .retry: page = failedFollowPages[tag.id]
            case .next: page = library.following?.more[key]
            case .open:
                if let date = library.following?.checked[key],
                   (0..<900).contains(Date().timeIntervalSince(date)) { return nil }
                page = 1
            case .refresh: page = 1
            }
            guard let page, page > 0 else { return nil }
            return (tag, page)
        }
        guard !requests.isEmpty else { return }
        let job = Task { [weak self] in
            guard let self else { return }
            await self.fetchFollows(requests, permission: permission, rules: rules.map(\.id),
                                    fresh: action == .refresh || action == .retry)
        }
        followJob = job
        defer { if followJob == job { followJob = nil } }
        await withTaskCancellationHandler {
            await job.value
        } onCancel: { job.cancel() }
    }

    private func fetchFollows(_ requests: [(tag:Tag,page:Int)], permission: Int,
                              rules: [UUID], fresh: Bool) async {
        func current() -> Bool {
            active && !Task.isCancelled && !readingBlocked && !replacing
                && disk.privacy.permits(permission) && library.follows?.map(\.id) == rules
        }
        guard current() else { return }
        // On rate limiting, the unrequested tail also belongs in the retry.
        var pending = Dictionary(uniqueKeysWithValues: requests.map { ($0.tag.id, $0.page) })
        followError = nil
        failedFollowPages.removeAll()
        for (tag,page) in requests {
            guard current() else { return }
            let key = String(tag.id)
            do {
                let result = try await fresh ? api.refresh(.tagged(tag), page:page) : api.list(.tagged(tag), page:page)
                guard current() else { return }
                pending[tag.id] = nil
                library.mergeFollows(result.items)
                library.following?.more[key] = !result.items.isEmpty && result.pageCount > page ? page + 1 : nil
                if page == 1 { library.following?.checked[key] = Date() }
                persist()
            } catch {
                guard current() else { return }
                followError = ShelfError.message(error)
                if case ShelfError.tooMany = error { break }
            }
        }
        if current() { failedFollowPages = pending }
    }
}
