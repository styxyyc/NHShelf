#if DEBUG || os(macOS)
import Foundation
import CoreGraphics

/// Completely local. The first book is a wordless short, the rest are themed print portfolios.
struct DemoCatalog: Catalog {
    var requestStatus: RequestStatus?
    #if DEBUG
    func avatar(for accountID: Int) async throws -> CGImage? {
        guard accountID == 0, ProcessInfo.processInfo.arguments.contains("-TestProfileAvatar") else { return nil }
        return try PictureCodec.decode(SampleArt.bundled.data(0), pixels: 200)
    }
    #endif
    static let titles = ["潮汐来信", "赤色轨道", "林间回响", "夜行列车", "柠檬与猫", "春尽时",
                         "蓝色海岸", "夜色电台", "铁与麦浪", "北境来客", "浮光", "街角的夏天"]
    private static let artists = ["潮汐社", "椿工作室", "青叶", "夜航", "森田", "墨川"]
    private static let topics = ["远行", "科幻", "自然", "都市", "日常", "奇想"]

    static func card(_ index: Int) -> Card {
        let category = index % artists.count
        let group = index % 3
        var tags = [Tag(id: 165194, type: "language", name: "textless"),
                    Tag(id: 100 + category, type: "artist", name: artists[category]),
                    Tag(id: 400 + group, type: "group", name: ["海岸编辑部", "星图社", "山野绘本社"][group]),
                    Tag(id: 200 + category, type: "tag", name: topics[category]),
                    Tag(id: 500 + group, type: "tag", name: ["风景", "冒险", "四季"][group]),
                    Tag(id: index == 0 ? 301 : 302, type: "category", name: index == 0 ? "短篇" : "画集")]
        if index == 4 || index == 10 {
            tags.append(Tag(id: 601, type: "parody", name: "柠檬日记"))
            tags.append(Tag(id: 701, type: "character", name: "橘子"))
        }
        #if DEBUG
        if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests"),
           ProcessInfo.processInfo.arguments.contains("-TestLongExploreTags") {
            for number in 1...40 {
                let code = 310000 + index * 100 + number
                tags.append(Tag(id: code, type: "tag", name: "分组-\(index)-\(number)"))
            }
        }
        #endif
        for i in tags.indices {
            tags[i].count = switch tags[i].id {
            case 165194: titles.count
            case 301: 1
            case 302: titles.count - 1
            case 400..<600: titles.count / 3
            default: 2
            }
        }
        #if DEBUG
        // Multilingual metadata only for the isolated UI suite. The bundled
        // sample art in the normal library is genuinely wordless.
        if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests"),
           ProcessInfo.processInfo.arguments.contains("-TestRankingLanguages") {
            let languages = ["zh-Hans", "english", "japanese", "korean", "english", "chinese",
                             "zh-CN", "japanese", "korean", "english", "zh-Hans", "zh-Hant-TW"]
            let key = languages[index]
            tags[0] = Tag(id: 800 + (languages.firstIndex(of: key) ?? index), type: "language", name: key)
            if index == 5 { tags.append(Tag(id: 801, type: "language", name: "english")) }
        }
        #endif
        var title = titles[index]
        var pages = index == 0 ? 4 : 6 + index % 7
        #if DEBUG
        if index == 1 && ProcessInfo.processInfo.arguments.contains("-NHShelfUITests") &&
            ProcessInfo.processInfo.arguments.contains("-TestLongPreview") { pages = 37 }
        if index == 1 && ProcessInfo.processInfo.arguments.contains("-NHShelfUITests") &&
            ProcessInfo.processInfo.arguments.contains("-TestHundred") { pages = 100 }
        if index == 1 && ProcessInfo.processInfo.arguments.contains("-NHShelfUITests") &&
            ProcessInfo.processInfo.arguments.contains("-TestVeryLongPreview") {
            pages = 5_000
            title += " · " + String(repeating: "从晨雾弥漫的起点，沿着穿过光环的小行星轨道，寻找回家的方向。", count: 4)
        }
        #endif
        return Card(id: .sample(index), title: title, cover: .bundled(index), pageCount: pages,
                    favorites: 1480 + index * 337 % 2400, tagIDs: tags.map(\.id), tags: tags)
    }

    static var all: [Card] { titles.indices.map(card) }

    #if DEBUG
    // A deterministic offline collection for the scrolling + sync UI test.
    // No credentials, remote covers or live requests.
    static func syncCard(_ number: Int) -> Card {
        Card(id: .site(number), title: "作品 \(number)", cover: .bundled(number % 12),
             pageCount: 24, tagIDs: [165194])
    }
    static var scrollFixture: Library {
        var state = Library()
        for i in 1...90 {
            state.markFavorite(syncCard(i), true, now: Date(timeIntervalSince1970: Double(i)))
        }
        state.lastTab = HomeTab.shelf.rawValue
        state.shelfSection = .favorites
        return state
    }
    #endif

    static func book(_ index: Int) -> Book {
        let card = card(index)
        let art = index == 0 ? [0,12,13,14] : (0..<card.pageCount).map { (index + 5 * $0) % 12 }
        let pages = art.enumerated().map { offset, image in
            ComicPage(number: offset + 1, width: image < 12 ? 309 : 1024, height: image < 12 ? 414 : 1536,
                      image: .bundled(image), thumbnail: .bundled(image))
        }
        let others = all.filter { $0.id != card.id }
        return Book(card: card, pages: pages, related: Array(others.prefix(6)))
    }

