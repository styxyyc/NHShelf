import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    @MainActor static func rankings() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let disk = DiskShelf(paths: paths)
        func row(_ id: Int, hidden: Bool = false) -> String {
            #"{"id":\#(id),"english_title":"Book \#(id)","thumbnail":"galleries/\#(id)/thumb.webp","num_pages":10,"blacklisted":\#(hidden),"tag_ids":[29963]}"#
        }
        func listing(_ rows: [String], size: Int = 4) -> String {
            #"{"result":[\#(rows.joined(separator: ","))],"num_pages":2,"per_page":\#(size),"total":8}"#
        }
        let first = listing([row(1), row(2, hidden: true), row(3), row(1)])
        let next = listing([row(3), row(6), row(7), row(8)])
        let scripted = ScriptedHTTP([first, next, listing([row(10)]), listing([row(20)]), listing([row(30)])])
        let api = SiteCatalog(http: scripted)
        let store = ShelfStore(profile: .guest, service: api, disk: disk, library: Library())
        let today = Feed.chart(.today, language: nil)
        let result = Results()
        await result.fetch(today, in: store, reset: true)
        try check(result.page == 1 && result.pages == 2 && result.cards.map(\.id) == [.site(1), .site(3)] &&
                  result.ranks == [.site(1): 1, .site(3): 3], "server ranks survive blocked and duplicate rows")
        await result.fetch(today, in: store)
        await result.fetch(today, in: store)
        try check(result.page == 2 && result.cards.map(\.id) == [1,3,6,7,8].map(BookID.site) &&
                  result.cards.compactMap { result.ranks[$0.id] } == [1,3,6,7,8], "preserve ranks across changing pages")
        let suggested = RecommendationSource(feed: today).suggestion(result.cards[1], at: 1, stale: false,
                                                                      position: result.ranks[.site(3)])
        try check(suggested.today == 3, "recommendation reasons and visible positions agree after exclusions")
        result.filter.language = "中文"
        await result.resolve(in: store)
        try check(await scripted.calls.count == 2 && result.cards.allSatisfy { $0.languages == ["中文"] },
                  "language filtering on identified titles performs no additional requests")
        result.filter.keyword = "6"
        let visible = result.filter.results(result.cards, in: store.library)
        try check(visible.count == 1 && visible.first.flatMap { result.ranks[$0.id] } == 6, "a filtered title keeps its position")
        let saved = await disk.cached(today)
        try check(saved?.items.count == 2 && saved?.ranks?[.site(3)] == 3, "only the complete first page goes to disk")
        try check(await disk.cached(.chart(.month, language: nil)) == nil, "an unseen chart never gets a different period")
        for (chart, leader) in [(Chart.week, 10), (.month, 20), (.all, 30)] {
            let feed = Feed.chart(chart, language: nil)
            let target = Results()
            await target.fetch(feed, in: store, reset: true)
            try check(target.ranks == [.site(leader): 1], "period-specific positions")
            try check(await disk.cached(feed)?.ranks == target.ranks, "independent period on disk")
            _ = try await api.list(feed, page: 1)
        }
        let calls = await scripted.calls
        let sorts = calls.compactMap { call in
            call.url.flatMap { URLComponents(url: $0, resolvingAgainstBaseURL: false) }?
                .queryItems?.first(where: { $0.name == "sort" })?.value
        }
        try check(sorts == ["popular-today", "popular-today", "popular-week", "popular-month", "popular"],
                  "all four sorts, no extra request on a rapid revisit or past the final page")
        try check(calls.allSatisfy { $0.url?.path.hasSuffix("/search") == true }, "full charts use paginated search")
        let offline = ShelfStore(profile: .guest, service: SiteCatalog(http: ScriptedHTTP([])), disk: disk, library: Library())
        let restored = Results()
        await restored.fetch(today, in: offline, reset: true)
        try check(restored.error != nil && restored.page == 0 && restored.ranks == saved?.ranks &&
                  restored.cards == saved?.items, "offline cached page retains its labels and can retry")
        let cachedFiles = try FileManager.default.contentsOfDirectory(at: paths.lists, includingPropertiesForKeys: nil)
        for file in cachedFiles {
            try FileManager.default.setAttributes([.modificationDate: Date().addingTimeInterval(-2 * 86400)], ofItemAtPath: file.path)
        }
        try check(await disk.cached(today) == nil, "yesterday's rank is not today's")
        try await disk.clearLists()
        try check(try FileManager.default.contentsOfDirectory(atPath: paths.lists.path).isEmpty, "clear cache removes chart files")
        let invalid = try SiteCatalog.decode(GalleryResponse.self, Data(listing([row(1)], size: 0).utf8))
        try expectError(.invalidResponse) { _ = try invalid.listing(page: 1, chartPageSize: 25) }
        let valid = try SiteCatalog.decode(GalleryResponse.self, Data(first.utf8))
        try expectError(.invalidResponse) { _ = try valid.listing(page: Int.max, chartPageSize: 25) }
        var orders = Set<[BookID]>()
        for chart in Chart.allCases {
            let page = try await DemoCatalog().list(.chart(chart, language: nil), page: 1)
            try check(page.items.compactMap { page.ranks?[$0.id] } == Array(1...12), "demo chart order")
            orders.insert(page.items.map(\.id))
        }
        try check(orders.count == 4, "four independent offline charts")
        await store.deactivate()
        await offline.deactivate()
    }

    static func languageFlags() async throws {
        var card = Card(id: .site(100), title: "普通標題", cover: .bundled(0), pageCount: 1, tagIDs: [29963, 17249])
        try check(card.languageLabels == ["中文"] && card.languageMarks.first?.region == "cn", "no guessing from glyphs")
        for marker in ["[繁中]", "【繁體中文】", "(繁体版)", "[Traditional Chinese]", "[Chinese (Traditional)]",
                       "[zh-Hant]", "[CHT]", "[繁]"] {
            card.title = "Short story " + marker
            try check(card.languageMarks.first?.region == "tw" && card.languageLabels == ["繁体中文"], "traditional \(marker)")
        }
        try check(card.tagSections.first?.tags.first?.id == 29963, "flag keeps original language link")
        try check(Filters(language: "中文").results([card], in: Library()).count == 1, "traditional Chinese in Chinese results")
        try check(card.languages == ["中文"] && ExploreLanguage.identifier(for: card.languages.first) == 29963,
                  "flags do not split recommendation preferences")
        for marker in ["[简中]", "【简体中文】", "[Simplified Chinese]", "[CHS]"] {
            card.title = "Short story " + marker
            try check(card.languageMarks.first?.region == "cn" && card.languageLabels == ["简体中文"], "simplified \(marker)")
        }
        for marker in ["繁華街", "汉化组", "(Chinese)", "[简中][繁中]", "簡單的旅行"] {
            card.title = marker
            try check(card.languageLabels == ["中文"], "ambiguous or no edition marker \(marker)")
        }
        card.title = "日本語 [繁中]"
        card.tagIDs = [6346, 168289]
        try check(card.languageMarks.map(\.region) == ["jp"], "a title cannot change the work's declared language")
        let local = BookID.local(UUID())
        var file = Card(id: local, title: "示例 [简中]", cover: .bundled(1), pageCount: 1)
        let xml = "<ComicInfo><LanguageISO>zh_Hant_TW,zh-CN,en-GB</LanguageISO></ComicInfo>"
        ComicMetadata(Data(xml.utf8))?.apply(to: &file)
        try check(file.languageMarks.compactMap(\.region) == ["tw","cn","gb"] && file.languages == ["中文","英文"],
                  "explicit ComicInfo script wins, dual scripts remain visible, filters deduplicate")
        let detail = #"{"id":100,"title":{"pretty":"故事","english":"Story [繁中]"},"num_pages":1,"tags":[{"id":29963,"type":"language","name":"chinese"}],"cover":{"path":"galleries/100/cover.png"},"pages":[{"number":1,"width":4,"height":5,"path":"galleries/100/1.png"}]}"#
        let full = try await SiteCatalog(http: ScriptedHTTP([detail])).detail(.site(100)).card
        let reloaded = try JSONDecoder().decode(Card.self, from: JSONEncoder().encode(full))
        try check(reloaded.title == "故事" && reloaded.languageMarks.first?.region == "tw", "pretty title and offline edition")
        try check(LanguageMark.resolve("unknown").region == nil &&
                  LanguageMark.resolve("textless").region == nil, "no invented flag for an unknown or wordless title")
    }
}

