import Foundation

struct ExploreVisit: Identifiable, Codable, Equatable, Sendable {
    let id: UUID
    let card: Card
    let mode: ExploreMode
    let seed: BookID?
    let batch: Int
    let index: Int
    let time: Date
}

struct Vote: Codable, Equatable, Sendable {
    var card: Card
    var time: Date
    // Existing "less like this" votes have no scope. An empty set omits
    // just this work. Otherwise only traits chosen by the reader can count.
    var lessTagIDs: Set<Int>?
    var language: String?

    var selectedTraits: [Tag] {
        guard let lessTagIDs else { return [] }
        return card.tags.filter { lessTagIDs.contains($0.id) }
    }
    var lessDescription: String {
        if let language { return "降低\(language)作品权重" }
        guard lessTagIDs != nil else { return "相似作品" }
        let titles = selectedTraits.map(\.localized)
        return titles.isEmpty ? "仅此作品" : titles.joined(separator: "、")
    }
}

/// Persist the current and previous batch separately for each source.
/// The original deck/previous/feedback keys still decode 1.0 and 1.1.
struct Exploration: Codable, Equatable, Sendable {
    private struct Saved: Codable, Equatable, Sendable {
        var deck: Deck
        var previous: Deck?
        var seed: Card?
        var round: Int?
    }
    var deck = Deck()
    var previous: Deck?
    var feedback: [String: Reaction] = [:]
    private var selected: ExploreMode?
    private var saved: [String: Saved]?
    private var configuration: ExplorePreferences?
    private var reactions: [String: Vote]?
    private var exposures: [String: Int]?
    private var issuedRound: Int?
    private(set) var seed: Card?

    var mode: ExploreMode { selected ?? .daily }
    // Advancing through the in-memory reserve is not a source-page request.
    var round: Int { issuedRound ?? max(deck.batch, previous?.batch ?? 0) }
    var reviewing: Bool { (previous?.batch ?? 0) > deck.batch }
    var options: ExplorePreferences {
        get { configuration ?? ExplorePreferences() }
        set { configuration = newValue }
    }
    var lastSeed: Card? { mode == .similar ? seed : saved?[ExploreMode.similar.rawValue]?.seed }
    var votes: [String: Vote] { reactions ?? [:] }
    var hasHistory: Bool { exposures?.isEmpty == false }

    static func localDay(_ date: Date, zone: TimeZone = .current) -> Int {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        return calendar.ordinality(of: .day, in: .era, for: date) ?? 0
    }

    mutating func select(_ target: ExploreMode, seed choice: Card? = nil) {
        if target != mode {
            let state = Saved(deck: deck, previous: previous, seed: seed, round: issuedRound)
            if saved == nil { saved = [:] }
            let key = mode.rawValue
            saved?[key] = state
            let other = saved?.removeValue(forKey: target.rawValue)
            selected = target
            deck = other?.deck ?? Deck()
            previous = other?.previous
            seed = other?.seed
            issuedRound = other?.round
        }
        if target == .similar, let choice {
            if choice.id != seed?.id {
                deck = Deck()
                previous = nil
                issuedRound = nil
            }
            if seed?.id != choice.id || (seed?.tags.count ?? 0) <= choice.tags.count { seed = choice }
        }
    }

    mutating func publish(_ selections: [RecommendationChoice], day: Int, round: Int) {
        guard !selections.isEmpty else { return }
        if !deck.cards.isEmpty && !reviewing { previous = deck }
        let notes = Dictionary(selections.map { ($0.card.id.key, $0.reasons) }, uniquingKeysWith: { a, _ in a })
        deck = Deck(cards: selections.map(\.card), batch: max(deck.batch, previous?.batch ?? 0) + 1,
                    furthest: -1, issuedDay: day, reasons: notes)
        issuedRound = round
    }

    mutating func recordAttempt(_ next: Int) { issuedRound = max(next, round) }

    mutating func swapDecks() {
        guard let previous else { return }
        self.previous = deck.cards.isEmpty ? nil : deck
        deck = previous
    }

    func hasDisplayed(_ id: BookID, day: Int) -> Bool {
        exposures?[id.key] == day && deck.index <= (deck.furthest ?? -1)
    }