    static var initialLibrary: Library {
        var library = Library()
        library.markFavorite(card(3), true)
        library.markFavorite(card(5), true)
        library.record(card(3), page: 4, now: .now.addingTimeInterval(-3600))
        library.record(card(0), page: 2)
        #if DEBUG
        if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests"),
           ProcessInfo.processInfo.arguments.contains("-TestLargeShelf") {
            library = Library()
            let wide = ProcessInfo.processInfo.arguments.contains("-TestWideShelf")
            for i in 1...5020 {
                let item = wide && (300...301).contains(i) ? card(i - 300) : syncCard(i)
                library.markFavorite(item, true, now: Date(timeIntervalSince1970: Double(5030 - i)))
                if i % 100 == 0 { library.update(item) { $0.laterAt = Date(timeIntervalSince1970: Double(i)) } }
            }
            library.lastTab = HomeTab.shelf.rawValue
            library.shelfSection = .favorites
            library.shelfPositions = [ShelfSection.favorites.rawValue:
                ShelfSpot(keys: library.currentFavoriteOrder, index: 299, offset: -0.17)]
            return library
        }
        if [100, 5_000].contains(card(1).pageCount) {
            let long = card(1)
            library.record(long, page: long.pageCount == 100 ? 68 : 4_999)
            let args = ProcessInfo.processInfo.arguments
            if args.contains("-TestSpread") { library.settings.mode = .spread; library.settings.order = .backward }
            if args.contains("-TestStrip") { library.settings.mode = .continuous }
        }
        #endif
        // The sample library has twelve titles in total. Reserve enough unseen
        // work for a second batch and leave out the two initial favorites.
        let initial = all.reversed().filter { library[$0.id]?.favorite != true }.prefix(6)
        library.explore.options.size = 6
        library.explore.publish(initial.map { RecommendationChoice(card: $0, score: 0, reasons: ["本地精选"]) },
                                day: Exploration.localDay(.now), round: 1)
        return library
    }

    func list(_ feed: Feed, page: Int) async throws -> ShelfPage {
        #if DEBUG
        if feed == .favorites && ProcessInfo.processInfo.arguments.contains("-TestFavoriteScroll") {
            if page == 1 { try await Task.sleep(for: .seconds(12)) }
            let ids = Array((101...105).reversed()) + Array((1...90).reversed()) + Array((91...100).reversed())
            let slice = ids.dropFirst((page - 1) * 35).prefix(35)
            return ShelfPage(items: slice.map(Self.syncCard), pageCount: 3, total: ids.count)
        }
        #endif
        var cards = Self.all
        switch feed {
        case .latest:
            // Let the short story lead Continue Reading and a different cover lead the catalog.
            let story = cards.removeFirst()
            cards.append(story)
        case .popular: cards.sort { $0.favorites > $1.favorites }
        case .search(let phrase):
            cards = cards.filter { card in
                card.title.localizedStandardContains(phrase) ||
                card.tags.contains { $0.localized.localizedStandardContains(phrase) }
            }
        case .tagged(let tag): cards = cards.filter { $0.tagIDs.contains(tag.id) }
        case .chart(let chart, let language):
            if let language { cards = cards.filter { $0.tagIDs.contains(language) } }
            switch chart {
            case .today: cards.reverse()
            case .week: break
            case .month:
                // A fixed sample order keeps offline browsing reproducible.
                let order = [4, 9, 2, 7, 6, 8, 3, 10, 11, 0, 1, 5]
                let available = Dictionary(uniqueKeysWithValues: cards.map { ($0.id, $0) })
                cards = order.compactMap { available[.sample($0)] }
            case .all: cards.sort { $0.favorites > $1.favorites }
            }
        case .topic(let number, let popular):
            cards = cards.filter { $0.tagIDs.contains(number) }
            if popular { cards.sort { $0.favorites > $1.favorites } }
        case .related, .favorites: break
        }
        try Task.checkCancellation()
        let items = page == 1 ? cards : []
        let ranks = feed.chart.map { _ in Dictionary(uniqueKeysWithValues: items.enumerated().map { ($1.id, $0 + 1) }) }
        return ShelfPage(items: items, pageCount: 1, total: cards.count, ranks: ranks)
    }

    func detail(_ id: BookID) async throws -> Book {
        guard case .sample(let index) = id, Self.titles.indices.contains(index) else { throw ShelfError.missing }
        #if DEBUG
        // Let the search view redraw before the real demo response arrives.
        // This changes latency only. The response and navigation are unchanged.
        if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests"),
           ProcessInfo.processInfo.arguments.contains("-TestDelayedNumberLookup") {
            if index == 0 { try await Task.sleep(for: .seconds(2)) }
            if index == 1 { try await Task.sleep(for: .seconds(9)) }
        }
        #endif
        return Self.book(index)
    }

    func directory(_ group: TagGroup, page: Int) async throws -> TagPage {
        let matching = Set(Self.all.flatMap(\.tags).filter { $0.type == group.rawValue })
        return TagPage(result: page == 1 ? matching.sorted { $0.id < $1.id } : [], numPages: 1)
    }

    func tags(_ ids: Set<Int>) async throws -> [Tag] {
        Array(Set(Self.all.flatMap(\.tags).filter { ids.contains($0.id) }))
    }

    func favorite(_ id: BookID, desired: Bool?) async throws -> Bool { desired ?? false }
    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart) async throws -> Data { throw ShelfError.invalidURL }
    func archive(_ id: BookID, to url: URL, progress: @escaping @Sendable (Double) -> Void) async throws {
        throw ShelfError.unavailable
    }
}
#endif
