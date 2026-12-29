import Foundation
import CoreGraphics

protocol Catalog: Sendable {
    var requestStatus: RequestStatus? { get }
    func list(_ feed: Feed, page: Int) async throws -> ShelfPage
    func refresh(_ feed: Feed, page: Int) async throws -> ShelfPage
    func clearCache() async
    func detail(_ id: BookID) async throws -> Book
    func tags(_ ids: Set<Int>) async throws -> [Tag]
    func directory(_ group: TagGroup, page: Int) async throws -> TagPage
    func avatar(for accountID: Int) async throws -> CGImage?
    func favorite(_ id: BookID, desired: Bool?) async throws -> Bool
    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart) async throws -> Data
    func archive(_ id: BookID, to url: URL, progress: @escaping @Sendable (Double) -> Void) async throws
}

extension Catalog {
    var requestStatus: RequestStatus? { nil }
    func refresh(_ feed: Feed, page: Int) async throws -> ShelfPage { try await list(feed, page: page) }
    func clearCache() async {}
    func avatar(for accountID: Int) async throws -> CGImage? { nil }
}

// Some catalog responses quote numeric identifiers. Keep gallery IDs
// distinct from media IDs and still check the requested gallery on detail.
@propertyWrapper struct GalleryNumber: Decodable {
    let wrappedValue: Int
    init(from decoder: Decoder) throws {
        let value = try decoder.singleValueContainer()
        if let number = try? value.decode(Int.self) { wrappedValue = number }
        else {
            let text = try value.decode(String.self)
            guard text.utf8.allSatisfy({ (48...57).contains($0) }), let number = Int(text) else {
                throw ShelfError.invalidResponse
            }
            wrappedValue = number
        }
    }
}

private struct MediaNumber: Decodable {
    let text: String
    init(from decoder: Decoder) throws {
        let value = try decoder.singleValueContainer()
        if let string = try? value.decode(String.self) { text = string }
        else { text = String(try value.decode(Int.self)) }
    }
}

struct GalleryRow: Decodable {
    @GalleryNumber var id: Int
    var englishTitle: String
    var japaneseTitle: String?
    let thumbnail: String
    var numPages: Int?
    var numFavorites: Int?
    private var mediaId: MediaNumber?
    var tagIds: [Int]?
    var blacklisted: Bool?

    func card() throws -> Card {
        guard id > 0, (0...Limits.pageCount).contains(numPages ?? 0) else { throw ShelfError.invalidResponse }
        let path = try ServicePolicy.mediaPath(thumbnail)
        let title = [englishTitle, japaneseTitle ?? ""].first { !$0.trimmingCharacters(in: .whitespaces).isEmpty }
        return Card(id: .site(id), title: title ?? "#\(id)", original: japaneseTitle,
                    cover: .remote(path: path, thumbnail: true), pageCount: numPages ?? 0,
                    favorites: max(0, numFavorites ?? 0), tagIDs: tagIds ?? [],
                    mediaID: mediaId?.text, hasFavoriteCount: numFavorites != nil)
    }
}

struct GalleryResponse: Decodable {
    let result: [GalleryRow]
    let numPages: Int?
    let total: Int?
    var perPage: Int?

    func listing(page: Int, favorites: Bool = false, chartPageSize: Int? = nil) throws -> ShelfPage {
        let count = numPages ?? 1
        guard result.count <= 1000, count >= 0, count > 0 || result.isEmpty else {
            throw ShelfError.invalidResponse
        }
        var ranks: [BookID: Int]?
        var offset = 0
        if let chartPageSize {
            let size = perPage ?? chartPageSize
            guard (1...1000).contains(size), size >= result.count, page > 0, page <= Int.max / size else {
                throw ShelfError.invalidResponse
            }
            offset = (page - 1) * size
            #if NHSHELF_DISCOVERY
            if !favorites, let slots = AppleCore.chart(result.map { ($0.id, $0.blacklisted == true) }, offset: offset) {
                var positions = [BookID: Int]()
                let cards = try slots.map { slot in
                    let card = try result[slot[0]].card()
                    positions[card.id] = slot[1]
                    return card
                }
                return ShelfPage(items: cards, pageCount: count, total: total, ranks: positions)
            }
            #endif
            ranks = [:]
        }
        var seen = Set<Int>()
        let rows = result.enumerated().compactMap { index, row -> GalleryRow? in
            guard row.blacklisted != true, seen.insert(row.id).inserted else { return nil }
            // Hidden rows and duplicates still occupied a position on the server.
            ranks?[.site(row.id)] = offset + index + 1
            return row
        }
        if favorites {
            guard numPages != nil, page <= max(1, count), count <= 1 || !result.isEmpty,
                  result.count == rows.count, total.map({ count <= 1 ? $0 == rows.count : $0 >= rows.count }) ?? true
            else { throw ShelfError.invalidResponse }
        }
        return try ShelfPage(items: rows.map { try $0.card() }, pageCount: count, total: total, ranks: ranks)
    }
}

