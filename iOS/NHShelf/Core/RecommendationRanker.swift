import Foundation

/// The same reference population is used when a reader changes a vote.
/// A shrinking, already selected tail is not a useful background distribution.
struct RecommendationBackground: Sendable {
    var rarity = [String: Double]()
    var frequency = [String: Double]()
    let neutral: Double

    init(pool: [Suggestion], known: [Int: Tag]) {
        let traits = pool.map { BookTraits($0.card, known: known) }
        var authors = [String: Int]()
        for vector in traits {
            for creator in vector.creators { authors[creator, default: 0] += 1 }
        }
        var documents = [String: Int]()
        var mass = 0.0
        for vector in traits {
            let largest = vector.creators.map { authors[$0, default: 0] }.max() ?? 0
            let weight = min(1, 5 / Double(max(1, largest)))
            mass += weight
            for term in vector.subjects {
                documents[term, default: 0] += 1
                frequency[term, default: 0] += weight
            }
        }
        for (term, count) in documents {
            let idf = 0.54 * log(Double(pool.count + 2) / Double(count + 1)) + 0.36
            rarity[term] = min(1.75, max(0.36, idf)) * (BookTraits.opaque(term) ? 0.55 : 1)
            frequency[term] = (frequency[term, default: 0] + 0.5) / (mass + 1)
        }
        let measured = pool.map(\.card).filter { $0.favorites > 0 || $0.hasFavoriteCount == true }
            .map(\.favorites).sorted()
        neutral = measured.isEmpty ? 0 : Self.popularity(measured[measured.count / 2])
    }

    static func popularity(_ count: Int) -> Double { min(1, log1p(Double(max(0, count))) / log(50001)) }
    func weight(_ term: String) -> Double { rarity[term] ?? 1 }

    func match(_ a: BookTraits, _ b: BookTraits, _ dimension: Int) -> Double {
        let x = a[dimension], y = b[dimension]
        if x.isEmpty || y.isEmpty { return 0 }
        if dimension != 0 { return x.isDisjoint(with: y) ? 0 : 1 }
        var common = 0.0, left = 0.0, right = 0.0
        for term in x {
            let w = weight(term)
            if y.contains(term) { common += w }
            left += w
        }
        guard common > 0 else { return 0 }
        for term in y { right += weight(term) }
        return common / sqrt(left * right)
    }

    func similarity(_ a: BookTraits, _ b: BookTraits) -> Double {
        0.62 * match(a, b, 0) + 0.09 * match(a, b, 1) + 0.10 * match(a, b, 2)
            + 0.14 * match(a, b, 3) + 0.05 * match(a, b, 4)
    }

    /// Matching several distinctive descriptors of the same book is more
    /// informative than matching single terms from many different books.
    func combination(_ a: BookTraits, _ b: BookTraits) -> Double {
        var evidence = 0.0
        for term in a.subjects where b.subjects.contains(term) {
            evidence += max(0, weight(term) - 0.60)
        }
        return min(1, max(0, evidence - 0.75) / 3.4)
    }
}

private struct TasteProfile {
    var weights = Array(repeating: [String: Double](), count: 5)
    var recent = [String: Double]()
    var preference = [String: Double]()
    var anchors = [BookTraits]()
    var longTerm = [BookTraits]()
    var feedback = [(BookTraits, Double)]()
    var reduced = Array(repeating: [String: Double](), count: BookTraits.types.count)
    var creators = Set<String>()
    var returnRate = 0.0
    var certainty = 0.0
    var lengths = [Int: Double]()

    static func length(_ pages: Int) -> Int { pages <= 12 ? 0 : pages <= 32 ? 1 : pages <= 64 ? 2 : 3 }

