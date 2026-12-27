import Foundation

/// Each independent field has a causal clock. A deleted value is a
/// tombstone. An obsolete offline copy cannot resurrect it.
struct SyncChange: Codable, Equatable, Sendable {
    let value: SyncValue?
    let book: SyncBook?
    var clock: [String:Int]
    let author: String
    let modified: Date
    let initial: Bool

    var label: String { value?.label ?? "删除或恢复默认" }

    func includes(_ other: SyncChange) -> Bool {
        other.clock.allSatisfy { clock[$0.key,default: 0] >= $0.value }
    }

    /// For an absent book, prefer the chosen reading position's exact
    /// edition. Without history, use the latest surviving field. Several
    /// fields can be captured in one operation, so break ties consistently.
    fileprivate func preferredReference(over other: SyncChange) -> Bool {
        if case .reading = value { return true }
        if case .reading = other.value { return false }
        if preferred(over: other) { return true }
        if other.preferred(over: self) { return false }
        guard let book, let prior = other.book else { return book != nil }
        if book.media != prior.media { return (book.media ?? "") > (prior.media ?? "") }
        if book.count != prior.count { return book.count > prior.count }
        return (book.title ?? "") > (prior.title ?? "")
    }

    func preferred(over other: SyncChange) -> Bool {
        if initial != other.initial { return !initial }
        if modified != other.modified { return modified > other.modified }
        return author > other.author
    }
}

struct SyncDocument: Codable, Sendable {
    let version: Int
    let profile: String
    let writer: String
    let records: [SyncField:SyncChange]
}

struct SyncConflict: Identifiable, Codable, Sendable {
    let id: UUID
    let field: SyncField
    let kept, alternative: SyncChange
    var title: String { kept.book?.title ?? alternative.book?.title ?? field.title }
    var versionsDiffer: Bool {
        guard let first = kept.book, let other = alternative.book else { return false }
        return first.count != other.count || (first.media != nil && other.media != nil && first.media != other.media)
    }
}

struct SyncReplica: Codable, Sendable {
    let profile: String
    let device: String
    private var records = [SyncField:SyncChange]()
    private var baseline = [SyncField:SyncValue]()
    private var established = false
    // Opting into history later must seed existing data at its original
    // time, independently of bookmarks already synchronized.
    private var historyEstablished: Bool?
    private(set) var conflicts = [SyncConflict]()

    init(profile: Profile, device: UUID = UUID()) {
        self.profile = profile.key
        self.device = device.uuidString
    }

    func document(history: Bool) -> SyncDocument {
        let output = history ? records : records.filter { !$0.key.history }
        return SyncDocument(version: 1, profile: profile, writer: device, records: output)
    }

    /// Capture edits relative to the applied state. Record each bookmark
    /// and list membership separately, never the entire collection at once.
    @discardableResult mutating func capture(_ shelf: Library, history: Bool, now: Date = .now) -> Bool {
        let data = SyncProjection(shelf,history: history)
        var changed = false
        let sentHistory = historyEstablished ?? records.keys.contains(where: \.history)
        let fields = Set(data.values.keys).union(baseline.keys)
        // Two independent removals may leave sparse or tied ranks. Only
        // compact them on a real edit of that list, never on a passive sync.
        var edited = Set<UUID>()
        var listsReordered = false
        for field in fields {
            switch field {
            case .member(let id,_) where data.values[field] != baseline[field]: edited.insert(id)
            case .listPosition where data.values[field] != baseline[field]: listsReordered = true
            default: break
            }
        }
        for key in fields where history || !key.history {
            let next = data.values[key]
            guard next != records[key]?.value else { continue }
            if next == baseline[key] {
                switch key {
                case .member(let id,_) where edited.contains(id): break
                case .listPosition where listsReordered: break
                default: continue
                }
            }
            if case .reading(let fresh) = next, case .reading(let old) = baseline[key],
               fresh.samePosition(as: old) { continue }
            let book = key.code.flatMap { data.references[$0] } ?? records[key]?.book
            if let code = key.code, code.hasPrefix("copy-"), data.index[code] == nil { continue }
            let initial = key.history ? !sentHistory : !established
            var date = now
            if case .reading(let place) = next { date = place.date }
            else if initial { date = .distantPast }
            put(key,next,book: book,now: date,initial: initial)
            changed = true
        }
        finish(data,history: history)
        return changed
    }

    private mutating func finish(_ data: SyncProjection, history: Bool) {
        if history { baseline = data.values; historyEstablished = true }
        else { baseline = baseline.filter { $0.key.history }.merging(data.values) { _,new in new } }
        established = true
    }

    private mutating func put(_ field: SyncField, _ value: SyncValue?, book: SyncBook?, now: Date, initial: Bool) {
        var clock = records[field]?.clock ?? [:]
        clock[device,default: 0] += 1
        records[field] = SyncChange(value: value,book: book,clock: clock,author: device,modified: now,initial: initial)
        conflicts.removeAll { $0.field == field }
    }

