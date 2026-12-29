import Foundation

extension BookID {
    var onDeviceOnly: Bool { isImport || folder != nil }
}

extension Library {
    /// This work is called from RecommendationEngine, never from a view body.
    /// Keep local filenames and paths out of remote queries.
    func recommendationInput(now: Date, buildingNew: Bool, profile: Profile,
                             pending: Set<BookID> = [], restricted: Bool = false) -> RecommendationInput {
        let saved = items(.favorites)
        let mixed = explore.seed?.id.onDeviceOnly == true && profile != .demo
        let local = (explore.seed?.id.onDeviceOnly == true && !mixed) || (explore.mode == .favorites &&
            !saved.isEmpty && saved.allSatisfy { $0.card.id.onDeviceOnly })
        let day = Exploration.localDay(now)
        let allVotes = explore.feedback
        func inScope(_ id: BookID) -> Bool {
            if local { return id.onDeviceOnly }
            if mixed && id.onDeviceOnly { return true }
            return profile == .demo ? !id.onDeviceOnly && id.remote == nil : id.remote != nil
        }
        func learn(_ id: BookID) -> Bool {
            let reaction = allVotes[id.key]
            return inScope(id) && reaction != .block && reaction != .skip
        }
        let favorites = saved.compactMap { learn($0.card.id) ? $0.card : nil }
        var input = RecommendationInput(mode: explore.mode, seed: explore.seed, favorites: favorites,
                                        options: explore.options, round: explore.round, day: day)
        input.localOnly = local
        input.confirmedWorks = versionGraph?.works ?? [:]
        input.reducedLanguages = restricted ? [] : Set(explore.votes.values.compactMap { vote in
            allVotes[vote.card.id.key] == .skip && inScope(vote.card.id) ? vote.language : nil
        })
        input.omitted = pending.union(transfers.map(\.id))
        input.omittedKeys = explore.omitted(on: day, newBatch: buildingNew,
                                             reserveOtherModes: profile != .demo && !local)
        if mixed, let number = explore.seed?.galleryNumber { input.omitted.insert(.site(number)) }
        input.previousDay = explore.yesterday(day)
        var reading = [(Date, TasteSignal)]()
        for item in entries.values where inScope(item.card.id) {
            if Task.isCancelled { break }
            if item.favorite || item.wasFavorite == true || item.laterAt != nil || item.finished ||
                item.sourceMissing == true || (!local && !item.card.id.onDeviceOnly && (item.downloaded || item.wasDownloaded == true)) {
                input.omitted.insert(item.card.id)
                if input.options.filterEditions { input.editions.append(item.card) }
            }
            if !restricted, input.options.learnReading, learn(item.card.id), item.lastRead != nil,
               let evidence = item.readingEvidence, let time = evidence.time,
               let signal = evidence.signal(item.card, at: now) {
                reading.append((time, signal))
            }
        }
        input.reading = reading.sorted { a, b in
            a.0 == b.0 ? a.1.card.id.key < b.1.card.id.key : a.0 > b.0
        }.prefix(40).map(\.1)
        input.votes = restricted ? [] : Array(explore.signals(at: now).filter { inScope($0.card.id) }.prefix(80))
        for card in favorites + input.votes.map(\.card) + input.reading.map(\.card) + [input.seed].compactMap({ $0 }) {
            for tag in card.tags where tag.id > 0 { input.known[tag.id] = tag }
        }
        return input
    }
}

extension Card {
    /// Preserve title-local metadata. Only site tags have IDs in a shared namespace.
    mutating func resolve(using known: [Int: Tag]) {
        guard id.remote != nil, !tagIDs.isEmpty else { return }
        var seen = Set(tags.map(\.id))
        for number in tagIDs where seen.insert(number).inserted {
            if let tag = known[number] { tags.append(tag) }
            else if let name = Tag.languageNames[number] {
                tags.append(Tag(id: number, type: "language", name: name))
            }
        }
    }
}

/// A bounded query plan. Replies can overlap and contribute independent chart
/// ranks. Keep one row per work and never issue a detail GET for each candidate.
extension RecommendationInput {
    func topics() -> [Int] {
        guard mode != .daily else { return [] }
        #if NHSHELF_DISCOVERY
        if let selected = sharedTopics() { return selected }
        #endif
        return nativeTopics()
    }