    init(_ input: RecommendationInput, base: RecommendationBackground) {
        var counts = [String: Double](), visits = [String: Int]()
        var mass = 0.0, seen = Set<BookID>(), recentMass = 0.0
        var previous = Set<String>(), run = 0, returned = 0
        func learn(_ vector: BookTraits, weight: Double, freshness: Double) {
            guard weight > 0 else { return }
            for i in vector.terms.indices {
                let share = weight / sqrt(Double(max(1, vector[i].count)))
                for term in vector[i] { weights[i][term, default: 0] += share }
            }
            if !vector.subjects.isEmpty {
                mass += weight
                recentMass += freshness
                for term in vector.subjects {
                    counts[term, default: 0] += weight
                    recent[term, default: 0] += freshness
                }
            }
        }
        // Sample earlier favorites across the full shelf. Twenty-four recent
        // books in the same genre must not erase a long-running interest.
        let stride = max(1, (input.favorites.count - 24) / 12)
        var anchorCounts = [String: Int]()
        for book in input.favorites where seen.insert(book.id).inserted {
            if Task.isCancelled { break }
            let v = BookTraits(book, known: input.known)
            let i = Double(seen.count - 1)
            let changed = !v.creators.isEmpty && v.creators.isDisjoint(with: previous)
            if changed {
                run += 1
                if v.creators.contains(where: { run - (visits[$0] ?? run) >= 3 }) { returned += 1 }
                for key in v.creators { visits[key] = run }
                previous = v.creators
            }
            creators.formUnion(v.creators)
            // Adjacent volumes count, but cannot own the whole profile.
            let strength = (1 + 0.5 * exp(-i / 45)) * (changed || v.creators.isEmpty ? 1 : 0.6)
            learn(v, weight: strength, freshness: strength * exp(-i / 17))
            if anchors.count < 24 && v.creators.allSatisfy({ anchorCounts[$0, default: 0] < 8 }) {
                anchors.append(v)
                for name in v.creators { anchorCounts[name, default: 0] += 1 }
            }
            if seen.count > 24 && (seen.count - 25).isMultiple(of: stride) && longTerm.count < 12 {
                longTerm.append(v)
            }
            if book.pageCount > 0 { lengths[Self.length(book.pageCount), default: 0] += strength }
        }
        returnRate = Double(returned) / Double(max(1, run))
        // Smooth transition for small libraries. A twelfth title alone cannot
        // suddenly switch the scoring model.
        certainty = mass / (mass + 11)
        if input.options.learnReading {
            for signal in input.reading.prefix(40) {
                let v = BookTraits(signal.card, known: input.known)
                let w = signal.strength * (seen.contains(signal.card.id) ? 0.4 : 1)
                learn(v, weight: 0.65 * w, freshness: 0.45 * w)
                if w > 0.1 { feedback.append((v, 5.5 * w)) }
            }
        }
        for signal in input.votes.prefix(80) {
            let v = BookTraits(signal.card, known: input.known)
            let strength = signal.strength
            if signal.explicitTraits && strength < 0 {
                for i in v.terms.indices {
                    for term in v[i] {
                        reduced[i][term] = min(reduced[i][term] ?? 0, strength * 38)
                    }
                }
                continue
            }
            if strength > 0 {
                let boost = seen.contains(signal.card.id) ? 1.5 : 3.0
                learn(v, weight: boost * strength, freshness: boost * strength)
            }
            feedback.append((v, (strength > 0 ? 30 : 38) * strength))
        }
        for i in weights.indices {
            let top = log1p(weights[i].values.max() ?? 0)
            if top > 0 { weights[i] = weights[i].mapValues { log1p($0) / top } }
        }
        for (token, support) in counts {
            let p = max(0.002, base.frequency[token] ?? 0.01)
            let overall = (support + 3 * p) / (mass + 3)
            let short = (recent[token, default: 0] + 3 * p) / (recentMass + 3)
            let confidence = support / (support + 2.0)
            let lift = max(0, log((0.67 * overall + 0.33 * short) / p))
            let reliable = min(1, lift / 1.9) * (0.35 + 0.65 * confidence)
            let history = weights[0][token, default: 0] * min(1, base.weight(token) / 1.55)
            // A very rare label on a single favorite does not yet demonstrate
            // a stable taste. Back off to observed support until evidence grows.
            let supportRatio = min(1, support / max(1, mass))
            let smooth = (0.7 * reliable + 0.3 * history)
            let prior = min(1, sqrt(supportRatio)) * min(1, 6 * sqrt(p))
            preference[token] = (smooth * certainty + prior * (1 - certainty)) * min(1, (1 - p) * 1.6)
            recent[token] = min(1, max(0, short - overall) * 3)
        }
    }