    private mutating func remember(_ field: SyncField, kept: SyncChange, other: SyncChange) {
        guard kept.value != other.value else { return }
        conflicts.removeAll { $0.field == field }
        conflicts.insert(SyncConflict(id: UUID(),field: field,kept: kept,alternative: other),at: 0)
    }

    mutating func merge(_ incoming: SyncDocument, history: Bool) throws {
        guard incoming.version == 1, incoming.profile == profile, UUID(uuidString: incoming.writer) != nil,
              incoming.records.count <= 250_000 else { throw ShelfError.syncMismatch }
        for (field,remote) in incoming.records where history || !field.history {
            guard remote.book?.code == field.code, !remote.clock.isEmpty, remote.clock.count <= 128,
                  remote.clock[remote.author] != nil, remote.clock.allSatisfy({ UUID(uuidString:$0.key) != nil &&
                      $0.value > 0 && $0.value < Int.max/2 }) else { throw ShelfError.syncMismatch }
        }
        for (field,remote) in incoming.records where history || !field.history {
            guard let local = records[field] else { records[field] = remote; continue }
            if local.includes(remote) { continue }
            if remote.includes(local) {
                records[field] = remote
                conflicts.removeAll { $0.field == field }
            } else {
                let takeRemote: Bool
                if case .member = field, (remote.value == nil) != (local.value == nil) {
                    // Removing an earlier title also changes every later
                    // position. Never let this incidental reorder undo an
                    // offline removal. A deliberate re-add after seeing it
                    // has a later clock and takes the causal branch above.
                    takeRemote = remote.value == nil
                } else { takeRemote = remote.preferred(over: local) }
                var winner = takeRemote ? remote : local
                let other = takeRemote ? local : remote
                winner.clock.merge(other.clock,uniquingKeysWith: max)
                remember(field,kept: winner,other: other)
                records[field] = winner
            }
        }
    }

    /// A restore is not a new reading action. Keep the existing causal
    /// history and make differences available for individual resolution.
    mutating func rebase(_ library: Library, history: Bool) {
        let data = SyncProjection(library,history: history)
        for (field,value) in data.values {
            let book = field.code.flatMap { data.references[$0] }
            if let retained = records[field] {
                if retained.value != value {
                    let prior = SyncChange(value: value,book: book,clock: [:],author: device,
                                           modified: .distantPast,initial: true)
                    remember(field,kept: retained,other: prior)
                }
            } else { put(field,value,book: book,now: .distantPast,initial: true) }
        }
        finish(data,history: history)
    }

    func pendingChoices(history: Bool) -> [SyncConflict] {
        history ? conflicts : conflicts.filter { !$0.field.history }
    }

    mutating func resolve(_ id: UUID, alternative: Bool, history: Bool, now: Date = .now) {
        guard let item = conflicts.first(where: { $0.id == id }), history || !item.field.history else { return }
        let choice = alternative ? item.alternative : item.kept
        put(item.field,choice.value,book: choice.book,now: now,initial: false)
    }

    /// A new installation can receive one title with several media
    /// revisions. Resolve the catalog reference once before applying any
    /// bookmarks or settings. Never replace a local version during sync.
    private func resolvedIndex(_ original: [String:Card], shelf: Library, history: Bool) -> [String:Card] {
        var choices = [String:SyncChange]()
        for (field,change) in records where history || !field.history {
            guard let book = change.book, change.value != nil, book.title != nil,
                  original[book.code] == nil else { continue }
            if let previous = choices[book.code], !change.preferredReference(over: previous) { continue }
            choices[book.code] = change
        }
        var result = original
        for (key,change) in choices {
            if let card = change.book?.resolve(in: original, profile: profile) {
                result[key] = shelf[card.id]?.card ?? card
            }
        }
        return result
    }

