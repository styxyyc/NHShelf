import Foundation
@testable import NHShelf

/// Optional anonymous, metadata-only integration probe. Never fetches artwork or an account.
@main
struct PublicProbe {
    static func main() async {
        do {
            if CommandLine.arguments.contains("--public-tags") {
                let catalog = SiteCatalog()
                for group in TagGroup.allCases {
                    let page = try await catalog.directory(group, page: 1)
                    guard let first = page.result.first, page.numPages > 0 else { throw ShelfError.invalidResponse }
                    print("PASS  \(group.title) · \(page.result.count) 项，共 \(page.numPages) 页")
                    if group == .tag {
                        let works = try await catalog.list(.tagged(first), page: 1)
                        guard !works.items.isEmpty else { throw ShelfError.invalidResponse }
                        print("PASS  标签作品列表 · \(works.items.count) 项")
                        if page.numPages > 1 {
                            let second = try await catalog.directory(group, page: 2)
                            guard !second.result.isEmpty, second.result.first?.id != first.id else {
                                throw ShelfError.invalidResponse
                            }
                            print("PASS  下一页 · \(second.result.count) 项")
                        }
                    }
                }
                return
            }
            if CommandLine.arguments.contains("--public-rankings") {
                try await checkRankings()
                return
            }
            let client = NativeHTTP()
            let request = try ServicePolicy.api("galleries", query: ["page":"1", "per_page":"1"])
            let start = ContinuousClock.now
            let data = try await client.send(request, limit: Limits.apiBytes)
            let listing = try SiteCatalog.decode(GalleryResponse.self, data).listing(page: 1)
            guard let card = listing.items.first else { throw ShelfError.invalidResponse }
            print("PASS  目录字段解析  \(start.duration(to: .now))")
            let detailStart = ContinuousClock.now
            let book = try await SiteCatalog().detail(card.id)
            try checkManifest(book, card: card)
            print("PASS  详情、页码、媒体路径和相关作品  \(detailStart.duration(to: .now))")
            let sections = book.card.tagSections
            let uniqueTags = Set(book.card.tags.filter { $0.id > 0 && !$0.name.isEmpty }.map(\.id))
            guard Set(sections.flatMap(\.tags).map(\.id)) == uniqueTags else { throw ShelfError.invalidResponse }
            print("PASS  详情分类 \(sections.count) 组，去重后 \(uniqueTags.count) 项")
        } catch {
            print("FAIL  \(ShelfError.message(error))")
            exit(1)
        }
    }

    private static func checkRankings() async throws {
        let catalog = SiteCatalog()
        var orders = Set<[BookID]>()
        for chart in Chart.allCases {
            let page = try await catalog.list(.chart(chart, language: nil), page: 1)
            let ranks = page.items.compactMap { page.ranks?[$0.id] }
            guard !page.items.isEmpty, ranks.count == page.items.count, ranks == ranks.sorted(),
                  ranks.first == 1, page.pageCount > 0 else { throw ShelfError.invalidResponse }
            orders.insert(page.items.map(\.id))
            print("PASS  \(chart.title) · 首屏 \(ranks.count) 项，名次递增")
        }
        print("共 \(orders.count) 种不同的站点顺序")
    }

    private static func checkManifest(_ book: Book, card: Card) throws {
        guard book.card.id == card.id, !book.pages.isEmpty else { throw ShelfError.invalidBook }
    }
}
