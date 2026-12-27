import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

/// Independent synthetic scenarios. No site calls, private data or hidden labels.
/// Run with Scripts/study.sh. Timings include profile and production filters.
@main
enum RecommendationStress {
    static func card(_ i: Int, theme: Int, author: Int) -> Card {
        let labels = [
            Tag(id: 17, type: "tag", name: "共同标签"),
            Tag(id: 100 + theme, type: "tag", name: "主题\(theme)"),
            Tag(id: 200 + theme, type: "tag", name: "类别\(theme)"),
            Tag(id: 300 + i % 17, type: "tag", name: "场景\(i % 17)"),
            Tag(id: 400 + i % 29, type: "tag", name: "元素\(i % 29)"),
            Tag(id: 500 + i % 35, type: "parody", name: "原作\(i % 35)"),
            Tag(id: 1_000 + author, type: "artist", name: "作者\(author)"),
            Tag(id: 29963, type: "language", name: "chinese")
        ]
        return Card(id: .site(i), title: "收藏与候选 \(i) [Digital]", original: "原题 \(i)",
                    cover: .bundled(0), pageCount: 20 + i % 51, favorites: (i * 127) % 3333,
                    tagIDs: labels.map(\.id), tags: labels)
    }
    static func top(_ favorites: [Card], _ pool: [Suggestion], size: Int = 12, variety: Int = 20) -> [Card] {
        var input = RecommendationInput(mode: .favorites, favorites: favorites)
        input.day = 740_000
        input.options.variety = variety
        let background = RecommendationBackground(pool: pool, known: [:])
        let chosen = RecommendationRanker(input: input, background: background).rank(pool, limit: size)
        precondition(chosen.count == size && Set(chosen.map(\.card.id)).count == size)
        precondition(chosen.allSatisfy { $0.score.isFinite && !$0.reasons.isEmpty && !$0.reasons.joined().contains("\u{1f}") })
        return chosen.map(\.card)
    }
    static func main() throws {
        var shelf = Library()
        for n in 1...5000 {
            shelf.markFavorite(card(n, theme: n % 8, author: n % 320), true, now: Date(timeIntervalSince1970: Double(n)))
        }
        shelf.explore.select(.favorites)
        let pool = (10000..<10420).map { i in
            Suggestion(card: card(i, theme: i % 13, author: i % 362), today: i % 23, week: i % 33)
        }
        let start = ContinuousClock.now
        let input = shelf.recommendationInput(now: Date(), buildingNew: true, profile: .account(1))
        let ready = ContinuousClock.now
        let filtered = input.eligible(pool)
        let prepared = ContinuousClock.now
        let background = RecommendationBackground(pool: pool, known: input.known)
        let ranked = RecommendationRanker(input: input, background: background).rank(filtered, limit: 12)
        let end = ContinuousClock.now
        precondition(input.favorites.count == 5000 && filtered.count == 420 && ranked.count == 12)
        print("5000 本收藏 · 420 个候选 · Top 12")
        print("读取偏好 \(start.duration(to: ready)) · 过滤 \(ready.duration(to: prepared)) · 排序 \(prepared.duration(to: end)) · 合计 \(start.duration(to: end))")

        let regular = (0..<216).map { card($0, theme: $0 % 3, author: $0 % 37) }
        let new = (300..<324).map { card($0, theme: 4, author: $0 % 37) }
        let small = (600..<611).map { card($0, theme: $0 % 2, author: $0 % 7) }
        let growing = [card(611, theme: 1, author: 10)] + small
        let skew = (11000..<11288).map { i in
            Suggestion(card: card(i, theme: i % 4, author: i < 11220 ? 1 : i % 46 + 2))
        }
        let varied = top(regular, skew)
        let first = varied.filter { $0.author == "作者1" }.count
        let authors = Set(varied.compactMap(\.author)).count
        print("同一作者占候选 220/288 · 入选 \(first)/12 · 共 \(authors) 位作者")
        precondition(first <= 5 && authors >= 6)
        var before = 0, after = 0, retained = 0, broad = 0, focused = 0
        for offset in 0..<16 {
            let items = (0..<200).map { index in
                Suggestion(card: card(20_000 + offset * 211 + index, theme: index % 7, author: (index + 3 * offset) % 57))
            }
            before += top(regular + new, items).filter { $0.tagIDs.contains(104) }.count
            after += top(new + regular, items).filter { $0.tagIDs.contains(104) }.count
            let existing = Set(top(small, items).map(\.id))
            retained += existing.intersection(top(growing, items).map(\.id)).count
            func topics(_ variety: Int) -> Int {
                Set(top(regular + new, items, size: 20, variety: variety).flatMap(\.tagIDs).filter { (100..<200).contains($0) }).count
            }
            focused += topics(0)
            broad += topics(50)
        }
        print("同样的 240 本收藏，其中 24 本同主题作品从最早移到最近 · 命中 \(before)/192 → \(after)/192")
        print("11 → 12 本收藏保留 \(retained)/192 · 探索 0% → 50% 的每 20 本覆盖主题均值 \(Double(focused)/16) → \(Double(broad)/16)")
        precondition(after > before && retained >= 125 && broad >= focused)
    }
}
