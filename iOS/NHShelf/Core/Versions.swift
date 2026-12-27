import Foundation

/// A work can have multiple published editions. Each BookID still addresses
/// exactly one site item, imported copy or mount. No operations fan out.
struct VersionGraph: Codable, Equatable, Sendable {
    private(set) var works = [String: String]()
    private(set) var members = [String: [BookID]]()
    private var detached = Set<String>()
    private var pairs = [Alignment]()
    // Only a deliberate link or page alignment overrides contradictory
    // volume labels. Do not extend that consent to inferred neighbors.
    private var confirmed: [Set<BookID>]?
    // Keep only conflicted references. A later catalog change can resolve
    // one without searching the entire library on each new site card.
    fileprivate var disputedSites: Set<BookID>?

    func needsReview(_ id: BookID) -> Bool { disputedSites?.contains(id) == true }

    private mutating func confirm(_ a: BookID, _ b: BookID) {
        var group: Set<BookID> = [a,b]
        var other = [Set<BookID>]()
        for prior in confirmed ?? [] {
            if prior.contains(a) || prior.contains(b) { group.formUnion(prior) }
            else { other.append(prior) }
        }
        confirmed = other + [group]
    }

    fileprivate func isConfirmed(_ a: BookID, _ b: BookID) -> Bool {
        confirmed?.contains(where: { $0.contains(a) && $0.contains(b) }) == true
    }

    fileprivate func eligible(_ id: BookID) -> Bool { !detached.contains(id.key) }

    /// Metadata for a referenced site ID may arrive after a local import.
    /// Re-evaluate only contradictory groups. Preserve explicit links.
    fileprivate mutating func recheck(_ compatible: ([BookID]) -> Bool) {
        for (key,ids) in members where !compatible(ids) {
            let choices = (confirmed ?? []).filter { !$0.isEmpty && $0.allSatisfy { works[$0.key] == key } }
            if choices.count == 1, choices[0].count == ids.count { continue }
            for id in ids { works[id.key] = nil }
            members[key] = nil
            for (i,group) in choices.enumerated() {
                let token = i == 0 ? key : UUID().uuidString
                members[token] = ids.filter { group.contains($0) }
                for id in group { works[id.key] = token }
            }
        }
    }

    struct Alignment: Codable, Equatable, Sendable {
        let from, to: BookID
        let page, target, count, targetCount: Int
        let revision, targetRevision: String?
    }

    var empty: Bool { works.isEmpty && detached.isEmpty && pairs.isEmpty && disputedSites == nil }

    func sources(for id: BookID) -> [BookID] {
        guard let token = works[id.key] else { return [] }
        return (members[token] ?? []).filter { $0 != id }
    }
    func related(_ a: BookID, _ b: BookID) -> Bool {
        a == b || (works[a.key] != nil && works[a.key] == works[b.key])
    }

    mutating func join(_ a: BookID, _ b: BookID, automatic: Bool = false) {
        guard !related(a,b) else { return }
        if automatic && (detached.contains(a.key) || detached.contains(b.key)) { return }
        let left = works[a.key], right = works[b.key]
        // Adding another copy need only touch the new member. If two
        // components meet, move the smaller one exactly once.
        if let left, let right {
            let keepLeft = (members[left]?.count ?? 0) >= (members[right]?.count ?? 0)
            let (keep, drop) = keepLeft ? (left,right) : (right,left)
            let moving = members.removeValue(forKey: drop) ?? [keepLeft ? b : a]
            members[keep,default:[]].append(contentsOf: moving)
            for id in moving { works[id.key] = keep }
        } else if let token = left ?? right {
            let added = left == nil ? a : b
            members[token,default:[]].append(added)
            works[added.key] = token
        } else {
            let token = UUID().uuidString
            members[token] = [a,b]
            works[a.key] = token
            works[b.key] = token
        }
        if !automatic {
            detached.remove(a.key)
            detached.remove(b.key)
            confirm(a,b)
        }
    }