    @discardableResult mutating func apply(to shelf: inout Library, history: Bool) -> Bool {
        let originalState = SyncProjection(shelf,history: history)
        let index = resolvedIndex(originalState.index,shelf:shelf,history:history)
        var lists = Dictionary(shelf.lists.map { ($0.id,$0) }, uniquingKeysWith: { first,_ in first })
        var listPositions = [UUID:Int]()
        var members = [UUID:[BookID:Int]]()
        var removals = [UUID:Set<BookID>]()
        var reviewVersions = false
        for (field,change) in records where history || !field.history {
            let value = change.value
            if case .preferences = field {
                if case .preferences(let options) = value { shelf.explore.options = options }
                else if value == nil { shelf.explore.options = ExplorePreferences() }
                continue
            }
            if case .listPosition(let id) = field {
                if case .number(let position) = value, position > 0 { listPositions[id] = position }
                continue
            }
            if case .list(let id) = field {
                if case .name(let name) = value, (1...48).contains(name.count) {
                    if lists[id] == nil { lists[id] = BookList(id: id,title: name) }
                    else { lists[id]?.title = name }
                } else if value == nil { lists[id] = nil }
                continue
            }
            guard let card = change.book?.resolve(in: index, profile: profile) else { continue }
            if case .reaction = field {
                if case .reaction(let reaction,let time,let tags,let language) = value {
                    let vote = time.map { Vote(card: card,time: $0,lessTagIDs: tags,language: language) }
                    shelf.explore.restoreVote(card.id.key,reaction: reaction,vote: vote)
                } else if value == nil { shelf.explore.undo(card.id.key) }
                continue
            }
            if case .member(let list,_) = field {
                if case .number(let position) = value, position > 0 {
                    members[list,default: [:]][card.id] = position
                } else { removals[list,default: []].insert(card.id) }
            }
            if value == nil, shelf[card.id] == nil { continue }
            let existing = shelf[card.id]
            if existing == nil, let graph = shelf.versionGraph,
               graph.needsReview(card.id) || graph.works[card.id.key] != nil {
                reviewVersions = true
            }
            var entry = existing ?? Entry(card: card)
            switch field {
            case .reading:
                if case .reading(let place) = value { place.apply(to: &entry) }
                else if value == nil {
                    let pinned = entry.pinnedAt, hidden = entry.hiddenFromContinue
                    entry.resetReading(clearHistory: true)
                    entry.pinnedAt = pinned
                    entry.hiddenFromContinue = hidden
                }
            case .bookmark(_,let page):
                guard (1...card.pageCount).contains(page) else { continue }
                if value == .present { entry.bookmarks.insert(page) }
                else if value == nil { entry.bookmarks.remove(page) }
            case .preset:
                if case .preset(let settings) = value { entry.preset = settings }
                else if value == nil { entry.preset = nil }
            case .grouping:
                if case .number(let position) = value, (1...card.pageCount).contains(position) { entry.groupFrom = position }
                else if value == nil { entry.groupFrom = nil }
            case .later:
                if case .date(let date) = value { entry.laterAt = date }
                else if value == nil { entry.laterAt = nil }
            case .pinned:
                if case .date(let date) = value { entry.pinnedAt = date }
                else if value == nil { entry.pinnedAt = nil }
            case .hidden: entry.hiddenFromContinue = value == .present ? true : nil
            default: break
            }
            shelf[card.id] = entry
        }
        // A newly received site card can disprove a local file's claimed
        // volume. Review once at the end of the batch, never per bookmark.
        if reviewVersions { shelf.indexVersions() }
        for (id,var list) in lists {
            let rank = members[id] ?? [:]
            let removed = removals[id] ?? []
            let eligible = Set(list.items).union(rank.keys).subtracting(removed)
            let order = Dictionary(list.items.enumerated().map { ($0.element,$0.offset+1) },uniquingKeysWith: min)
            list.items = eligible.sorted {
                let x = rank[$0] ?? order[$0] ?? Int.max, y = rank[$1] ?? order[$1] ?? Int.max
                return x == y ? $0.key < $1.key : x < y
            }
            lists[id] = list
        }
        let original = Dictionary(shelf.lists.enumerated().map { ($0.element.id,$0.offset+1) },uniquingKeysWith: min)
        shelf.lists = lists.values.sorted {
            let x = listPositions[$0.id] ?? original[$0.id] ?? Int.max
            let y = listPositions[$1.id] ?? original[$1.id] ?? Int.max
            return x == y ? $0.id.uuidString < $1.id.uuidString : x < y
        }
        let updated = SyncProjection(shelf,history: history)
        finish(updated,history: history)
        return originalState.values != updated.values
    }
}

/// Result of reconciling one immutable shelf snapshot. No file or UI is
/// updated until its owner has checked that the snapshot is still current.
struct SyncUpdate: Sendable {
    let replica: SyncReplica
    let shelf: Library?
    let outgoing: SyncDocument?
}

extension SyncReplica {
    @concurrent func capturing(_ shelf: Library, history: Bool) async throws -> SyncReplica {
        try Task.checkCancellation()
        var result = self
        result.capture(shelf,history: history)
        return result
    }

    @concurrent func reconciled(with packets: [SyncDocument], shelf: Library, history: Bool,
                                recapture: Bool, review: Bool, resolution: (UUID,Bool)?) async throws -> SyncUpdate {
        try Task.checkCancellation()
        var result = self
        if recapture && !review { result.capture(shelf,history: history) }
        for packet in packets {
            try Task.checkCancellation()
            try result.merge(packet,history: history)
        }
        if review { result.rebase(shelf,history: history) }
        if let (id,useOther) = resolution { result.resolve(id,alternative: useOther,history: history) }
        try Task.checkCancellation()
        var next = shelf
        let changed = result.apply(to: &next,history: history)
        let outgoing = result.document(history: history)
        let recorded = packets.contains { $0.writer == outgoing.writer && $0.records == outgoing.records }
        return SyncUpdate(replica: result, shelf: changed ? next : nil, outgoing: recorded ? nil : outgoing)
    }
}

