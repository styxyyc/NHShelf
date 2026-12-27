import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

enum RecommendationSamples {
    static func card(_ n: Int, topic: Int? = nil, creator: Int? = nil, language: Int = 29963) -> Card {
        let theme = topic ?? (n % 4), author = creator ?? (n % 9)
        let tags = [
            Tag(id: 50_000 + theme, type: "tag", name: "题材\(theme)", count: 400),
            Tag(id: 51_000 + theme, type: "tag", name: "线索\(theme)", count: 64),
            Tag(id: 53_000 + author, type: "artist", name: "作者\(author)", count: 150),
            Tag(id: language, type: "language", name: Tag.languageNames[language] ?? "korean")
        ]
        return Card(id: .site(n), title: "书目 \(n)", cover: .bundled(n % 12), pageCount: 40, favorites: n % 100,
                    tagIDs: tags.map(\.id), tags: tags)
    }
    static func shelf() -> Library {
        var state = Library()
        for n in 1...12 {
            state.markFavorite(card(n, topic: n % 3), true, now: Date(timeIntervalSince1970: Double(n)))
        }
        state.explore.options.size = 6
        state.lastTab = HomeTab.explore.rawValue
        return state
    }
}

extension Checks {
    static func recommendationRules() throws {
        let now = Date(timeIntervalSince1970: 1_797_000_000)
        func card(_ n: Int) -> Card { RecommendationSamples.card(n) }
        let day = Exploration.localDay(now, zone: .gmt)
        let one = RecommendationRanker.chart(1)
        let heat = RecommendationRanker.dailyHeat(today: 1, week: 1)
        try check(one == 1 && abs(heat - (36 + 21 - 21 * 0.65)) < 0.001, "discount double chart credit")
        try check(RecommendationRanker.dailyHeat(today: 0, week: 0) == 0, "missing ranks are neutral")
        var evidence = ReadingEvidence()
        evidence.viewed(1, through: 1, count: 4, now: now)
        try check(evidence.signal(card(1), at: now) == nil, "opening a four-page title isn't reading it")
        evidence.viewed(4, through: 4, count: 4, now: now)
        try check(evidence.signal(card(1), at: now) == nil, "jump to last page isn't reading through")
        evidence = ReadingEvidence()
        for i in 1...9 { evidence.viewed(i, through: i, count: 40, now: now) }
        try check(evidence.signal(card(1), at: now) == nil, "22.5 percent")
        evidence.viewed(10, through: 10, count: 40, now: now)
        try check(evidence.signal(card(1), at: now)?.strength == 0.25, "quarter read")
        let half = now.addingTimeInterval(14 * 86400)
        try check(evidence.signal(card(1), at: half)?.strength == 0.125, "reading half life")
        var state = Library()
        state.record(card(1), page: 10, now: now)
        state[card(1).id]?.readingEvidence = evidence
        state.markFavorite(card(2), true)
        state.markFavorite(card(3), true)
        state.markFavorite(card(3), false)
        state.update(card(4)) { $0.downloaded = true }
        state.update(card(5)) { $0.downloaded = true }
        state.forgetCopy(.site(5))
        state.update(card(6)) { $0.laterAt = now }
        state.transfers = [Transfer(card: card(7))]
        state.record(card(8), page: 40)
        state.explore.deck = Deck(cards: [card(9), card(10), card(11), card(12)])
        state.explore.react(.block, now: now)
        state.explore.react(.skip, now: now)
        state.explore.deck.move(1)
        state.explore.react(.like, now: now)
        state.explore.deck.move(1)
        state.explore.displayed(.site(12), day: Exploration.localDay(now))
        let votes = state.explore.signals(at: now.addingTimeInterval(30 * 86_400))
        try check(votes.count == 2 && Set(votes.map(\.strength)) == [-0.5, 0.5], "votes decay and blocks don't train")
        try check(state.explore.feedback["site-12"] == nil, "exposure is not a negative vote")
        let pool = (1...14).map { Suggestion(card: card($0)) }
        var input = state.recommendationInput(now: now, buildingNew: false, profile: .account(12), pending: [.site(13)])
        try check(input.eligible(pool).map(\.card.id) == [.site(1), .site(14)] && input.reading.count == 1, "production exclusions")
        state.explore.options.learnReading = false
        state.explore.select(.favorites)
        input = state.recommendationInput(now: half, buildingNew: false, profile: .account(12))
        try check(input.reading.isEmpty && input.eligible(pool).contains { $0.card.id == .site(12) }, "exposure ends after 14 local days")
        input.options.language = .english
        try check(input.eligible(pool).isEmpty, "only English")
        input.options.language = .automatic
        input.options.excluded = ["ArTiSt:作者5"]
        var unresolved = card(19)
        unresolved.tags = []
        try check(input.eligible([Suggestion(card: card(14)), Suggestion(card: unresolved)]).isEmpty, "qualified exclusion fails closed")
        var duplicate = RecommendationSamples.card(200, creator: 1)
        duplicate.title = "夏日 [English]"
        duplicate.original = "夏日"
        var alternate = RecommendationSamples.card(201, creator: 1, language: 12227)
        alternate.title = "夏日 [中文]"
        let versions = EditionIndex([duplicate])
        try check(versions.contains(alternate), "same title, pagination and credited artist")
        alternate.title = "夏日 2"
        alternate.original = "夏日"
        try check(!versions.contains(alternate), "never fold a distinct volume")
        alternate.title = "夏日"
        alternate.tags = RecommendationSamples.card(201, creator: 3).tags
        try check(!versions.contains(alternate), "conflicting artists")
        var seedOnly = RecommendationInput(mode: .similar, seed: card(100))
        let unrelated = Suggestion(card: card(101), today: 1, week: 1)
        var related = unrelated
        related.related = true
        try check(seedOnly.eligible([unrelated]).isEmpty && seedOnly.eligible([related]).count == 1, "a chart alone cannot match a seed")
        seedOnly.favorites = [card(101)]
        let matches = seedOnly.eligible(pool)
        try check(!matches.isEmpty && matches.allSatisfy { $0.card.id.remote! % 4 == 0 || $0.card.id.remote! % 9 == 1 },
                  "explicit seed wins against unrelated favorites")
        var old = Exploration()
        old.deck = Deck(cards: (1...5).map(card), batch: 2, issuedDay: day)
        old.displayed(.site(1), day: day)
        old.deck.move(1)
        old.displayed(.site(2), day: day)
        old.deck.move(-1)
        old.select(.favorites)
        try check(old.deck.cards.isEmpty, "separate source storage")
        old.select(.similar, seed: card(1))
        old.deck = Deck(cards: [card(4)])
        old.select(.similar, seed: card(2))
        try check(old.deck.cards.isEmpty && old.previous == nil, "switching seeds retires previous queue")
        old.select(.daily)
        try check(old.deck.index == 0 && old.deck.lastShown == 1 && old.lastSeed?.id == .site(2), "preserve review cursor")
        try check(old.omitted(on: day, newBatch: false, reserveOtherModes: false) == ["site-1","site-2"], "no prefetched exposure")
        try check(old.omitted(on: day + 1, newBatch: true, reserveOtherModes: true) == ["site-1","site-2"], "new day frees unseen daily cards")
        let encoded = try JSONEncoder().encode(old)
        let reopened = try JSONDecoder().decode(Exploration.self, from: encoded)
        try check(reopened.deck == old.deck && reopened.lastSeed == old.lastSeed, "saved sources survive relaunch")
        let legacy = #"{"deck":{"cards":[],"index":0,"batch":1},"feedback":{"site-3":"block"}}"#
        let migrated = try JSONDecoder().decode(Exploration.self, from: Data(legacy.utf8))
        try check(migrated.feedback["site-3"] == .block && migrated.options == ExplorePreferences(), "old feedback migrates")

        var specific = Exploration()
        specific.deck = Deck(cards: [card(20)])
        specific.react(.skip, lessTagIDs: [], now: now)
        try check(specific.signals(at: now).isEmpty &&
                  specific.omitted(on: day, newBatch: false, reserveOtherModes: false).contains("site-20"),
                  "only-this-work never downranks the author or subject")
        let author = card(20).tags[2]
        specific.react(.skip, lessTagIDs: [author.id, 29963, 999999], now: now)
        let savedVote = try JSONDecoder().decode(Exploration.self, from: JSONEncoder().encode(specific))
        let targeted = savedVote.signals(at: now)
        try check(targeted.count == 1 && targeted[0].explicitTraits && targeted[0].card.tags == [author]
                  && targeted[0].card.tagIDs == [author.id], "only explicitly selected author persists")
        let candidates = [Suggestion(card: RecommendationSamples.card(101, topic: 9, creator: 2)),
                          Suggestion(card: RecommendationSamples.card(102, topic: 0, creator: 3))]
        let background = RecommendationBackground(pool: candidates, known: [:])
        func score(_ match: Suggestion, with votes: [TasteSignal]) -> Double {
            let input = RecommendationInput(mode: .daily, votes: votes)
            return RecommendationRanker(input: input, background: background).rank([match], limit: 1).first?.score ?? 0
        }
        try check(score(candidates[0], with: targeted) < score(candidates[0], with: []) - 25 &&
                  score(candidates[1], with: targeted) == score(candidates[1], with: []),
                  "less by author affects that author, not a different author with the same topics")
        specific.undo("site-20")
        try check(specific.feedback.isEmpty && specific.signals(at: now).isEmpty, "undo scoped vote")
    }
}