    mutating func split(_ id: BookID, remember: Bool = true) {
        guard let token = works.removeValue(forKey: id.key) else { return }
        let rest = (members[token] ?? []).filter { $0 != id }
        if rest.count < 2 {
            for item in rest { works[item.key] = nil }
            members[token] = nil
        } else { members[token] = rest }
        pairs.removeAll { $0.from == id || $0.to == id }
        if let confirmed {
            let retain = confirmed.map { $0.subtracting([id]) }.filter { $0.count > 1 }
            self.confirmed = retain.isEmpty ? nil : retain
        }
        if remember { detached.insert(id.key) }
    }

    mutating func align(_ page: Int, from a: Card, with target: Int, in b: Card) {
        guard related(a.id,b.id), page > 0, page <= a.pageCount, target > 0, target <= b.pageCount else { return }
        pairs.removeAll {
            ($0.from == a.id && $0.to == b.id && ($0.page == page || $0.target == target)) ||
            ($0.from == b.id && $0.to == a.id && ($0.page == target || $0.target == page))
        }
        confirm(a.id,b.id)
        pairs.append(Alignment(from: a.id, to: b.id, page: page, target: target, count: a.pageCount,
                               targetCount: b.pageCount, revision: a.sourceRevision, targetRevision: b.sourceRevision))
    }

    func page(_ page: Int, from a: Card, to b: Card) -> Int? {
        guard page > 0, page <= a.pageCount, related(a.id, b.id),
              isConfirmed(a.id,b.id) || !EditionIndex.differentParts(a,b) else { return nil }
        for pair in pairs.reversed() {
            if pair.from == a.id && pair.to == b.id && pair.page == page && pair.count == a.pageCount &&
                pair.targetCount == b.pageCount && pair.revision == a.sourceRevision && pair.targetRevision == b.sourceRevision {
                return pair.target
            }
            if pair.to == a.id && pair.from == b.id && pair.target == page && pair.targetCount == a.pageCount &&
                pair.count == b.pageCount && pair.revision == b.sourceRevision && pair.targetRevision == a.sourceRevision {
                return pair.page
            }
        }
        guard a.pageCount == b.pageCount, let key = a.contentKey, !key.isEmpty, key == b.contentKey else { return nil }
        return page
    }

    /// The old recommendation edition heuristic is only a suggestion here.
    /// An ID inferred from a filename also needs confirmation.
    static func mightMatch(_ a: Card, _ b: Card) -> Bool {
        guard a.id != b.id, !EditionIndex.differentParts(a, b) else { return false }
        if let id = a.galleryNumber, id == b.galleryNumber { return true }
        if EditionIndex([a]).contains(b) { return true }
        guard let artist = a.author, artist.localizedCaseInsensitiveCompare(b.author ?? "") == .orderedSame else { return false }
        let names = [a.title, a.original].compactMap { $0?.lowercased() }.filter { $0.count > 1 }
        return [b.title,b.original].compactMap { $0?.lowercased() }.contains { names.contains($0) }
    }
}

extension Card {
    var sourceRevision: String? { mountedSource?.revision ?? contentKey ?? mediaID }
    var versionSummary: String {
        let credit = scanlator ?? tags.first { $0.type == "group" }?.name
        let language = languageLabels.joined(separator: "、")
        let source = id.isImport ? "已导入" : id.folder != nil ? "挂载" : id.remote.map { "#\($0)" } ?? "演示"
        return [language, credit, source, pageLabel, definition].compactMap { $0 }.filter { !$0.isEmpty }.joined(separator: " · ")
    }
}

extension Library {
    var versions: VersionGraph {
        get { versionGraph ?? VersionGraph() }
        set { versionGraph = newValue.empty ? nil : newValue }
    }

