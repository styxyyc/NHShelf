import Foundation

struct RecommendationPool: Sendable {
    let mode: ExploreMode
    let seed: BookID?
    let localOnly: Bool
    let day: Int
    var round: Int
    let fetched: Date
    let known: [Int: Tag]
    let candidates: [Suggestion]
    let population: RecommendationBackground
    var stale = false

    func origins(for cards: [Card]) -> Deck.Origins? {
        guard !localOnly else { return nil }
        let selected = Set(cards.map(\.id))
        var rows = [String: Deck.Origins.Row]()
        for item in candidates where selected.contains(item.card.id) {
            rows[item.card.id.key] = .init(today: item.today, week: item.week, total: item.total, related: item.related)
        }
        return Deck.Origins(seed: seed, fetched: fetched, rows: rows)
    }

    func matches(_ input: RecommendationInput, now: Date) -> Bool {
        mode == input.mode && seed == input.seed?.id && localOnly == input.localOnly && day == input.day &&
            (0..<(4 * 3600)).contains(now.timeIntervalSince(fetched))
    }
}

struct RecommendationBatch: Sendable {
    let pool: RecommendationPool
    let choices: [RecommendationChoice]
    let nextRound: Int
    let message: String?
}

enum ExploreIssue: Error, LocalizedError, Equatable {
    case noFavorites, noSeed, noLocalMatch, exhausted, filters

    var errorDescription: String? {
        switch self {
        case .noFavorites: "暂时没有可用的收藏"
        case .noSeed: "选择一本作品开始探索"
        case .noLocalMatch: "书库里暂时没有匹配的作品"
        case .exhausted: "这批已经看完，暂时没有新作品"
        case .filters: "当前筛选下没有新作品"
        }
    }
}