private struct GalleryDetail: Decodable {
    struct Title: Decodable { let english: String?; let pretty: String?; let japanese: String? }
    struct Cover: Decodable { let path: String }
    struct Page: Decodable {
        let number: Int
        let width: Int
        let height: Int
        let path: String
        let thumbnail: String?
    }
    @GalleryNumber var id: Int
    let title: Title
    let thumbnail: Cover?
    let cover: Cover
    let numPages: Int
    let numFavorites: Int?
    let mediaId: MediaNumber?
    let pages: [Page]
    let related: [GalleryRow]?
    let tags: [Tag]
    let isFavorited: Bool?
    let uploadDate: Int?
    let scanlator: String?

    func book(_ expected: BookID) throws -> Book {
        guard id > 0, id == expected.remote, numPages == pages.count, (1...Limits.pageCount).contains(numPages)
        else { throw ShelfError.invalidBook }
        let label = [title.pretty, title.english, title.japanese].compactMap { $0 }
            .first { !$0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty } ?? "#\(id)"
        let poster = try ServicePolicy.mediaPath(thumbnail?.path ?? cover.path)
        let date = uploadDate.flatMap { (1...4_102_444_800).contains($0) ? Date(timeIntervalSince1970: Double($0)) : nil }
        let translator = scanlator?.trimmingCharacters(in: .whitespacesAndNewlines)
        let card = Card(id: expected, title: label, original: title.japanese,
                        cover: .remote(path: poster, thumbnail: true),
                        pageCount: numPages, favorites: max(numFavorites ?? 0, 0), tagIDs: tags.map(\.id), tags: tags,
                        uploadDate: date, scanlator: translator == "" ? nil : translator,
                        mediaID: mediaId?.text, hasFavoriteCount: numFavorites != nil,
                        chineseScript: ChineseScript.marked(in: title.english))
        let pages = try pages.sorted { $0.number < $1.number }.map { page -> ComicPage in
            let full = Artwork.remote(path: try ServicePolicy.mediaPath(page.path), thumbnail: false)
            let small = (try? ServicePolicy.mediaPath(page.thumbnail ?? "")).map {
                Artwork.remote(path: $0, thumbnail: true)
            }
            return ComicPage(number: page.number, width: page.width, height: page.height,
                             image: full, thumbnail: small ?? full)
        }
        let related = try GalleryResponse(result: related ?? [], numPages: 1, total: nil).listing(page: 1)
        return try Book(card: card, pages: pages, related: related.items, favorited: isFavorited).checked(for: expected)
    }
}