    /// Run at load, import, mount and refresh boundaries. Never while typing.
    mutating func indexVersions() {
        var graph = versions
        let catalog = entries
        var parts = [BookID:String]()
        func part(_ id: BookID) -> String? {
            if let known = parts[id] { return known.isEmpty ? nil : known }
            let volume = catalog[id.key].flatMap { EditionIndex.part(of:$0.card) }
            parts[id] = volume ?? ""
            return volume
        }
        func compatible(_ ids: [BookID]) -> Bool {
            var known: String?
            for id in ids {
                guard let value = part(id) else { continue }
                if let known, known != value { return false }
                known = value
            }
            return true
        }
        var groups = [String:[BookID]]()
        var references = [BookID:[BookID]]()
        for item in catalog.values where item.sourceMissing != true {
            let card = item.card
            guard graph.eligible(card.id) else { continue }
            if let digest = card.contentKey, !digest.isEmpty { groups["files/"+digest,default:[]].append(card.id) }
            if let media = card.mediaID, !media.isEmpty, media != "0" { groups["media/"+media,default:[]].append(card.id) }
            if let id = card.sourceGalleryID, id > 0 {
                references[.site(id),default:[]].append(card.id)
            }
        }
        var ambiguous = Set<BookID>()
        var disputed = Set<BookID>()
        for (site,copies) in references where graph.eligible(site) {
            if let volume = part(site) {
                let matching = copies.filter { (part($0) ?? volume) == volume }
                if matching.count != copies.count { disputed.insert(site) }
                groups["gallery/"+site.key] = [site] + matching
            } else if compatible(copies) {
                groups["gallery/"+site.key] = [site] + copies
            } else {
                ambiguous.insert(site)
                disputed.insert(site)
            }
        }
        graph.disputedSites = disputed.isEmpty ? nil : disputed
        graph.recheck { ids in
            !ids.contains(where: ambiguous.contains) && compatible(ids)
        }
        // Prefer equal file contents, then explicit catalog references,
        // then media identifiers. Check whole components to prevent an
        // unnumbered intermediary from joining two numbered volumes.
        for key in groups.keys.filter({ (groups[$0]?.count ?? 0) > 1 }).sorted() {
            guard let ids = groups[key], let anchor = ids.first else { continue }
            if let token = graph.works[anchor.key],
               ids.dropFirst().allSatisfy({ graph.works[$0.key] == token }) { continue }
            let works = Set(ids.compactMap { graph.works[$0.key] })
            let connected = works.flatMap { graph.members[$0] ?? [] }
            guard compatible(ids + connected) else { continue }
            for id in ids.dropFirst() { graph.join(anchor,id,automatic: true) }
        }
        versions = graph
    }

    /// A guest or a private preview can open a site detail that isn't on
    /// the shelf. Check its title against this one component without saving
    /// the preview or scanning any unrelated entries.
    func alternatives(for source: Card) -> [Card] {
        guard let graph = versionGraph else { return [] }
        let sources = graph.sources(for: source.id)
        guard !sources.isEmpty else { return [] }
        let current = self[source.id]?.card
        let changed = current?.title != source.title || current?.volume != source.volume
        let contradiction = changed && sources.contains { id in
            self[id].map { EditionIndex.differentParts(source,$0.card) } == true
        }
        let language = versionLanguage
        return sources.compactMap { id -> Card? in
            guard let item = self[id], item.sourceMissing != true,
                  !contradiction || graph.isConfirmed(source.id,id) else { return nil }
            return item.card
        }.sorted {
            if let language {
                let a = $0.languageLabels.contains(language), b = $1.languageLabels.contains(language)
                if a != b { return a }
            }
            return Card.titleAscending($0, $1)
        }
    }

    func folded(_ items: [Entry]) -> [Entry] {
        guard let graph = versionGraph else { return items }
        var output = [Entry](), indices = [String: Int]()
        for item in items {
            guard let key = graph.works[item.card.id.key] else { output.append(item); continue }
            if let i = indices[key] {
                if let language = versionLanguage, item.card.languageLabels.contains(language),
                   !output[i].card.languageLabels.contains(language) { output[i] = item }
            } else {
                indices[key] = output.count
                output.append(item)
            }
        }
        return output
    }

    @concurrent func versionSuggestions(for card: Card, extra: [Card]) async -> [Card] {
        var rows = [Card](), seen = Set<BookID>()
        for other in extra + entries.values.compactMap({ $0.sourceMissing == true ? nil : $0.card }) {
            guard !Task.isCancelled else { return [] }
            guard seen.insert(other.id).inserted, !versions.related(card.id, other.id),
                  VersionGraph.mightMatch(card, other) else { continue }
            rows.append(other)
            if rows.count == 20 { break }
        }
        return rows.sorted(by: Card.titleAscending)
    }
}
