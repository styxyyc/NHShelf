import Foundation

enum ExploreMode: String, CaseIterable, Codable, Sendable, Identifiable {
    case daily, favorites, similar
    var id: String { rawValue }
    var title: String {
        switch self {
        case .daily: "今日推荐"
        case .favorites: "根据收藏"
        case .similar: "相似作品"
        }
    }
    var icon: String {
        switch self {
        case .daily: "sun.max"
        case .favorites: "heart"
        case .similar: "books.vertical"
        }
    }
}

enum ExploreLanguage: String, CaseIterable, Codable, Sendable {
    case automatic = "自动", any = "不限", chinese = "仅中文", japanese = "仅日文", english = "仅英文"
    var target: String? {
        switch self {
        case .automatic, .any: nil
        case .chinese: "中文"
        case .japanese: "日文"
        case .english: "英文"
        }
    }
    static func identifier(for language: String?) -> Int? {
        switch language {
        case "中文": 29963
        case "日文": 6346
        case "英文": 12227
        default: nil
        }
    }
}

struct ExplorePreferences: Codable, Hashable, Sendable {
    var size = 12
    var variety = 20
    var language: ExploreLanguage = .automatic
    var learnReading = true
    var filterEditions = true
    var excluded: [String] = []
    var diversity: Double { Double(min(50, max(0, variety))) / 100 }
    var batchSize: Int { min(24, max(1, size)) }
}

struct Suggestion: Sendable {
    var card: Card
    var today = 0
    var week = 0
    var total = 0
    var related = false

    mutating func merge(_ other: Self) {
        func better(_ a: Int, _ b: Int) -> Int { a <= 0 || (b > 0 && b < a) ? b : a }
        today = better(today, other.today)
        week = better(week, other.week)
        total = better(total, other.total)
        related = related || other.related
        if other.card.tags.count > card.tags.count { card.tags = other.card.tags }
        if card.tagIDs.isEmpty { card.tagIDs = other.card.tagIDs }
        if card.mediaID == nil { card.mediaID = other.card.mediaID }
        if card.favorites == 0 && card.hasFavoriteCount != true {
            card.favorites = other.card.favorites
            card.hasFavoriteCount = other.card.hasFavoriteCount
        }
    }
}

struct TasteSignal: Sendable {
    let card: Card
    let strength: Double
    var explicitTraits = false
    static func decay(from date: Date, at now: Date, halfLife: Double) -> Double {
        pow(0.5, max(0, now.timeIntervalSince(date)) / (86_400 * halfLife))
    }
}

struct RecommendationInput: Sendable {
    var mode: ExploreMode
    var seed: Card?
    var favorites: [Card] = []
    var reading: [TasteSignal] = []
    var votes: [TasteSignal] = []
    var reducedLanguages = Set<String>()
    var options = ExplorePreferences()
    var round = 0
    var day = 0
    var localOnly = false
    var omitted = Set<BookID>()
    var confirmedWorks = [String: String]()
    var omittedKeys = Set<String>()
    var previousDay = Set<BookID>()
    var editions: [Card] = []
    var known: [Int: Tag] = [:]

    var preferredLanguage: String? {
        guard options.language == .automatic else { return options.language.target }
        if mode == .similar, let language = seed?.languages.first { return language }
        var counts = [String: Double]()
        for (i, card) in favorites.enumerated() {
            for language in card.languages where ExploreLanguage.identifier(for: language) != nil {
                counts[language, default: 0] += 1 + 0.5 * exp(-Double(i) / 45)
            }
        }
        return counts.keys.sorted().max { counts[$0, default: 0] < counts[$1, default: 0] }
    }
}

struct RecommendationChoice: Sendable {
    let card: Card
    let score: Double
    let reasons: [String]
}

extension Card {
    var feedbackTraits: [Tag] {
        tagSections.flatMap(\.tags).filter { tag in
            BookTraits.types.contains(tag.type) || (id.onDeviceOnly && ["series", "category", "publisher"].contains(tag.type))
        }
    }
}