    func affinity(_ v: BookTraits, _ i: Int, base: RecommendationBackground) -> Double {
        guard !v[i].isEmpty else { return 0 }
        if i != 0 { return v[i].map { weights[i][$0] ?? 0 }.max() ?? 0 }
        var terms = [Double]()
        for token in v.subjects {
            let value = preference[token, default: 0] + 0.14 * recent[token, default: 0]
            if value > 0 { terms.append(value) }
        }
        terms.sort(by: >)
        let best = terms.prefix(4).reduce(0, +) / min(3.6, max(2, sqrt(Double(v.subjects.count))))
        return min(1, best)
    }
}

struct RecommendationRanker {
    static let candidateLimit = 420
    private struct Score {
        let card: Card
        let traits: BookTraits
        let score: Double
        let novelty: Double
        let reasons: [String]
        let noise: Double
        var closest = 0.0
    }

    private let input: RecommendationInput
    private let background: RecommendationBackground
    private let basis: BookTraits?
    private let language: String?
    private let weights: [Double]

    init(input: RecommendationInput, background: RecommendationBackground) {
        self.input = input
        self.background = background
        basis = input.seed.map { BookTraits($0, known: input.known) }
        language = input.preferredLanguage
        weights = switch input.mode {
        case .daily: [16, 4, 5, 6, 4, 8, 36, 21]
        case .favorites: [61, 5, 6, 8, 4, 6, 5, 5]
        case .similar: [58, 12, 11, 12, 4, 1, 1, 1]
        }
    }

    static func chart(_ rank: Int) -> Double { rank > 0 ? 1 / sqrt(1 + Double(rank - 1) / 18) : 0 }

    static func dailyHeat(today: Int, week: Int) -> Double {
        let d = 36 * chart(today), w = 21 * chart(week)
        return d + w - 0.65 * min(d, w)
    }

    // Stable across launches. Used only as a small tie-breaker within a batch.
    private func jitter(_ id: BookID) -> Double {
        let text = "\(input.day)|\(input.mode.rawValue)|\(input.round)|\(input.seed?.id.key ?? "")|\(id.key)"
        var hash: UInt64 = 14695981039346656037
        for byte in text.utf8 { hash = (hash ^ UInt64(byte)) &* 1099511628211 }
        hash = (hash ^ (hash >> 30)) &* 0xbf58476d1ce4e5b9
        return Double((hash ^ (hash >> 27)) % 10007) / 10007 - 0.5
    }

    private struct Components: Decodable {
        let score, connection, positive: Double
        let index: Int?
        let value, novelty: Double?
        let labels: [String?]?
        let direct, points, charts: [Double]
    }

    private func reduced(_ v: BookTraits, _ profile: TasteProfile) -> Double {
        var penalty = 0.0
        for i in v.terms.indices where !profile.reduced[i].isEmpty {
            for term in v[i] { penalty = min(penalty, profile.reduced[i][term] ?? 0) }
        }
        return penalty
    }

    private func languagePoints(_ book: Card) -> Double {
        let bonus: Double = language.map { book.languages.contains($0) } == true ?
            (input.mode == .favorites ? 4 : 1.7) : 0
        return bonus - (input.reducedLanguages.isDisjoint(with: book.languages) ? 0 : 13)
    }