/// Per-account worker. It scores immutable snapshots outside the main actor.
/// Generation and visibility are deliberately separate transactions.
actor RecommendationEngine {
    private let api: any Catalog
    private let profile: Profile
    private let disk: DiskShelf
    private var known = [Int: Tag]()
    private var pageCounts = [Feed: Int]()

    init(profile: Profile, api: any Catalog, disk: DiskShelf) {
        self.profile = profile
        self.api = api
        self.disk = disk
    }

    func clear() {
        known.removeAll()
        pageCounts.removeAll()
    }

    /// Use a single label request for many books. Resolve the seed and frequent
    /// descriptors first, then fill gaps in the pool, with a bounded fan-out.
    private func resolve(_ cards: [Card], in input: inout RecommendationInput, budget: Int) async throws {
        var requests = [Int: Int]()
        for (index, card) in cards.enumerated() where card.id.remote != nil {
            for tag in card.tags where tag.id > 0 { input.known[tag.id] = tag }
            for id in card.tagIDs where id > 0 && Tag.languageNames[id] == nil && input.known[id] == nil {
                if let cached = known[id] { input.known[id] = cached }
                else { requests[id, default: 0] += card.id == input.seed?.id ? 10_000 : (index < 12 ? 3 : 1) }
            }
        }
        guard !requests.isEmpty else { return }
        let ids = requests.filter { input.known[$0.key] == nil }
            .sorted { $0.value == $1.value ? $0.key < $1.key : $0.value > $1.value }
            .prefix(budget).map(\.key)
        for start in stride(from: 0, to: ids.count, by: 100) {
            try Task.checkCancellation()
            do {
                let values = try await api.tags(Set(ids[start..<min(ids.count, start + 100)]))
                try Task.checkCancellation()
                if known.count > 12_000 { known.removeAll(keepingCapacity: true) }
                for tag in values { known[tag.id] = tag; input.known[tag.id] = tag }
            } catch {
                try Task.checkCancellation()
                // Opaque IDs remain useful for matching, but not for exclusions.
                break
            }
        }
    }

    private func fetch(_ source: RecommendationSource, now: Date) async throws -> (ShelfPage, Bool) {
        let permission = disk.privacy.ticket
        let cached = await disk.cachedRecommendation(source, now: now)
        if let cached, cached.fresh(source.feed, now: now) { return (cached.page, false) }
        do {
            let result = try await Throttle.$demand.withValue(.speculative) {
                try await api.list(source.feed, page: source.page)
            }
            try Task.checkCancellation()
            if disk.privacy.permits(permission) {
                await disk.saveRecommendation(RecommendationPage(page: result, fetched: now), for: source)
            }
            return (result, false)
        } catch {
            try Task.checkCancellation()
            switch (error as? ShelfError) {
            case .offline, .tooMany, .timeout, .server:
                if let cached { return (cached.page, true) }
            default: break
            }
            if error is URLError, let cached { return (cached.page, true) }
            throw error
        }
    }

    private func plan(_ input: RecommendationInput, needsRelated: Bool) -> [RecommendationSource] {
        var sources = [RecommendationSource]()
        let round = input.round
        if needsRelated, let id = input.seed?.id.remote {
            sources.append(RecommendationSource(feed: .related(id)))
        }
        for (i, id) in input.topics().prefix(2).enumerated() {
            let feed = Feed.topic(id, byPopularity: (i + round).isMultiple(of: 2))
            let count = min(5, max(1, pageCounts[feed] ?? 1))
            sources.append(RecommendationSource(feed: feed, page: (round / 2) % count + 1))
        }
        let preferred = ExploreLanguage.identifier(for: input.preferredLanguage)
        // Discovery also offers a monthly chart. Only request the three
        // windows for which the recommendation model has a scoring signal.
        for chart in [Chart.today, .week, .all] {
            // Automatic preference is a boost, not an absolute language filter.
            let language = input.options.language == .automatic && chart == .all ? nil : preferred
            let feed = Feed.chart(chart, language: language)
            let count = min(10, max(1, pageCounts[feed] ?? 10))
            sources.append(RecommendationSource(feed: feed, page: round % count + 1))
        }
        return sources
    }

    private struct Reply: Sendable {
        var offset: Int
        var result: ShelfPage?
        var stale = false
        var error: Error?
    }

    /// Allow just two list requests in flight. The shared service throttle
    /// still spaces every send. Merge in planned order, not response order.
    private func pages(_ sources: [RecommendationSource], now: Date) async throws -> [Reply] {
        try await withThrowingTaskGroup(of: Reply.self) { group in
            var next = 0, replies = [Reply]()
            func submit(_ index: Int) {
                group.addTask {
                    do {
                        let (page, stale) = try await self.fetch(sources[index], now: now)
                        return Reply(offset: index, result: page, stale: stale)
                    } catch {
                        try Task.checkCancellation()
                        return Reply(offset: index, error: error)
                    }
                }
            }
            while next < min(2, sources.count) { submit(next); next += 1 }
            for try await reply in group {
                try Task.checkCancellation()
                replies.append(reply)
                if case .tooMany = reply.error as? ShelfError { next = sources.count }
                if next < sources.count { submit(next); next += 1 }
            }
            return replies.sorted { $0.offset < $1.offset }
        }
    }

    private struct CandidateSet {
        var items = [Suggestion]()
        var indices = [BookID: Int]()
        mutating func include(_ item: Suggestion) {
            if let i = indices[item.card.id] { items[i].merge(item) }
            else if items.count < RecommendationRanker.candidateLimit {
                indices[item.card.id] = items.count
                items.append(item)
            }
        }
    }

    private func localCandidate(_ entry: Entry, in library: Library) -> Suggestion? {
        let card = entry.card
        guard entry.sourceMissing != true else { return nil }
        if let folder = card.id.folder {
            guard card.mountedSource?.id == card.id, library.folders.contains(where: { $0.id == folder }) else { return nil }
        } else {
            guard card.id.isImport, entry.downloaded else { return nil }
        }
        return Suggestion(card: card)
    }

    func prepare(_ library: Library, pending: Set<BookID> = [], related: [Card] = [],
                 previous: RecommendationPool? = nil, now: Date = Date()) async throws -> RecommendationBatch {
        var input = library.recommendationInput(now: now, buildingNew: true, profile: profile, pending: pending, restricted: disk.privacy.ticket == nil)
        try Task.checkCancellation()
        if input.mode == .favorites, input.favorites.isEmpty { throw ExploreIssue.noFavorites }
        if input.mode == .similar, input.seed == nil { throw ExploreIssue.noSeed }
        let local = input.localOnly
        let limit = input.options.batchSize
        let old = previous.flatMap { $0.matches(input, now: now) ? $0 : nil }
        var set = CandidateSet()
        let nextRound = input.round + 1
        var stale = false
        var problem: Error?
        let deviceSeed = input.seed?.id.onDeviceOnly == true
        if local || deviceSeed {
            if !local, let seed = input.seed {
                var sources = [RecommendationSource]()
                if let number = seed.galleryNumber {
                    sources.append(RecommendationSource(feed: .related(number)))
                }
                let excluded = Set(input.options.excluded.map(BookTraits.normalized))
                var queries = Set<String>()
                for tag in seed.tags where sources.count < 2 && tag.type != "language" {
                    let name = BookTraits.normalized(tag.name)
                    guard !excluded.contains(name), !excluded.contains(tag.type + ":" + name),
                          let query = tag.siteQuery, queries.insert(query).inserted else { continue }
                    let feed = Feed.search(query)
                    sources.append(RecommendationSource(feed: feed, page: input.round % max(1, pageCounts[feed] ?? 1) + 1))
                }
                for reply in try await pages(sources, now: now) {
                    let source = sources[reply.offset]
                    guard let result = reply.result else { problem = problem ?? reply.error; continue }
                    pageCounts[source.feed] = result.pageCount
                    stale = stale || reply.stale
                    for card in result.items where card.id.remote != nil {
                        set.include(Suggestion(card: card, related: true))
                    }
                }
                try await resolve(set.items.map(\.card), in: &input, budget: 200)
                for i in set.items.indices { set.items[i].card.resolve(using: input.known) }
            }
            // Every local id is unique already. A limit before eligibility
            // would permanently hide books beyond the first screenfuls.
            for entry in library.entries.values where entry.card.id.onDeviceOnly {
                try Task.checkCancellation()
                if let item = localCandidate(entry, in: library) { set.items.append(item) }
            }
            set.items.sort { $0.card.id.key < $1.card.id.key }
        } else if profile == .demo {
            #if DEBUG || os(macOS)
            for (i, card) in DemoCatalog.all.reversed().enumerated() {
                set.include(Suggestion(card: card, today: i + 1, week: ((i + 3) % 12) + 1))
            }
            #else
            throw ShelfError.unavailable
            #endif
        } else {
            if let old {
                input.known.merge(old.known) { a, _ in a }
                // Two further batches can come directly from an already fetched
                // population. The next network round advances by one source page.
                if !old.stale && library.explore.deck.batch % 3 != 0 {
                    let extra = input.eligible(old.candidates)
                    if extra.count >= limit {
                        let choices = RecommendationRanker(input: input, background: old.population).rank(extra, limit: limit)
                        if choices.count == limit {
                            var current = old
                            current.round = input.round
                            return RecommendationBatch(pool: current, choices: choices, nextRound: input.round, message: nil)
                        }
                    }
                }
            }
            if input.mode != .daily {
                let seeds = [input.seed].compactMap { $0 } + input.votes.prefix(10).map(\.card) +
                    Array(input.favorites.prefix(240))
                try await resolve(seeds, in: &input, budget: 100)
            }
            for card in related where card.id.remote != nil { set.include(Suggestion(card: card, related: true)) }
            let sources = plan(input, needsRelated: related.isEmpty && input.mode == .similar)
            for reply in try await pages(sources, now: now) {
                let source = sources[reply.offset]
                guard let result = reply.result else {
                    problem = problem ?? reply.error
                    continue
                }
                pageCounts[source.feed] = result.pageCount
                stale = stale || reply.stale
                for (i, card) in result.items.enumerated() {
                    set.include(source.suggestion(card, at: i, stale: reply.stale, position: result.ranks?[card.id]))
                }
            }
            // A page may consist entirely of saved or recently seen titles.
            // Try one deeper page before asking the reader to retry manually.
            if problem == nil, !stale, !set.items.contains(where: {
                !input.omitted.contains($0.card.id) && !input.omittedKeys.contains($0.card.id.key)
            }), var more = sources.first(where: { (pageCounts[$0.feed] ?? 1) > $0.page }) {
                more.page += 1
                do {
                    let (page, oldData) = try await fetch(more, now: now)
                    stale = stale || oldData
                    for (i, card) in page.items.enumerated() {
                        set.include(more.suggestion(card, at: i, stale: oldData, position: page.ranks?[card.id]))
                    }
                } catch {
                    try Task.checkCancellation()
                    problem = error
                }
            }
            if let old {
                for item in old.candidates where set.indices[item.card.id] == nil {
                    set.include(item)
                }
            }
            if set.items.isEmpty, let problem { throw problem }
            try await resolve(set.items.map(\.card) + Array(input.favorites.prefix(120)), in: &input, budget: 200)
            for i in set.items.indices { set.items[i].card.resolve(using: input.known) }
            if input.options.filterEditions {
                for i in input.editions.indices { input.editions[i].resolve(using: input.known) }
            }
        }
        try Task.checkCancellation()
        let eligible = input.eligible(set.items)
        let background = RecommendationBackground(pool: set.items, known: input.known)
        let population = RecommendationPool(mode: input.mode, seed: input.seed?.id, localOnly: local, day: input.day,
                                            round: input.round, fetched: now, known: input.known,
                                            candidates: set.items, population: background, stale: stale)
        let choices = RecommendationRanker(input: input, background: background).rank(eligible, limit: limit)
        try Task.checkCancellation()
        var message: String?
        if choices.isEmpty {
            if let problem { throw problem }
            if local { message = ExploreIssue.noLocalMatch.errorDescription }
            else if deviceSeed && input.seed?.galleryNumber == nil && input.seed?.tags.isEmpty == true {
                message = "缺少作品编号或标签，请选书搜索在线作品"
            }
            else if input.options.language.target != nil || !input.options.excluded.isEmpty {
                message = ExploreIssue.filters.errorDescription
            } else { message = ExploreIssue.exhausted.errorDescription }
        } else if stale { message = "正在使用最近缓存的作品" }
        return RecommendationBatch(pool: population, choices: choices, nextRound: nextRound, message: message)
    }

    /// Re-evaluate against the original candidate population and chart scores.
    /// Reopening a saved deck can still adapt its tail entirely offline.
    func adapt(_ library: Library, pending: Set<BookID>, pool: RecommendationPool?, now: Date = .now) throws -> [RecommendationChoice] {
        var input = library.recommendationInput(now: now, buildingNew: false, profile: profile, pending: pending, restricted: disk.privacy.ticket == nil)
        let deck = library.explore.deck
        let prefix = deck.shown
        let count = deck.cards.count - prefix.count
        guard count > 0 else { return [] }
        let candidates: [Suggestion]
        let background: RecommendationBackground
        if let pool, pool.matches(input, now: now) {
            input.round = pool.round
            input.known.merge(pool.known) { a, _ in a }
            candidates = pool.candidates
            background = pool.population
        } else {
            // A saved position proves neither a chart rank nor a site relationship.
            let origins = deck.origins.flatMap { saved in
                saved.seed == input.seed?.id && deck.issuedDay == input.day &&
                    (0..<(4 * 3600)).contains(now.timeIntervalSince(saved.fetched)) ? saved : nil
            }
            candidates = deck.cards.map { card in
                guard let row = origins?.rows[card.id.key] else { return Suggestion(card: card) }
                return Suggestion(card: card, today: row.today, week: row.week, total: row.total, related: row.related)
            }
            background = RecommendationBackground(pool: candidates, known: input.known)
        }
        try Task.checkCancellation()
        // Active and paused pools can outlive an import or folder revision.
        let available = candidates.compactMap { item -> Suggestion? in
            guard item.card.id.onDeviceOnly else { return item }
            guard let entry = library[item.card.id] else { return nil }
            return localCandidate(entry, in: library)
        }
        let rest = input.eligible(available, keeping: prefix)
        return RecommendationRanker(input: input, background: background).rank(rest, limit: count, prefix: prefix)
    }
}