struct BookTraits: Sendable {
    static let types = ["tag", "character", "parody", "artist", "group"]
    static let labels = ["标签", "角色", "原作", "作者", "组别"]
    var terms = [Set<String>](repeating: [], count: 5)
    var subjects: Set<String> { terms[0] }
    var creators: Set<String> { terms[3] }
    subscript(_ index: Int) -> Set<String> { terms[index] }
    static func normalized(_ text: String) -> String {
        text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
    }

    init(_ card: Card, known: [Int: Tag]) {
        var seen = Set<Int>()
        func add(_ tag: Tag) {
            guard seen.insert(tag.id).inserted else { return }
            let type: String
            if card.id.onDeviceOnly {
                type = switch tag.type {
                case "series": "parody"
                case "category": "tag"
                case "publisher": "group"
                default: tag.type
                }
            } else { type = tag.type }
            guard let i = Self.types.firstIndex(of: type) else { return }
            let token = Self.normalized(tag.name)
            if !token.isEmpty { terms[i].insert(token) }
        }
        for tag in card.tags { add(tag) }
        for id in card.tagIDs where id > 0 && !seen.contains(id) && Tag.languageNames[id] == nil {
            if let tag = known[id] { add(tag) }
            // A partial remote listing can match the same numeric label in another
            // listing. Don't show opaque IDs as explanations or send them as text.
            else { terms[0].insert("\u{1f}\(id)") }
        }
    }
    static func opaque(_ term: String) -> Bool { term.first == "\u{1f}" }

    func linked(to seed: Self) -> Bool {
        for i in 1...4 where !terms[i].isDisjoint(with: seed[i]) { return true }
        let ordinary = seed.subjects.filter { !Self.opaque($0) }
        return !ordinary.isEmpty && subjects.intersection(ordinary).count >= min(2, ordinary.count)
    }
}

