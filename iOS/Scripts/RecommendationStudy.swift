import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

/// Offline-only adapter for a user-supplied cases.json. This program never
/// opens benchmark labels or reference rankings. It is not an application target.
@main
struct RecommendationStudy {
    struct Example: Decodable {
        let caseId: Int
        let favorites: [Row]
        let seeds: [Row]
        let candidates: [Row]
    }

    struct Row: Decodable {
        let id, pages, likes: Int
        let hasVoteCount: Bool
        let tags: [String: [String]]
        let today, week, total: Int?
        let related: Bool?
    }

    struct Output: Encodable {
        let caseId: Int
        let daily, favorites, similarA, similarB: [Int]
    }

    struct Adapter {
        var tags = [String: Int]()
        mutating func book(_ row: Row) -> Card {
            var labels = [Tag]()
            for kind in row.tags.keys.sorted() {
                for name in row.tags[kind] ?? [] {
                    let unique = kind + "\u{1e}" + name
                    let id = tags[unique] ?? (1_000_000 + tags.count)
                    tags[unique] = id
                    labels.append(Tag(id: id, type: kind, name: name))
                }
            }
            var card = Card(id: .site(row.id), title: "", cover: .bundled(0), pageCount: row.pages,
                            favorites: row.likes, tagIDs: labels.map(\.id), tags: labels)
            #if !LEGACY
            card.hasFavoriteCount = row.hasVoteCount || row.likes > 0
            #endif
            return card
        }
    }

    static func run(_ example: Example) throws -> Output {
        var adapter = Adapter()
        let favorites = example.favorites.map { adapter.book($0) }
        let seeds = example.seeds.map { adapter.book($0) }
        guard seeds.count == 2 else { throw ShelfError.invalidResponse }
        #if LEGACY
        let pool = example.candidates.map { adapter.book($0) }
        struct Generator: RandomNumberGenerator {
            var state: UInt64 = 0x741d919b
            mutating func next() -> UInt64 {
                state = state &* 6364136223846793005 &+ 1442695040888963407
                return state
            }
        }
        var random = Generator()
        func pick(_ sources: [Card]) -> [Int] {
            var explore = Exploration()
            explore.replace(with: pool.shuffled(using: &random), avoiding: [], favorites: sources)
            return explore.deck.cards.prefix(12).compactMap(\.id.remote)
        }
        return Output(caseId: example.caseId, daily: pick([]), favorites: pick(favorites),
                      similarA: pick([seeds[0]]), similarB: pick([seeds[1]]))
        #else
        let pool = example.candidates.map { row in
            Suggestion(card: adapter.book(row), today: row.today ?? 0, week: row.week ?? 0,
                       total: row.total ?? 0, related: row.related ?? false)
        }
        let population = RecommendationBackground(pool: pool, known: [:])
        func pick(_ mode: ExploreMode, seed: Card? = nil) throws -> [Int] {
            var input = RecommendationInput(mode: mode, seed: seed, favorites: favorites)
            var calendar = Calendar(identifier: .gregorian)
            calendar.timeZone = TimeZone(secondsFromGMT: 28_800) ?? .gmt
            let now = calendar.date(from: DateComponents(year: 2026, month: 12, day: 14, hour: 8))!
            input.day = calendar.ordinality(of: .day, in: .era, for: now)!
            let ranker = RecommendationRanker(input: input, background: population)
            let results = ranker.rank(pool, limit: 12, collapseEditions: false)
            guard results.count == 12 && results.allSatisfy({ !$0.reasons.isEmpty && $0.score.isFinite }) else {
                throw ShelfError.invalidResponse
            }
            return results.compactMap(\.card.id.remote)
        }
        return try Output(caseId: example.caseId, daily: pick(.daily), favorites: pick(.favorites),
                          similarA: pick(.similar, seed: seeds[0]), similarB: pick(.similar, seed: seeds[1]))
        #endif
    }

    static func main() throws {
        guard CommandLine.arguments.count == 3 else { throw ShelfError.invalidQuery }
        let url = URL(fileURLWithPath: CommandLine.arguments[1])
        let output = URL(fileURLWithPath: CommandLine.arguments[2])
        let examples = try JSONDecoder().decode([Example].self, from: Data(contentsOf: url))
        let start = ContinuousClock.now
        let rows = try examples.map(run)
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        try encoder.encode(rows).write(to: output, options: .withoutOverwriting)
        print("\(rows.count) 组，每组 4 份 Top 12 · 仅排序与输入转换耗时 \(start.duration(to: .now))")
    }
}