extension Checks {
    enum RankingScenario: CaseIterable { case midnight, offline, refresh, append, tags }

    @MainActor static func rankingTransitions(_ scenario: RankingScenario) async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let feed = Feed.chart(.today, language: nil)
        func page(_ id: Int) -> String {
            #"{"result":[{"id":\#(id),"english_title":"Book","thumbnail":"galleries/\#(id)/thumb.webp","num_pages":10,"tag_ids":[501]}],"num_pages":3,"per_page":1}"#
        }
        let tags = #"[{"id":501,"type":"artist","name":"Artist"}]"#
        let bodies = scenario == .midnight ? [page(1), page(9)] : [page(1), "", scenario == .tags ? tags : page(9)]
        let http = ScriptedHTTP(bodies)
        let api = SiteCatalog(http: http)
        let store = ShelfStore(profile: .guest, service: api, disk: DiskShelf(paths: paths), library: Library())
        var date = Date()
        let result = Results(now: { date })
        result.filter.keyword = "Book"
        await result.fetch(feed, in: store, reset: true)
        try check(result.page == 1 && result.ranks == [.site(1): 1], "first page")
        if scenario == .offline {
            let old = date
            date = date.addingTimeInterval(86400)
            await api.clearCache()
            await result.resume(feed, in: store)
            try check(result.error?.contains(old.formatted(date: .numeric, time: .omitted)) == true &&
                      result.ranks == [.site(1): 1], "offline rollover identifies the old chart")
            await result.retry(feed, in: store)
        } else if scenario == .midnight {
            date = date.addingTimeInterval(86400)
            await api.clearCache()
            await result.fetch(feed, in: store)
        } else {
            if scenario == .tags {
                result.filter.author = "Artist"
                await result.resolve(in: store)
            } else {
                let refresh = scenario == .refresh
                if refresh { await api.clearCache() } // bypass the 12-second pull coalescing window
                await result.fetch(feed, in: store, reset: refresh, manual: refresh)
            }
            try check(result.error != nil && result.ranks == [.site(1): 1], "failed operation keeps existing ranks")
            await result.retry(feed, in: store)
        }
        let calls = await http.calls.map { request in
            let url = request.url!
            return URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems?.first { $0.name == "page" }?.value ?? url.lastPathComponent
        }
        await store.deactivate()
        let expected: [String] = switch scenario {
        case .midnight: ["1","1"]
        case .tags: ["1","ids","ids"]
        case .refresh, .offline: ["1","1","1"]
        case .append: ["1","2","2"]
        }
        try check(calls == expected && result.error == nil && result.filter.keyword == "Book",
                  "\(scenario) requests \(calls), ranks \(result.ranks)")
        if scenario == .tags {
            try check(result.cards.first?.author == "Artist" && result.ranks == [.site(1): 1], "tag-only retry")
        } else if scenario == .append {
            try check(result.ranks == [.site(1): 1, .site(9): 2] && result.page == 2, "append once")
        } else {
            try check(result.ranks == [.site(9): 1] && result.cards.map(\.id) == [.site(9)] && result.page == 1, "replace old chart")
        }
    }
}
