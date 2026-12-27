import Foundation

struct RecommendationPage: Codable, Sendable {
    let page: ShelfPage
    let fetched: Date

    func fresh(_ feed: Feed, now: Date) -> Bool {
        let age = now.timeIntervalSince(fetched)
        guard age >= 0 else { return false }
        switch feed {
        case .chart(.today, _):
            return age < 4 * 3600 && Exploration.localDay(now) == Exploration.localDay(fetched)
        case .chart(.week, _), .topic(_, false): return age < 12 * 3600
        default: return age < 24 * 3600
        }
    }
}

struct RecommendationSource: Hashable, Sendable {
    let feed: Feed
    var page = 1

    var cacheName: String? {
        let key: String
        switch feed {
        case .chart(let chart, let language): key = "\(chart.rawValue)-\(language ?? 0)"
        case .topic(let id, let popular): key = "topic-\(id)-\(popular ? 1 : 0)"
        case .related(let id): key = "related-\(id)"
        default: return nil
        }
        return "rec-\(key)-\(page).json"
    }

    func suggestion(_ card: Card, at offset: Int, stale: Bool, position: Int? = nil) -> Suggestion {
        var item = Suggestion(card: card)
        if case .related = feed { item.related = true }
        if !stale, case .chart(let chart, let language) = feed {
            let rank = position ?? ((max(1, page) - 1) * (language == nil ? 25 : 40) + offset + 1)
            switch chart {
            case .today: item.today = rank
            case .week: item.week = rank
            case .month: break
            case .all: item.total = rank
            }
        }
        return item
    }
}

extension DiskShelf {
    func cachedRecommendation(_ source: RecommendationSource, now: Date) -> RecommendationPage? {
        guard let key = source.cacheName,
              let bytes = try? Data(contentsOf: paths.lists.appendingPathComponent(key)), bytes.count <= Limits.apiBytes,
              let value = try? JSONDecoder().decode(RecommendationPage.self, from: bytes),
              (0..<(7 * 86_400)).contains(now.timeIntervalSince(value.fetched)) else { return nil }
        return value
    }

    func saveRecommendation(_ result: RecommendationPage, for source: RecommendationSource) {
        guard privacy.ticket != nil else { return }
        guard !Task.isCancelled, let key = source.cacheName, !result.page.items.isEmpty,
              let bytes = try? JSONEncoder().encode(result) else { return }
        try? bytes.write(to: paths.lists.appendingPathComponent(key), options: .atomic)
        let fm = FileManager.default
        guard let files = try? fm.contentsOfDirectory(at: paths.lists,
                                includingPropertiesForKeys: [.contentModificationDateKey]) else { return }
        let recommendations = files.filter { $0.lastPathComponent.hasPrefix("rec-") }
        if recommendations.count > 64 {
            let ordered = recommendations.map { url in
                (url, (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? .distantPast)
            }.sorted { $0.1 > $1.1 }
            for (url, _) in ordered.dropFirst(56) { try? fm.removeItem(at: url) }
        }
    }
}