actor SiteCatalog: Catalog {
    private struct PageKey: Hashable, Sendable {
        let feed: Feed
        let page: Int
        let chartDay: Int?
    }
    private struct DirectoryKey: Hashable, Sendable { let group: TagGroup; let page: Int }
    private let feeds = ReadCache<PageKey, ShelfPage>(limit: 36, costLimit: 1_800)
    private let books = ReadCache<BookID, Book>(limit: 48, costLimit: 24_000)
    private let directories = ReadCache<DirectoryKey, TagPage>(limit: 24, costLimit: 1_000)
    private let tagRequests = SharedLoads<[Int], [Tag]>()
    nonisolated var requestStatus: RequestStatus? { rate.status }
    private struct Hosts: Decodable { let imageServers: [String]; let thumbServers: [String] }
    private struct Favorite: Decodable {
        var favorited: Bool?
        var isFavorited: Bool?
        var success: Bool?
        var error: String?
    }
    private struct Grant: Decodable { let url: URL; let expiresAt: Int }
    private let http: any HTTPClient
    private let rate: Throttle
    private let key: AccessKey?
    private var cachedTags: [Int: Tag] = [:]
    private var hosts: (value: Hosts, expires: Date)?
    private var fetchingHosts: Task<Hosts, Error>?

    init(key: AccessKey? = nil, http: any HTTPClient = NativeHTTP(), rate: Throttle = Throttle()) {
        self.key = key
        self.http = http
        self.rate = rate
    }

    static func decode<T: Decodable>(_ type: T.Type, _ data: Data) throws -> T {
        let decoder = JSONDecoder()
        decoder.keyDecodingStrategy = .convertFromSnakeCase
        return try decoder.decode(T.self, from: data)
    }

    private func call(_ path: String, _ query: [String: String] = [:], method: String = "GET",
                      anonymous: Bool = false) async throws -> Data {
        try Task.checkCancellation()
        let key = anonymous ? nil : self.key
        let request = try ServicePolicy.api(path, query: query, method: method, key: key)
        let priority = Throttle.priority(for: path, page: Int(query["page"] ?? "1") ?? 1)
        try await rate.acquire(path: path, signedIn: key != nil, priority: priority)
        try Task.checkCancellation()
        do {
            return try await rate.transfers.run(priority: priority) { [http, rate] in
                try await rate.take(path: "media", signedIn: false)
                return try await http.send(request, limit: Limits.apiBytes)
            }
        } catch ShelfError.tooMany(let wait) {
            await rate.hold(wait)
            throw ShelfError.tooMany(wait)
        }
    }

    func verify() async throws -> Account {
        guard key != nil else { throw ShelfError.credentials }
        let account = try Self.decode(Account.self, await call("user"))
        guard account.id > 0, !account.username.isEmpty else { throw ShelfError.credentials }
        return account
    }

    private struct ProfileImage: Decodable {
        @GalleryNumber var id: Int
        let avatarUrl: String?
    }

    func avatar(for accountID: Int) async throws -> CGImage? {
        guard key != nil, accountID > 0 else { throw ShelfError.credentials }
        let user = try Self.decode(ProfileImage.self, await call("user"))
        guard user.id == accountID else { throw ShelfError.credentials }
        guard let value = user.avatarUrl, !value.isEmpty else { return nil }
        let request = try ServicePolicy.avatarRequest(value)
        try await rate.acquire(path: "media", signedIn: false, priority: .thumbnail)
        try Task.checkCancellation()
        do {
            let data = try await rate.transfers.run(priority: .thumbnail) { [http, rate] in
                try await rate.take(path: "media", signedIn: false)
                return try await http.send(request, limit: 2 * 1024 * 1024)
            }
            try Task.checkCancellation()
            return try PictureCodec.decode(data, pixels: 200)
        } catch ShelfError.tooMany(let delay) {
            await rate.hold(delay)
            throw ShelfError.tooMany(delay)
        }
    }

    func list(_ feed: Feed, page: Int) async throws -> ShelfPage {
        try await listing(feed, page: page, refresh: false)
    }

    func refresh(_ feed: Feed, page: Int) async throws -> ShelfPage {
        try await listing(feed, page: page, refresh: true)
    }

    private func listing(_ feed: Feed, page: Int, refresh: Bool) async throws -> ShelfPage {
        guard page > 0 else { throw ShelfError.invalidQuery }
        if feed == .favorites { return try await fetchList(feed, page: page) }
        let age: TimeInterval = switch feed {
        case .popular: 300
        case .latest: 60
        default: 180
        }
        // Even the short memory/429 fallback must not label yesterday's list as today's.
        let key = PageKey(feed: feed, page: page, chartDay: feed.chart.map { _ in Exploration.localDay(.now) })
        let priority: Throttle.MediaPriority = switch feed {
        case .latest, .popular: .visible
        case .related: .speculative
        case .favorites: .maintenance
        case .search, .tagged, .chart, .topic: .nearby
        }
        return try await feeds.value(key, lifetime: age, refresh: refresh,
                                     priority: page > 1 ? .speculative : priority, cost: { $0.items.count }) {
            try await self.fetchList(feed, page: page)
        }
    }

    private func fetchList(_ feed: Feed, page: Int) async throws -> ShelfPage {
        var query = ["page": String(page)]
        var chartPageSize: Int?
        let path: String
        switch feed {
        case .latest:
            path = "galleries"
            query["per_page"] = "24"
        case .popular:
            let data = try await call("galleries/popular")
            #if canImport(NHShelfRust)
            if let filtered = AppleCore.listing(data, hot: true),
               let response = try? Self.decode(GalleryResponse.self, filtered) {
                return try response.listing(page: 1)
            }
            #endif
            let raw = try Self.decode([GalleryRow].self, data)
            return try GalleryResponse(result: raw, numPages: 1, total: nil).listing(page: 1)
        case .search(let text):
            guard !text.isEmpty, text.count <= 512 else { throw ShelfError.invalidQuery }
            path = "search"
            query["query"] = text
            query["sort"] = "date"
        case .tagged(let tag):
            guard tag.id > 0 else { throw ShelfError.invalidQuery }
            path = "galleries/tagged"
            query["tag_id"] = String(tag.id)
            query["sort"] = "date"
            query["per_page"] = "24"
        case .chart(let chart, let language):
            query["sort"] = chart.rawValue
            chartPageSize = language == nil ? 25 : 40
            if let language {
                guard language > 0 else { throw ShelfError.invalidQuery }
                path = "galleries/tagged"
                query["tag_id"] = String(language)
                query["per_page"] = "40"
            } else {
                path = "search"
                query["query"] = "pages:>0"
            }
        case .topic(let number, let popular):
            guard number > 0 else { throw ShelfError.invalidQuery }
            path = "galleries/tagged"
            query["tag_id"] = String(number)
            query["sort"] = popular ? "popular" : "date"
            query["per_page"] = "32"
        case .related(let id):
            guard id > 0 else { throw ShelfError.invalidQuery }
            path = "galleries/\(id)/related"
            query = [:]
        case .favorites:
            guard key != nil else { throw ShelfError.credentials }
            path = "favorites"
            query["sort"] = "favorited"
        }
        let data = try await call(path, query)
        #if canImport(NHShelfRust)
        // Chart ranks and favorite completeness depend on the original row positions.
        if chartPageSize == nil, feed != .favorites,
           let filtered = AppleCore.listing(data, hot: false),
           let response = try? Self.decode(GalleryResponse.self, filtered) {
            return try response.listing(page: page)
        }
        #endif
        let response = try Self.decode(GalleryResponse.self, data)
        return try response.listing(page: page, favorites: feed == .favorites, chartPageSize: chartPageSize)
    }

    func detail(_ id: BookID) async throws -> Book {
        guard let number = id.remote, number > 0 else { throw ShelfError.invalidBook }
        return try await books.value(id, lifetime: 600, priority: .visible, cost: { $0.pages.count }, sanitize: { book in
            // Only the first, fresh network response is authoritative for the heart.
            var copy = book
            copy.favorited = nil
            return copy
        }) {
            try await self.fetchDetail(id, number: number)
        }
    }

    private func fetchDetail(_ id: BookID, number: Int) async throws -> Book {
        let includes = key == nil ? "related" : "related,favorite"
        let bytes = try await call("galleries/\(number)", ["include": includes])
        let book = try Self.decode(GalleryDetail.self, bytes).book(id)
        for tag in book.card.tags { cachedTags[tag.id] = tag }
        return book
    }

    func directory(_ group: TagGroup, page: Int) async throws -> TagPage {
        guard page > 0 else { throw ShelfError.invalidQuery }
        return try await directories.value(DirectoryKey(group: group, page: page), lifetime: 900,
                                           priority: page > 1 ? .speculative : .nearby,
                                           cost: { $0.result.count }) {
            try await self.fetchDirectory(group, page: page)
        }
    }

    private func fetchDirectory(_ group: TagGroup, page: Int) async throws -> TagPage {
        let data = try await call("tags/" + group.rawValue,
                                  ["sort": "popular", "page": String(page), "per_page": "36"], anonymous: true)
        let listing = try Self.decode(TagPage.self, data)
        // The directory can return a fixed 120-row page even with per_page=36.
        // The documented request limit isn't a bound on the response.
        let limit = listing.perPage ?? 1_000
        guard (0...100_000).contains(listing.numPages), (1...1_000).contains(limit),
              listing.result.count <= limit, listing.numPages > 0 || listing.result.isEmpty,
              listing.result.allSatisfy({ $0.id > 0 && !$0.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty })
        else { throw ShelfError.invalidResponse }
        for item in listing.result { cachedTags[item.id] = item }
        return listing
    }

    func tags(_ ids: Set<Int>) async throws -> [Tag] {
        let missing = ids.filter { $0 > 0 && cachedTags[$0] == nil }.sorted()
        for offset in stride(from: 0, to: missing.count, by: 100) {
            let batch = missing[offset..<min(missing.count, offset + 100)].filter { cachedTags[$0] == nil }
            guard !batch.isEmpty else { continue }
            let tags = try await tagRequests.get(batch) {
                let response = try await self.call("tags/ids", ["ids": batch.map(String.init).joined(separator: ",")],
                                                   anonymous: true)
                return try Self.decode([Tag].self, response)
            }
            for tag in tags where batch.contains(tag.id) { cachedTags[tag.id] = tag }
        }
        return ids.sorted().compactMap { cachedTags[$0] }
    }

    func favorite(_ id: BookID, desired: Bool?) async throws -> Bool {
        guard let number = id.remote, number > 0, key != nil else { throw ShelfError.credentials }
        let path = "galleries/\(number)/favorite"
        let method = desired.map { $0 ? "POST" : "DELETE" } ?? "GET"
        let bytes = try await call(path, method: method)
        let result = bytes.isEmpty ? nil : try Self.decode(Favorite.self, bytes)
        guard result?.success != false, (result?.error ?? "").isEmpty else { throw ShelfError.favoriteUnconfirmed }
        if let confirmed = result?.favorited ?? result?.isFavorited {
            guard desired == nil || desired == confirmed else { throw ShelfError.favoriteUnconfirmed }
            return confirmed
        }
        // A successful empty write can only be confirmed with a read. Never replay it.
        if let desired, bytes.isEmpty || result?.success == true {
            let confirmed = try await favorite(id, desired: nil)
            guard confirmed == desired else { throw ShelfError.favoriteUnconfirmed }
            return confirmed
        }
        throw ShelfError.favoriteUnconfirmed
    }

    private func cdn() async throws -> Hosts {
        if let hosts, hosts.expires > Date() { return hosts.value }
        if let fetchingHosts { return try await fetchingHosts.value }
        let task = Task {
            do { return try Self.decode(Hosts.self, await self.call("cdn", anonymous: true)) }
            catch is DecodingError { return Hosts(imageServers: [], thumbServers: []) }
        }
        fetchingHosts = task
        defer { fetchingHosts = nil }
        let value = try await task.value
        hosts = (value, Date().addingTimeInterval(7200))
        return value
    }

    func clearCache() async {
        cachedTags.removeAll()
        hosts = nil
        await feeds.clear()
        await books.clear()
        await directories.clear()
    }

    func image(_ path: String, priority: Throttle.MediaPriority, willSend: LoadStart = {}) async throws -> Data {
        let thumbnail = priority == .thumbnail
        let normalized = try ServicePolicy.mediaPath(path)
        let config = try await cdn()
        let pool = ServicePolicy.cdn(thumbnail ? config.thumbServers : config.imageServers, thumbnail: thumbnail)
        let index = normalized.utf8.reduce(0) { ($0 + Int($1)) % pool.count }
        for offset in 0..<min(2, pool.count) {
            try Task.checkCancellation()
            let level = Throttle.demand ?? priority
            try await rate.acquire(path: "media", signedIn: false, priority: level)
            let url = pool[(index + offset) % pool.count].appendingPathComponent(normalized)
            do {
                return try await rate.transfers.run(priority: level) { [http, rate] in
                    try await rate.take(path: "media", signedIn: false)
                    try await willSend()
                    return try await http.send(ServicePolicy.publicFile(url), limit: Limits.imageBytes)
                }
            } catch ShelfError.tooMany(let wait) {
                await rate.hold(wait)
                throw ShelfError.tooMany(wait)
            } catch let error as URLError where offset == 0 && pool.count > 1 &&
                [.timedOut, .networkConnectionLost, .cannotConnectToHost].contains(error.code) {
                continue
            }
        }
        throw ShelfError.offline
    }

    func archive(_ id: BookID, to url: URL, progress: @escaping @Sendable (Double) -> Void) async throws {
        guard let number = id.remote, number > 0, key != nil else { throw ShelfError.credentials }
        let bytes = try await call("galleries/\(number)/download", ["format": "cbz"], method: "POST")
        let grant = try Self.decode(Grant.self, bytes)
        guard grant.expiresAt > Int(Date().timeIntervalSince1970) else { throw ShelfError.expired }
        let file = try ResumeInfo.load(url)
        let request = try file.request(for: grant.url)
        try await rate.acquire(path: "media", signedIn: false, priority: .maintenance)
        do {
            _ = try await rate.transfers.run(priority: .maintenance) { [rate] in
                try await rate.take(path: "media", signedIn: false)
                return try await StreamRequest(limit: Limits.archiveBytes, file: file, progress: progress).perform(request)
            }
        } catch ShelfError.tooMany(let wait) {
            await rate.hold(wait)
            throw ShelfError.tooMany(wait)
        }
    }
}