    #if NHSHELF_DISCOVERY
    private func ranked(_ pool: [Suggestion], limit: Int, prefix: [Card], collapse: Bool) -> [RecommendationChoice]? {
        typealias Terms = [Set<String>]
        struct Evidence: Encodable {
            let id: String
            let terms: Terms
            let pages: Int
            let weight: Double
            let explicit: Bool
        }
        struct Row: Encodable {
            let id: String
            let terms: Terms
            let pages: Int
            let duplicates, ranks: [Int]
            let likes: Int?
            let related: Bool
            let language, penalty: Double
        }
        struct Request: Encodable {
            let op = "rank"
            let mode, day, round, variety, limit: Int
            let origin: String
            let local: Bool
            let seed: Terms?
            let prefix: [Terms]
            let rarity, frequency: [String: Double]
            let neutral: Double
            let favorites, reading, votes: [Evidence]
            let rows: [Row]
        }
        func terms(_ book: Card) -> Terms { BookTraits(book, known: input.known).terms }
        // Apple signals already include time decay. Do not send days a second time.
        func evidence(_ card: Card, _ signal: TasteSignal? = nil) -> Evidence {
            Evidence(id: card.id.key, terms: terms(card), pages: card.pageCount,
                     weight: signal?.strength ?? 0, explicit: signal?.explicitTraits ?? false)
        }
        let conflicts = collapse ? EditionIndex.conflicts(pool) : []
        var rows = [Row]()
        for (i, item) in pool.enumerated() {
            if Task.isCancelled { return [] }
            let book = item.card
            rows.append(Row(id: book.id.key, terms: terms(book), pages: book.pageCount,
                            duplicates: collapse ? conflicts[i] : [], ranks: [item.today, item.week, item.total],
                            likes: book.favorites > 0 || book.hasFavoriteCount == true ? book.favorites : nil,
                            related: item.related, language: languagePoints(book),
                            penalty: input.mode == .daily && input.previousDay.contains(book.id) ? 14 : 0))
        }
        let mode = switch input.mode { case .daily: 0; case .favorites: 1; case .similar: 2 }
        let request = Request(mode: mode, day: input.day, round: input.round, variety: input.options.variety,
                              limit: limit, origin: input.seed?.id.key ?? "",
                              local: input.localOnly || input.seed?.id.onDeviceOnly == true,
                              seed: basis?.terms, prefix: prefix.map(terms), rarity: background.rarity,
                              frequency: background.frequency, neutral: mode == 1 ? background.neutral : 0,
                              favorites: input.favorites.map { evidence($0) },
                              reading: input.options.learnReading ? input.reading.map { evidence($0.card, $0) } : [],
                              votes: input.votes.map { evidence($0.card, $0) }, rows: rows)
        guard let picks = AppleCore.discovery(request, as: [Components].self) else { return nil }
        var choices = [RecommendationChoice]()
        for pick in picks {
            guard let i = pick.index, pool.indices.contains(i), let value = pick.value,
                  pick.labels?.count == 5, pick.points.count == 5, pick.direct.count == 5,
                  pick.charts.count == 3 else { return nil }
            let item = pool[i]
            let reasons = score(item, traits: BookTraits(item.card, known: input.known),
                                shared: pick, profile: nil).reasons
            choices.append(RecommendationChoice(card: item.card, score: value, reasons: reasons))
        }
        return choices
    }

    private func batch(_ items: [Suggestion], traits: [BookTraits], profile: TasteProfile) -> [Components]? {
        typealias Terms = [Set<String>]
        struct Signal: Encodable { let terms: Terms; let points: Double }
        struct Row: Encodable {
            let terms: Terms
            let personal: [Double]
            let ranks: [Int]
            let likes: Int?
            let related: Bool
            let language, penalty, reduced: Double
        }
        struct Request: Encodable {
            let op = "score"
            let mode: Int
            let seed: Terms?
            let rarity: [String: Double]
            let anchors, history: [Terms]
            let feedback: [Signal]
            let certainty, neutral: Double
            let rows: [Row]
        }
        let rows = zip(items, traits).map { item, v in
            let book = item.card
            let measured = book.favorites > 0 || book.hasFavoriteCount == true
            return Row(terms: v.terms, personal: (0..<5).map { profile.affinity(v, $0, base: background) },
                       ranks: [item.today, item.week, item.total], likes: measured ? book.favorites : nil,
                       related: item.related, language: languagePoints(book),
                       penalty: input.mode == .daily && input.previousDay.contains(book.id) ? 14 : 0,
                       reduced: reduced(v, profile))
        }
        let mode = switch input.mode { case .daily: 0; case .favorites: 1; case .similar: 2 }
        let request = Request(mode: mode, seed: basis?.terms, rarity: background.rarity,
                              anchors: mode == 1 ? profile.anchors.map(\.terms) : [],
                              history: mode == 1 ? profile.longTerm.map(\.terms) : [],
                              feedback: profile.feedback.map { Signal(terms: $0.0.terms, points: $0.1) },
                              certainty: profile.certainty, neutral: mode == 1 ? background.neutral : 0, rows: rows)
        guard let result = AppleCore.discovery(request, as: [Components].self), result.count == rows.count,
              result.allSatisfy({ $0.direct.count == 5 && $0.points.count == 5 && $0.charts.count == 3 }) else { return nil }
        return result
    }
    #endif