    /// Called by the visible card, never by generation or cover prefetch.
    @discardableResult mutating func displayed(_ id: BookID, day: Int) -> Bool {
        guard deck.current?.id == id else { return false }
        guard !hasDisplayed(id,day:day) else { return false }
        if exposures == nil { exposures = [:] }
        exposures?[id.key] = day
        deck.furthest = max(deck.index, deck.furthest ?? -1)
        return true
    }

    func omitted(on day: Int, newBatch: Bool, reserveOtherModes: Bool) -> Set<String> {
        var keys = Set(feedback.keys)
        for (key, date) in exposures ?? [:] where day - date < 14 { keys.insert(key) }
        func reserve(_ batch: Deck) {
            if let date = batch.issuedDay, day - date >= 14 { return }
            keys.formUnion(batch.cards.map(\.id.key))
        }
        if newBatch, mode != .daily || deck.issuedDay == day {
            reserve(deck)
        }
        if let previous, mode != .daily || previous.issuedDay == day { reserve(previous) }
        if reserveOtherModes, let saved {
            for (name, state) in saved where name != ExploreMode.daily.rawValue || state.deck.issuedDay == day {
                reserve(state.deck)
            }
        }
        return keys
    }

    func yesterday(_ day: Int) -> Set<BookID> {
        guard mode == .daily else { return [] }
        return Set([deck, previous].compactMap { $0 }.filter { $0.issuedDay == day - 1 }.flatMap { $0.cards.map(\.id) })
    }

    mutating func prune(day: Int) {
        exposures = exposures?.filter { day - $0.value < 14 }
    }

    mutating func clearExposures() { exposures = nil }

    mutating func resetFeedback() {
        feedback.removeAll()
        reactions = nil
    }

    mutating func restoreVote(_ key: String, reaction: Reaction?, vote: Vote?) {
        feedback[key] = reaction
        if vote != nil && reactions == nil { reactions = [:] }
        reactions?[key] = vote
    }

    mutating func restorePosition(_ visit: ExploreVisit) -> Bool {
        var copy = self
        copy.select(visit.mode)
        guard visit.seed == copy.seed?.id else { return false }
        if copy.deck.batch != visit.batch && copy.previous?.batch == visit.batch { copy.swapDecks() }
        guard copy.deck.batch == visit.batch,
              let index = copy.deck.cards.firstIndex(where: { $0.id == visit.card.id }) else { return false }
        copy.deck.index = index
        self = copy
        return true
    }

    mutating func undo(_ key: String) {
        feedback[key] = nil
        reactions?[key] = nil
    }

    mutating func forget(_ id: BookID) {
        deck.remove(id)
        previous?.remove(id)
        if previous?.cards.isEmpty == true { previous = nil }
        for key in saved?.keys.map({ $0 }) ?? [] {
            saved?[key]?.deck.remove(id)
            saved?[key]?.previous?.remove(id)
            if saved?[key]?.previous?.cards.isEmpty == true { saved?[key]?.previous = nil }
        }
    }

    mutating func removeSource(_ id: BookID) {
        guard id.onDeviceOnly else { return }
        forget(id)
        if seed?.id == id {
            seed = nil
            deck = Deck()
            previous = nil
            issuedRound = nil
        }
        let similar = ExploreMode.similar.rawValue
        if saved?[similar]?.seed?.id == id { saved?[similar] = nil }
        undo(id.key)
        exposures?[id.key] = nil
    }

    @discardableResult mutating func react(_ reaction: Reaction, lessTagIDs: Set<Int>? = nil, language: String? = nil, now: Date = Date()) -> Reaction? {
        guard let card = deck.current else { return nil }
        if reaction == .like && feedback[card.id.key] == .like {
            undo(card.id.key)
            return nil
        }
        if reactions == nil { reactions = [:] }
        let selected = reaction == .skip ? lessTagIDs?.intersection(card.feedbackTraits.map(\.id)) : nil
        let reduced = language.flatMap { reaction == .skip && card.languages.contains($0) ? $0 : nil }
        reactions?[card.id.key] = Vote(card: card, time: now, lessTagIDs: reduced != nil ? [] : selected, language: reduced)
        feedback[card.id.key] = reaction
        if reaction == .block { forget(card.id) }
        return reaction
    }