/// Require independent evidence for editions. A series name, author or page
/// count alone cannot collapse two volumes. No image downloads for comparison.
struct EditionIndex: Sendable {
    private struct Key: Sendable {
        private static let annotation = try? NSRegularExpression(
            pattern: #"\s*[\[\(【](?:english|chinese|japanese|translated|digital|中文|汉化|漢化|日文|英文|翻譯|翻译)[\]\)】]\s*"#)
        private static let part = try? NSRegularExpression(
            pattern: #"(?:vol\.?|chapter|ch\.?|part|第)\s*[0-9一二三四五六七八九十]+|\d+\s*(?:巻|卷|话|話|冊|册)|\b\d+\s*$"#)
        var titles: Set<String>
        var artists: Set<String>
        var groups: Set<String>
        var count: Int
        var volume: String?
        var media: String?
        init(_ card: Card) {
            func clean(_ raw: String) -> String {
                var text = raw.lowercased().precomposedStringWithCompatibilityMapping
                if let annotation = Self.annotation, text.contains("[") || text.contains("(") || text.contains("【") {
                    text = annotation.stringByReplacingMatches(in: text, range: NSRange(text.startIndex..., in: text), withTemplate: " ")
                }
                return text.split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
            }
            let label = clean(card.title)
            titles = Set([label, card.original.map(clean)].compactMap { $0 }.filter {
                $0.count >= 2 && !$0.hasPrefix("#")
            })
            artists = Set(card.tags.filter { $0.type == "artist" }.map { BookTraits.normalized($0.name) })
            groups = Set(card.tags.filter { $0.type == "group" }.map { BookTraits.normalized($0.name) })
            count = card.pageCount
            if let match = Self.part?.firstMatch(in: label, range: NSRange(label.startIndex..., in: label)),
               let range = Range(match.range, in: label) { volume = String(label[range]) }
            media = card.mediaID.flatMap { $0.isEmpty || $0 == "0" ? nil : $0 }
        }

        func matches(_ other: Key) -> Bool {
            if let volume, let second = other.volume, volume != second { return false }
            if !artists.isEmpty && !other.artists.isEmpty && artists.isDisjoint(with: other.artists) { return false }
            if let media, media == other.media { return true }
            guard !titles.isDisjoint(with: other.titles), count > 0, count == other.count,
                  volume == other.volume else { return false }
            if !artists.isDisjoint(with: other.artists) { return true }
            return artists.isEmpty && other.artists.isEmpty && !groups.isDisjoint(with: other.groups)
        }
    }

    static func conflicts(_ items: [Suggestion]) -> [[Int]] {
        let keys = items.map { Key($0.card) }
        var titles = [String: [Int]](), media = [String: [Int]]()
        var result = Array(repeating: [Int](), count: keys.count)
        for (i, key) in keys.enumerated() {
            var possible = Set(key.titles.flatMap { titles[$0] ?? [] })
            if let id = key.media {
                possible.formUnion(media[id] ?? [])
                media[id, default: []].append(i)
            }
            for j in possible where key.matches(keys[j]) {
                result[i].append(j)
                result[j].append(i)
            }
            for title in key.titles { titles[title, default: []].append(i) }
        }
        return result
    }

    static func part(of card: Card) -> String? { card.volume ?? Key(card).volume }

    static func differentParts(_ a: Card, _ b: Card) -> Bool {
        guard let x = part(of:a), let y = part(of:b) else { return false }
        return x != y
    }

    private var index = [String: [Key]]()
    private var media = [String: [Key]]()
    init(_ books: [Card] = []) {
        for card in books { insert(card) }
    }
    mutating func insert(_ card: Card) {
        let k = Key(card)
        if let id = k.media { media[id, default: []].append(k) }
        for title in k.titles { index[title, default: []].append(k) }
    }
    func contains(_ card: Card) -> Bool {
        let k = Key(card)
        if let id = k.media, media[id]?.contains(where: k.matches) == true { return true }
        return k.titles.contains { index[$0]?.contains(where: k.matches) == true }
    }
}

extension RecommendationInput {
    /// Apply eligibility separately from ranking, so offline ranking studies
    /// can pass a common, already selected set of candidates.
    func eligible(_ pool: [Suggestion], keeping prefix: [Card] = []) -> [Suggestion] {
        let blocked = Set(options.excluded.map(BookTraits.normalized).filter { !$0.isEmpty })
        let reserved = omitted.union(prefix.map(\.id))
        let seedTraits = seed.map { BookTraits($0, known: known) }
        let lookup = options.filterEditions ? EditionIndex(editions + prefix + [seed].compactMap { $0 }) : nil
        var seen = Set<BookID>()
        var represented = Set<String>()
        if options.filterEditions, !confirmedWorks.isEmpty {
            for id in reserved { if let key = confirmedWorks[id.key] { represented.insert(key) } }
            if let seed, let key = confirmedWorks[seed.id.key] { represented.insert(key) }
            for id in omittedKeys { if let key = confirmedWorks[id] { represented.insert(key) } }
        }
        // Preserve first occurrence before checking language, localized tags or editions.
        let candidates: [Suggestion]
        #if NHSHELF_DISCOVERY
        if !localOnly, !pool.isEmpty, pool.allSatisfy({ $0.card.id.remote != nil }),
           let slots = AppleCore.page(pool.map { item in
               let id = item.card.id
               return AppleCore.DiscoveryRow(id: id.key, hidden: id == seed?.id || reserved.contains(id) ||
                                             omittedKeys.contains(id.key))
           }) {
            candidates = slots.map { pool[$0[0]] }
        } else {
            candidates = pool.filter { keep($0.card.id) }
        }
        #else
        candidates = pool.filter { keep($0.card.id) }
        #endif
        func keep(_ id: BookID) -> Bool {
            id != seed?.id && seen.insert(id).inserted && !reserved.contains(id) && !omittedKeys.contains(id.key)
        }
        return candidates.filter { item in
            let card = item.card
            if let required = options.language.target, !card.languages.contains(required) { return false }
            if !blocked.isEmpty {
                guard card.tagsComplete, !card.tags.isEmpty else { return false }
                for tag in card.tags {
                    let name = BookTraits.normalized(tag.name)
                    if blocked.contains(name) || blocked.contains("\(tag.type):\(name)") ||
                        blocked.contains(BookTraits.normalized(tag.localized)) { return false }
                }
            }
            if mode == .similar {
                guard let seedTraits, item.related || BookTraits(card, known: known).linked(to: seedTraits) else { return false }
            }
            if lookup?.contains(card) == true { return false }
            if options.filterEditions, let key = confirmedWorks[card.id.key] { return represented.insert(key).inserted }
            return true
        }
    }
}