    #if NHSHELF_DISCOVERY
    func sharedTopics() -> [Int]? {
        struct Row: Encodable {
            let id, source: String
            let weight: Double
            let tags: [[Int]]
        }
        struct Request: Encodable {
            let op = "topics"
            let mode, day, round: Int
            let rows: [Row]
        }
        let exclusions = Set(options.excluded.map(BookTraits.normalized))
        func row(_ book: Card, _ source: String, _ weight: Double) -> Row {
            var tags = [[Int]]()
            if book.id.remote != nil {
                for id in Set(book.tagIDs + book.tags.map(\.id)) where id > 0 {
                    guard let tag = known[id], let kind = BookTraits.types.firstIndex(of: tag.type) else { continue }
                    let name = BookTraits.normalized(tag.name)
                    if exclusions.contains(name) || exclusions.contains(tag.type + ":" + name) { continue }
                    tags.append([id, kind, max(1, tag.count ?? 500)])
                }
            }
            return Row(id: book.id.key, source: source, weight: weight, tags: tags)
        }
        var rows = [Row]()
        if mode == .similar, let seed {
            rows.append(row(seed, "seed", 1))
        } else if mode == .favorites {
            rows = favorites.map { row($0, "favorite", 1) }
            if options.learnReading {
                rows += reading.map { row($0.card, "reading", $0.strength) }
            }
            rows += votes.prefix(12).map { row($0.card, "vote", $0.strength) }
        }
        let code = switch mode { case .daily: 0; case .favorites: 1; case .similar: 2 }
        return AppleCore.discovery(Request(mode: code, day: day, round: round, rows: rows), as: [Int].self)
    }
    #endif

    func nativeTopics() -> [Int] {
        var scores = [Int: Double](), supporters = [Int: Set<BookID>]()
        var selectedFromVote = Set<Int>()
        let exclusions = Set(options.excluded.map(BookTraits.normalized))
        func add(_ book: Card, boost: Double, existingOnly: Bool = false, liked: Bool = false) {
            guard book.id.remote != nil else { return }
            for id in Set(book.tagIDs + book.tags.map(\.id)) where id > 0 {
                guard let tag = known[id], let kind = BookTraits.types.firstIndex(of: tag.type) else { continue }
                let name = BookTraits.normalized(tag.name)
                guard !exclusions.contains(name), !exclusions.contains(tag.type + ":" + name) else { continue }
                if existingOnly && scores[id] == nil { continue }
                let specificity = min(1.25, max(0.32, 1.5 - log10(Double(max(1, tag.count ?? 500))) / 4.5))
                let base = [1.15, 1.03, 1.05, 1.0, 0.68][kind]
                scores[id, default: 0] += boost * base * specificity
                supporters[id, default: []].insert(book.id)
                if liked { selectedFromVote.insert(id) }
            }
        }
        if mode == .similar, let seed {
            add(seed, boost: 1)
        } else {
            for (i, card) in favorites.enumerated() {
                add(card, boost: 1 + 1.4 * exp(-Double(i) / 21))
            }
            for signal in reading where signal.strength >= 0.5 {
                add(signal.card, boost: 0.5 * signal.strength, existingOnly: true)
            }
            for signal in votes.prefix(12) where signal.strength > 0.05 {
                add(signal.card, boost: 3 * signal.strength, liked: signal.strength >= 0.4)
            }
        }
        let ordered = scores.keys.sorted {
            let a = scores[$0] ?? 0, b = scores[$1] ?? 0
            return a == b ? $0 < $1 : a > b
        }
        guard let top = ordered.first else { return [] }
        let turn = max(0, day + round)
        let primary = round == 0 ? top : ordered[turn % min(4, ordered.count)]
        let support = supporters[primary] ?? []
        var others: [(Int, Double)] = []
        for id in ordered.filter({ $0 != primary }).prefix(24) {
            let backing = supporters[id] ?? []
            let overlap = Double(support.intersection(backing).count) / Double(max(1, backing.count))
            let sameType = known[id]?.type == known[primary]?.type
            let weight = (scores[id] ?? 0) * (1 - 0.55 * overlap) * (sameType ? 0.8 : 1)
            others.append((id, weight))
        }
        others.sort { a, b in
            if a.1 == b.1 { return a.0 < b.0 }
            return a.1 > b.1
        }
        guard !others.isEmpty else { return [primary] }
        if !selectedFromVote.contains(primary), let vote = others.first(where: { selectedFromVote.contains($0.0) }) {
            return [primary, vote.0]
        }
        return [primary, others[turn % min(3, others.count)].0]
    }
}