    private func score(_ item: Suggestion, traits v: BookTraits, shared: Components?, profile: TasteProfile?) -> Score {
        let book = item.card
        var score = shared?.score ?? 0
        var reasons = [(Double, String)]()
        var topicFit = 0.0
        for i in 0..<5 {
            let direct, value: Double
            if let shared {
                direct = shared.direct[i]
                value = shared.points[i]
            } else if let profile {
                let personal = profile.affinity(v, i, base: background)
                let match = basis.map { background.match(v, $0, i) } ?? 0
                if let basis, i == 0 {
                    direct = 0.75 * match + 0.25 * background.combination(v, basis)
                } else { direct = match }
                value = weights[i] * (input.mode == .similar ? 0.98 * direct + 0.02 * personal : personal)
                score += value
            }
            else { continue }
            if i == 0 { topicFit = value / weights[0] }
            if value > 0 {
                let matched = shared?.labels.map { [$0[i]].compactMap { $0 } } ?? v[i].filter { term in
                    !BookTraits.opaque(term) && (direct > 0 ? basis?[i].contains(term) == true :
                        profile?.weights[i][term] != nil)
                }.sorted { a, b in
                    let x = background.weight(a), y = background.weight(b)
                    return x == y ? a < b : x > y
                }
                if let name = matched.first {
                    let why = direct > 0 ? "相同" : "偏好"
                    let label = if book.id.onDeviceOnly, let tag = book.tags.first(where: {
                        BookTraits.normalized($0.name) == name
                    }) {
                        TagSection(id: tag.type, tags: [tag]).title
                    } else { BookTraits.labels[i] }
                    reasons.append((value, why + label + " · " + name))
                }
            }
        }
        if shared == nil {
            score += languagePoints(book)
            let measured = book.favorites > 0 || book.hasFavoriteCount == true
            let heat = !measured && item.total == 0 && input.mode == .favorites ?
                background.neutral : RecommendationBackground.popularity(book.favorites)
            score += weights[5] * max(Self.chart(item.total), 0.8 * heat)
            if input.mode == .daily {
                score += Self.dailyHeat(today: item.today, week: item.week)
                if input.previousDay.contains(book.id) { score -= 14 }
            } else {
                score += weights[6] * Self.chart(item.today) + weights[7] * Self.chart(item.week)
            }
        }
        let chartRanks = [(item.today, "今日热门", weights[6]), (item.week, "本周热门", weights[7]),
                          (item.total, "总热门", weights[5])]
        for (i, row) in chartRanks.enumerated() where row.0 > 0 {
            let (rank, title, weight) = row
            reasons.append((shared?.charts[i] ?? (weight * Self.chart(rank)), "\(title) · 第 \(rank) 名"))
        }
        if input.mode == .similar && item.related {
            if shared == nil { score += 7 }
            reasons.append((7, "站点相关作品"))
        }
        var novelty = 0.0
        if input.mode == .favorites {
            // Reward features that co-occur in one favorite. A bag of common
            // terms scattered through unrelated books is weaker evidence.
            let connection: Double
            if let shared { connection = shared.connection } else if let profile {
                var best = 0.0, last = 0.0
                for (i, ref) in profile.anchors.enumerated() {
                    let strength = background.similarity(v, ref) + 0.46 * background.combination(v, ref)
                    best = max(best, strength)
                    last = max(last, strength * exp(-Double(i) / 18))
                }
                var recurring = 0.0
                for ref in profile.longTerm {
                    recurring = max(recurring, background.similarity(v, ref) + 0.46 * background.combination(v, ref))
                }
                connection = max(best, recurring * 0.94) * (50 - 33 * profile.certainty) + last * (5 + 6 * profile.certainty)
                score += connection
            }
            else { connection = 0 }
            if connection >= 9 { reasons.append((connection * 0.6, "与收藏作品的题材相近")) }
            if let profile, !v.creators.isEmpty && !profile.creators.isEmpty {
                if v.creators.isDisjoint(with: profile.creators) {
                    novelty = min(1, topicFit * 1.5) * (1 - profile.returnRate)
                    score += novelty * (3 + input.options.diversity * 12)
                    if novelty > 0.6 { reasons.append((6, "熟悉题材的新作者")) }
                } else {
                    score += 7 * profile.returnRate * min(1, topicFit + 0.2)
                }
            }
            if let profile, book.pageCount > 0, let maxLength = profile.lengths.values.max(), maxLength > 0 {
                score += profile.certainty * 2.5 * profile.lengths[TasteProfile.length(book.pageCount), default: 0] / maxLength
            }
        }
        if let novelty = shared?.novelty, novelty > 0.6 { reasons.append((6, "熟悉题材的新作者")) }
        var positive = shared?.positive ?? 0
        if shared == nil, let profile {
            var negative = reduced(v, profile)
            for (signal, weight) in profile.feedback {
                var match = background.similarity(v, signal)
                if signal.subjects.isEmpty && !v.creators.isDisjoint(with: signal.creators) { match = max(match, 0.78) }
                positive = max(positive, weight * match)
                negative = min(negative, weight * match)
            }
            score += (positive + negative) * (input.mode == .similar ? 0.6 : 1)
        }
        if positive > 5 { reasons.append((positive, "与你喜欢的作品相似")) }
        let ordered = reasons.sorted { a, b in
            if a.0 == b.0 { return a.1 < b.1 }
            return a.0 > b.0
        }
        let labels = ordered.prefix(3).map(\.1)
        let fallback = book.favorites > 0 ? "\(book.favorites) 人收藏" : "探索新作品"
        return Score(card: book, traits: v, score: score, novelty: novelty,
                     reasons: labels.isEmpty ? [fallback] : Array(labels), noise: shared?.value == nil ? jitter(book.id) : 0)
    }