    func signals(at now: Date) -> [TasteSignal] {
        votes.values.sorted { a, b in
            if a.time == b.time { return a.card.id.key < b.card.id.key }
            return a.time > b.time
        }.compactMap { item in
            guard let value = feedback[item.card.id.key], value != .block, value != .seen, item.language == nil else { return nil }
            let strength = TasteSignal.decay(from: item.time, at: now, halfLife: 30)
            if value == .skip, item.lessTagIDs != nil {
                var traits = item.card
                traits.tags = item.selectedTraits
                guard !traits.tags.isEmpty else { return nil }
                traits.tagIDs = traits.tags.map(\.id)
                return TasteSignal(card: traits, strength: -strength, explicitTraits: true)
            }
            return TasteSignal(card: item.card, strength: value == .like ? strength : -strength)
        }
    }
}

/// Count a contiguous run of actually displayed pages. A jump starts a new
/// run, never infers intermediate pages and cannot refresh previous evidence.
struct ReadingEvidence: Codable, Hashable, Sendable {
    private var start = 0
    private var end = 0
    private(set) var progress = 0.0
    private(set) var time: Date?

    mutating func viewed(_ page: Int, through last: Int, count: Int, now: Date) {
        guard count >= 2, (1...count).contains(page) else { return }
        let upper = min(count, max(last, page))
        if start == 0 || page > end + 1 || upper < start - 1 {
            start = page
            end = upper
            return
        }
        guard page < start || upper > end else { return }
        start = min(start, page)
        end = max(end, upper)
        let share = Double(end - start + 1) / Double(count)
        guard share >= 0.25, share >= progress else { return }
        progress = min(1, share)
        time = now
    }

    func signal(_ card: Card, at now: Date) -> TasteSignal? {
        guard progress >= 0.25, let time else { return nil }
        return TasteSignal(card: card, strength: progress * TasteSignal.decay(from: time, at: now, halfLife: 14))
    }
}

struct ExploreSlot: Identifiable, Equatable, Sendable {
    let card: Card
    let position: Int
    var id: BookID { card.id }

    /// With preloading off, a drag can uncover just one adjacent book.
    static func visible(in slots: [Self], revealing position: Int) -> [Self] {
        slots.filter { $0.position == 0 || ($0.position == position && abs(position) == 1) }
    }

    /// Preserve an already mounted neighbour through the release. Look up
    /// its new slot so that a departing center moves to the correct side.
    static func departing(in slots: [Self], mounted: [Self], active: [Self]) -> [Self] {
        let existing = Set(mounted.map(\.id)).subtracting(active.map(\.id))
        return slots.filter { abs($0.position) == 1 && existing.contains($0.id) }
    }

    /// Keep recent departures alive through a burst of turns. A long fling
    /// never retains the whole deck, even if the release timer keeps resetting.
    static func trailing(old: [Self], retained: [Self], active: [Self]) -> [Self] {
        var seen = Set(active.map(\.id))
        return Array((old + retained).filter { seen.insert($0.id).inserted }.prefix(4))
    }
}

extension Exploration {
    func coverSlots(upcoming: [Card]) -> [ExploreSlot] {
        guard let current = deck.current else { return [] }
        var slots = [ExploreSlot(card: current, position: 0)]
        var seen: Set<BookID> = [current.id]
        for step in [1, -1, 2, -2] {
            let i = deck.index + step
            let item: Card?
            if deck.cards.indices.contains(i) { item = deck.cards[i] }
            else if i < 0 {
                if !reviewing, let previous, previous.cards.indices.contains(previous.index + i + 1) {
                    item = previous.cards[previous.index + i + 1]
                } else { item = nil }
            } else {
                let beyond = i - deck.cards.count
                if reviewing, let previous, previous.cards.indices.contains(previous.index + beyond) {
                    item = previous.cards[previous.index + beyond]
                } else { item = upcoming.indices.contains(beyond) ? upcoming[beyond] : nil }
            }
            if let item, seen.insert(item.id).inserted { slots.append(ExploreSlot(card: item, position: step)) }
        }
        return slots
    }
}
