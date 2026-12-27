import Foundation

struct FileLabels: Hashable, Codable, Sendable {
    var title: String?
    var artist: String?
    var originalTitle: String
    var originalArtists: [Tag]

    func applying(to book: Card) -> Card {
        var card = book
        card.title = title ?? originalTitle
        card.tags.removeAll { $0.type == "artist" }
        if let artist, let integer = Int(("artist/" + artist.lowercased()).cacheID.prefix(13), radix: 16) {
            card.tags.insert(Tag(id: -integer - 1, type: "artist", name: artist), at: 0)
        } else { card.tags.insert(contentsOf: originalArtists, at: 0) }
        card.tagIDs = card.tags.map(\.id)
        return card
    }
}

extension Entry {
    var unedited: Card {
        guard var labels = fileLabels else { return card }
        labels.title = nil
        labels.artist = nil
        return labels.applying(to: card)
    }

    mutating func refreshLabels(from fresh: Card) {
        if var labels = fileLabels {
            labels.originalTitle = fresh.title
            labels.originalArtists = fresh.tags.filter { $0.type == "artist" }
            fileLabels = labels
            card = labels.applying(to: fresh)
        } else { card = fresh }
    }

    var hasEdits: Bool {
        favorite || page > 0 || !bookmarks.isEmpty || laterAt != nil || preset != nil || coverPage != nil ||
        groupFrom != nil || readingSeconds != nil || fileLabels != nil || terms != nil || completions > 0
    }
}

struct FileMatches: Sendable {
    var names, copies, possible: [[Card]]
    var missing: [Card]
    var empty: Bool { names.isEmpty && copies.isEmpty && possible.isEmpty && missing.isEmpty }
}

extension Library {
    var fileMatches: FileMatches {
        let local = entries.values.filter { $0.card.id.onDeviceOnly || $0.downloaded }
        let files = local.filter { $0.sourceMissing != true }.map(\.card)
        func groups(_ key: (Card) -> String?) -> [[Card]] {
            var output = [String: [Card]]()
            for file in files {
                if let token = key(file), !token.isEmpty { output[token, default: []].append(file) }
            }
            return output.values.filter { $0.count > 1 }.map { $0.sorted(by: Card.titleAscending) }
                .sorted { Card.titleAscending($0[0], $1[0]) }
        }
        return FileMatches(names: groups { $0.title.lowercased() },
                           copies: groups(\.contentKey), possible: groups(\.archiveKey),
                           missing: local.filter { $0.sourceMissing == true }.map(\.card).sorted(by: Card.titleAscending))
    }

    mutating func setFileLabels(_ id: BookID, title: String?, artist: String?) {
        guard id.onDeviceOnly, var entry = self[id] else { return }
        let base = entry.unedited
        let names = FileLabels(title: title, artist: artist, originalTitle: base.title,
                               originalArtists: base.tags.filter { $0.type == "artist" })
        entry.fileLabels = title == nil && artist == nil ? nil : names
        entry.card = names.applying(to: base)
        self[id] = entry
    }

    func referenced(_ id: BookID) -> Bool {
        lists.contains { $0.items.contains(id) } || versions.works[id.key] != nil || folderCovers?[id.folder ?? ""] == id ||
            explore.feedback[id.key] != nil || explore.seed?.id == id
    }

    /// Reuse a saved identity only if a user explicitly picked an untouched
    /// replacement. Never combine two independent sets of progress.
    @discardableResult mutating func reconnect(_ old: BookID, to new: BookID) -> Bool {
        guard old.folder != nil, old.folder == new.folder, old != new,
              var history = self[old], history.sourceMissing == true,
              let candidate = self[new], candidate.sourceMissing != true,
              !candidate.hasEdits, !referenced(new),
              var source = candidate.card.mountedSource, source.kind == history.card.mountedSource?.kind,
              case .mounted(_, let item) = old,
              candidate.card.pageCount >= max(history.page, history.bookmarks.max() ?? 0) else { return false }
        source.stableItem = item
        history.refreshLabels(from: candidate.card.remounted(source))
        history.sourceMissing = nil
        history.coverPage = nil
        history.continuationImage = nil
        history.clampProgress()
        self[old] = history
        self[new] = nil
        return true
    }
}

extension Card {
    func remounted(_ source: MountedSource) -> Card {
        var copy = self
        copy.id = source.id
        copy.cover = .mounted(source, 1)
        return copy
    }
}

/// Match a moved file by unique provider identity. Avoid any automatic
/// reassignment by filename, display title or file size.
extension FolderIndex {
    func restoringIdentities(_ existing: [String: Entry]) -> FolderIndex {
        let previous = existing.values.filter { $0.card.id.folder == folder.id }.map(\.card)
        guard !previous.isEmpty else { return self }
        let oldByIdentity = Dictionary(grouping: previous.filter { $0.fileIdentity != nil }, by: \.fileIdentity)
        let newByIdentity = Dictionary(grouping: cards.filter { $0.fileIdentity != nil }, by: \.fileIdentity)
        let byPath = Dictionary(grouping: previous, by: { $0.mountedSource?.path })
        let usedPaths = Set(cards.compactMap { $0.mountedSource?.path })
        var reserved = Set<BookID>()
        var results = cards
        for i in cards.indices {
            guard var mount = cards[i].mountedSource else { continue }
            let physical = cards[i].fileIdentity
            var match: Card?
            if physical != nil, let prior = oldByIdentity[physical], prior.count == 1,
               newByIdentity[physical]?.count == 1, let old = prior.first, old.mountedSource?.kind == mount.kind,
               let path = old.mountedSource?.path, path == mount.path || !usedPaths.contains(path) {
                match = old
            } else if let same = byPath[mount.path], same.count == 1, same[0].mountedSource?.kind == mount.kind {
                match = same[0]
            }
            if let match, case .mounted(_, let item) = match.id, !reserved.contains(match.id) {
                mount.stableItem = nil
                if mount.id != match.id { mount.stableItem = item }
            } else if existing[mount.id.key] != nil || reserved.contains(mount.id) {
                mount.stableItem = UUID().uuidString.cacheID
            }
            reserved.insert(mount.id)
            results[i] = cards[i].remounted(mount)
        }
        return FolderIndex(folder: folder, cards: results)
    }
}