    #if DEBUG && targetEnvironment(simulator) && NHSHELF_DISCOVERY
    @TaskLocal static var observeBatch: (@Sendable (Bool) -> Void)?
    #endif

    func rank(_ pool: [Suggestion], limit: Int, prefix: [Card] = [], collapseEditions: Bool = true) -> [RecommendationChoice] {
        guard limit > 0, !pool.isEmpty, !Task.isCancelled else { return [] }
        #if NHSHELF_DISCOVERY
        let picks = ranked(pool, limit: limit, prefix: prefix, collapse: collapseEditions && input.options.filterEditions)
        #if DEBUG && targetEnvironment(simulator)
        Self.observeBatch?(picks != nil)
        #endif
        if let picks { return Task.isCancelled ? [] : picks }
        #endif
        return legacyRank(pool, limit: limit, prefix: prefix, collapseEditions: collapseEditions)
    }

    func legacyRank(_ pool: [Suggestion], limit: Int, prefix: [Card], collapseEditions: Bool) -> [RecommendationChoice] {
        let profile = TasteProfile(input, base: background)
        var seen = Set<BookID>()
        var rows = [Score]()
        // Score *all* eligible titles from large on-device collections. Keep
        // the most relevant for the more costly pairwise diversity pass.
        func trim() {
            rows.sort { $0.score > $1.score }
            rows.removeLast(rows.count - Self.candidateLimit)
        }
        // Bound transient JSON and cancellation latency for large mounted libraries.
        var start = 0
        while start < pool.count {
            if Task.isCancelled { return [] }
            let end = min(pool.count, start + 256)
            let items = pool[start..<end].filter { seen.insert($0.card.id).inserted }
            start = end
            if items.isEmpty { continue }
            let traits = items.map { BookTraits($0.card, known: input.known) }
            #if NHSHELF_DISCOVERY
            let shared = batch(items, traits: traits, profile: profile)
            #if DISCOVERY_PARITY
            precondition(shared != nil)
            #endif
            #else
            let shared: [Components]? = nil
            #endif
            for i in items.indices {
                if Task.isCancelled { return [] }
                rows.append(score(items[i], traits: traits[i], shared: shared?[i], profile: profile))
                if (input.localOnly || input.seed?.id.onDeviceOnly == true) && rows.count == Self.candidateLimit * 2 { trim() }
            }
        }
        if (input.localOnly || input.seed?.id.onDeviceOnly == true) && rows.count > Self.candidateLimit { trim() }
        var selected = [RecommendationChoice]()
        var counts = Array(repeating: [String: Int](), count: 5)
        var last = Set<String>()
        let diversity = input.options.diversity
        // A single favorite or an explicit seed is a narrow request. Don't
        // diversify past its relevance just to fill the last few positions.
        let breadth: Double = switch input.mode {
        case .similar: 0.26
        case .favorites: 0.18 + 0.94 * profile.certainty
        case .daily: 1
        }
        let strength = breadth * (0.64 + 1.8 * diversity)
        let collapse = collapseEditions && input.options.filterEditions
        var editions = EditionIndex()
        func track(_ v: BookTraits) {
            for i in v.terms.indices {
                for term in v[i] { counts[i][term, default: 0] += 1 }
            }
            last = v.creators
            for i in rows.indices {
                rows[i].closest = max(rows[i].closest, background.similarity(rows[i].traits, v))
            }
        }
        for card in prefix {
            track(BookTraits(card, known: input.known))
            if collapse { editions.insert(card) }
        }
        func penalty(_ row: Score) -> Double {
            let vector = row.traits
            func repetitions(_ i: Int) -> Int { vector[i].map { counts[i][$0] ?? 0 }.max() ?? 0 }
            let a = repetitions(3)
            let immediate = vector.creators.isDisjoint(with: last) ? 0.0 : (input.mode == .similar ? 16.0 : 24.0)
            let repeatCost = Double(a * 5 + max(0, a - 1) * 5 + max(0, a - 2) * 27)
            let combined = Double(min(10, repetitions(4) * 2) + min(8, repetitions(2) * 2))
            var coverage = 0.0, concentration = 0.0, excess = 0.0
            for term in vector.subjects {
                let preference = profile.preference[term, default: 0]
                let used = Double(counts[0][term] ?? 0)
                if used == 0 { coverage += preference }
                concentration += min(1, preference * 2) * min(1, used / 4)
                excess += min(1, preference * 2) * max(0, used - 3)
            }
            let pressure = input.mode == .favorites ? profile.certainty : 0
            let cost = row.closest * (8 + diversity * 23) + min(18, concentration * diversity * (4 + 12 * pressure))
            let bonus = min(10, coverage * (1.5 + 6 * diversity + 2 * pressure)) + (a == 0 && !vector.creators.isEmpty ? 2 : 0)
            let balance = min(25, excess * diversity * 10) * pressure
            return immediate + strength * (repeatCost + combined + cost + balance - bonus)
        }
        while !rows.isEmpty, selected.count < limit {
            if Task.isCancelled { return [] }
            let first = prefix.isEmpty && selected.isEmpty
            var best = 0, high = -Double.infinity
            for i in rows.indices {
                let item = rows[i]
                let jitter = item.noise * diversity * (first ? 3 : 10)
                let value = item.score + jitter + item.novelty * diversity * 8 - (first ? 0 : penalty(item))
                if value > high { best = i; high = value }
            }
            let winner = rows.remove(at: best)
            if collapse {
                if editions.contains(winner.card) { continue }
                editions.insert(winner.card)
            }
            selected.append(RecommendationChoice(card: winner.card, score: high, reasons: winner.reasons))
            track(winner.traits)
        }
        return selected
    }
}
