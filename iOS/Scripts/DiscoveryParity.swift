import Foundation
#if os(iOS)
@testable import NHShelf
#endif

// Same offline shape as RecommendationStudy. Fixed inputs exercise the real ranker,
// including its greedy pass. No accounts, IO other than stdout, or random labels.
#if !os(iOS)
@main
#endif
struct DiscoveryParity {
    #if !os(iOS)
    static func main() throws {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .prettyPrinted, .withoutEscapingSlashes]
        print(String(decoding: try encoder.encode(run()), as: UTF8.self))
    }
    #endif

    static func run() -> [String: [String]] {
        func card(_ id: Int, _ topic: String, _ author: String, _ pages: Int = 24) -> Card {
            let topics = ["rain": 11, "sun": 12, "snow": 13]
            let tags = [Tag(id: topics[topic]!, type: "tag", name: topic),
                        Tag(id: 100 + Int(author.utf8.first!), type: "artist", name: author),
                        Tag(id: 3, type: "tag", name: "sky")]
            return Card(id: .site(id), title: "Test \(id)", cover: .bundled(0),
                        pageCount: pages, favorites: id * 7, tags: tags)
        }
        let seed = card(1, "rain", "A")
        let pool = [Suggestion(card: card(2,"rain","A"), today: 1, week: 2),
                    Suggestion(card: card(3,"rain","A"), today: 2),
                    Suggestion(card: card(4,"rain","B"), week: 1),
                    Suggestion(card: card(5,"sun","A",80), total: 2),
                    Suggestion(card: card(6,"sun","C"), related: true),
                    Suggestion(card: card(7,"snow","D"), today: 3)]
        let base = RecommendationBackground(pool: pool, known: [:])
        var results = [String: [String]]()
        func record(_ name: String, _ input: RecommendationInput) {
            let choices = RecommendationRanker(input: input, background: base)
                .rank(pool + [pool[0]], limit: 6)
            precondition(Set(choices.map { $0.card.id }).count == 6)
            results[name] = choices.map {
                "\($0.card.id.key) \(Int(($0.score * 1000000).rounded())) \($0.reasons.joined(separator: "/"))"
            }
        }
        var input = RecommendationInput(mode: .daily, day: 123)
        record("cold", input)
        input.mode = .similar
        input.seed = seed
        record("similar", input)
        input = RecommendationInput(mode: .favorites, favorites: [seed], day: 123)
        record("favorite", input)
        input.options.variety = 50
        record("diverse", input)
        for strength in [-1.0, 1.0] {
            input.votes = [TasteSignal(card: pool[4].card, strength: strength)]
            record(strength > 0 ? "like" : "skip", input)
        }
        input.votes = [TasteSignal(card: seed, strength: -1, explicitTraits: true)]
        record("less", input)
        let now = Date(timeIntervalSince1970: 1_700_000_000)
        var library = Library()
        var evidence = ReadingEvidence()
        evidence.viewed(1, through: 1, count: 24, now: now)
        evidence.viewed(2, through: 12, count: 24, now: now)
        library.record(seed, page: 12, now: now)
        library[seed.id]?.readingEvidence = evidence
        func profile() -> RecommendationInput {
            library.recommendationInput(now: now, buildingNew: true, profile: .guest)
        }
        precondition(profile().reading.count == 1)
        library.explore.options.learnReading = false
        var session = profile()
        session.day = 123
        precondition(session.reading.isEmpty)
        record("privateReadingOff", session)
        var rich = seed
        rich.tags += [Tag(id: 30, type: "character", name: "north"),
                      Tag(id: 31, type: "parody", name: "coast"), Tag(id: 32, type: "group", name: "blue")]
        var featured = pool[3]
        featured.card.tags += rich.tags.suffix(3)
        let enriched = [featured] + pool.filter { $0.card.id != featured.card.id }
        let context = RecommendationBackground(pool: enriched, known: [:])
        let similarity = RecommendationInput(mode: .similar, seed: rich, day: 123)
        let choices = RecommendationRanker(input: similarity, background: context).rank(enriched, limit: 3)
        results["fiveDimensions"] = choices.map {
            "\($0.card.id.key) \(Int(($0.score * 1000000).rounded())) \($0.reasons.joined(separator: "/"))"
        }
        #if NHSHELF_DISCOVERY
        let slots = AppleCore.chart([(5,true),(7,false),(7,false),(5,false)], offset: 40)
        precondition(slots == [[1,42],[3,44]])
        #endif
        return results
    }
}
