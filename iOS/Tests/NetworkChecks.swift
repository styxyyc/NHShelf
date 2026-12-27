import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

actor ScriptedHTTP: HTTPClient {
    var responses: [Data]
    var calls: [URLRequest] = []
    init(_ bodies: [String]) { responses = bodies.map { Data($0.utf8) } }
    init(data: [Data]) { responses = data }
    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        calls.append(request)
        guard !responses.isEmpty else { throw ShelfError.offline }
        return responses.removeFirst()
    }
}

private actor RateLimitedHTTP: HTTPClient {
    private(set) var calls = 0
    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        calls += 1
        throw ShelfError.tooMany(37)
    }
}

extension Checks {
    static func network() async throws {
        let temp = try AccessKey(UUID().uuidString)
        let request = try ServicePolicy.api("search", query: ["query": "海 & +#=?/"], key: temp)
        try check(request.url?.host == "nhentai.net" && request.url?.scheme == "https", "HTTPS origin")
        try check(request.url?.absoluteString.contains("%2B") == true, "literal plus")
        try check(!String(reflecting: temp).contains(String(decoding: temp.data, as: UTF8.self)), "key redaction")
        try expectError(.credentials) { _ = try AccessKey(" \r\n") }
        try expectError(.invalidURL) { _ = try ServicePolicy.api("../user", key: temp) }
        try expectError(.invalidURL) { _ = try ServicePolicy.mediaPath("/galleries/1/../page.png") }
        let badHosts = ["https://nhentai.net.example.org", "https://t9.nhentai.net:8080", "https://foo@t5.nhentai.net",
                        "http://t4.nhentai.net", "https://t3.nhentai.net/something", "https://i3.nhentai.net"]
        try check(ServicePolicy.cdn(badHosts + ["https://t2.nhentai.net"], thumbnail: true).map(\.host)
                  == ["t2.nhentai.net"], "CDN whitelist")
        for value in ["http://nhentai.net/a.jpg", "//avatar.example.com/a.png", "https://name@nhentai.net/p.png",
                      "https://nhentai.net:8080/i.png", "/api/v2/user", "https://i.nhentai.net.other.test/x.png"] {
            try expectError(.invalidURL) { _ = try ServicePolicy.avatarRequest(value) }
        }
        try check(try ServicePolicy.avatarRequest("/avatars/a.png").url?.host == ServicePolicy.domain, "relative avatar")
        let user = Data(#"{"id":13,"username":"Demo","avatar_url":"//i.nhentai.net/avatars/13.png"}"#.utf8)
        let imageHTTP = ScriptedHTTP(data: [user, try SampleArt.bundled.data(0), user])
        let profile = SiteCatalog(key: temp, http: imageHTTP)
        let avatar = try await profile.avatar(for: 13)
        try check(avatar != nil && max(avatar?.width ?? 0, avatar?.height ?? 0) <= 200, "avatar decoded and bounded")
        do {
            _ = try await profile.avatar(for: 14)
            throw CheckFailure(description: "profile from another account accepted")
        } catch ShelfError.credentials {}
        let imageRequests = await imageHTTP.calls
        try check(imageRequests.count == 3 && imageRequests[0].value(forHTTPHeaderField: "Authorization") != nil &&
                  imageRequests[1].value(forHTTPHeaderField: "Authorization") == nil &&
                  imageRequests[1].url?.absoluteString == "https://i.nhentai.net/avatars/13.png" &&
                  imageRequests.allSatisfy { $0.httpMethod == "GET" }, "only a matching profile can request an anonymous avatar")
        let row = #"{"id":8,"english_title":"Eight","num_pages":2,"thumbnail":"galleries/8/thumb.webp","tag_ids":[29963]}"#
        let page = #"{"result":[\#(row),\#(row)],"num_pages":1,"total":2}"#
        let detail = #"{"id":8,"title":{"pretty":"Eight"},"num_pages":2,"tags":[],"cover":{"path":"galleries/8/cover.png"},"pages":[{"number":2,"width":4,"height":5,"path":"galleries/8/2.png"},{"number":1,"width":4,"height":5,"path":"galleries/8/1.png"}],"is_favorited":false}"#
        let alternate = [page, detail].map { $0.replacingOccurrences(of: #""id":8"#, with: #""id":"8","media_id":1234"#) }
        let flexible = SiteCatalog(http: ScriptedHTTP(alternate))
        let list = try await flexible.list(.latest, page: 1)
        let loaded = try await flexible.detail(.site(8))
        try check(list.items.first?.id == .site(8) && loaded.card.mediaID == "1234", "mixed wire ID representations")
        let host = #"{"image_servers":["https://i1.nhentai.net"],"thumb_servers":["https://t2.nhentai.net"]}"#
        let mock = ScriptedHTTP([page, "[\(row)]", detail, "", #"{"favorited":true}"#, host, "image"])
        let api = SiteCatalog(key: temp, http: mock)
        let feed = try await api.list(.latest, page: 1)
        try check(feed.items.count == 1 && feed.items[0].languages == ["中文"], "list dedup and language ID")
        var language = feed.items[0]
        language.tagIDs = [17249]
        try check(language.languageMarks.isEmpty, "translation marker does not identify a language")
        language.tagIDs = [17249, 6346, 168289, 29963]
        try check(language.languages == ["日文", "中文"] && language.languageMarks.compactMap(\.region) == ["jp", "cn"],
                  "multiple languages and aliases")
        language.tagIDs = [145695]
        try check(language.languageMarks.first?.region == "ua", "rare languages on a list without a detail GET")
        let chartRow = row.replacingOccurrences(of: #""id":8"#, with: #""id":8,"media_id":"99","num_favorites":0"#)
        let chartPage = #"{"result":[\#(chartRow)],"num_pages":4,"total":100}"#
        let charts = ScriptedHTTP([chartPage, chartPage, chartPage, chartPage, chartPage])
        let trend = SiteCatalog(http: charts)
        let first = try await trend.list(.chart(.today, language: nil), page: 2)
        try check(first.items.first?.mediaID == "99" && first.items.first?.hasFavoriteCount == true &&
                  feed.items.first?.hasFavoriteCount == false, "zero vs missing votes and distinct media id")
        _ = try await trend.list(.chart(.week, language: 29963), page: 1)
        _ = try await trend.list(.chart(.all, language: 12227), page: 3)
        _ = try await trend.list(.topic(936, byPopularity: true), page: 2)
        _ = try await trend.list(.related(568), page: 1)
        let urls = await charts.calls.compactMap(\.url)
        func queryItems(_ url: URL) -> [String: String] {
            let parts = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems ?? []
            return Dictionary(uniqueKeysWithValues: parts.map { ($0.name, $0.value ?? "") })
        }
        try check(urls.count == 5 && urls[0].path.hasSuffix("search") &&
                  queryItems(urls[0]) == ["page":"2","query":"pages:>0","sort":"popular-today"], "unrestricted chart")
        try check(urls[1].path.hasSuffix("galleries/tagged") && queryItems(urls[1]) ==
                  ["tag_id":"29963","page":"1","per_page":"40","sort":"popular-week"], "scoped chart")
        try check(queryItems(urls[2])["sort"] == "popular" && queryItems(urls[3])["tag_id"] == "936" &&
                  queryItems(urls[3])["per_page"] == "32" && urls[4].path.hasSuffix("/568/related") &&
                  queryItems(urls[4]).isEmpty, "total, topic and per-seed related endpoint")
        try check(try await api.list(.popular, page: 1).items.count == 1, "popular is array")
        try check(try await api.detail(.site(8)).pages.map(\.number) == [1,2], "sorted book")
        try check(try await api.favorite(.site(8), desired: true), "empty POST verified")
        _ = try await api.image("galleries/8/thumb.webp", priority: .thumbnail)
        let calls = await mock.calls
        try check(calls.map(\.httpMethod) == ["GET", "GET", "GET", "POST", "GET", "GET", "GET"], "no duplicate writes")
        try check(calls.suffix(2).allSatisfy { $0.value(forHTTPHeaderField: "Authorization") == nil }, "no key on media")
        let reused = try await api.detail(.site(8))
        try check(reused.favorited == nil, "a cached book cannot undo a favorite change")
        let metadata = detail.replacingOccurrences(of: #""tags":[]"#, with:
            #""upload_date":1700000000,"scanlator":"  春社  ","tags":[{"id":1,"type":"tag","name":"Sea","count":45},{"id":2,"type":"artist","name":"A"},{"id":3,"type":"group","name":"Team"},{"id":4,"type":"artist","name":"B"},{"id":3,"type":"group","name":"Team"},{"id":5,"type":"future","name":"New"}]"#)
        let tagAPI = ScriptedHTTP([metadata, page])
        let organized = SiteCatalog(http: tagAPI)
        let organizedCard = try await organized.detail(.site(8)).card
        let sections = organizedCard.tagSections
        try check(sections.map(\.title) == ["作者", "组别", "标签", "其他"] &&
                  sections.flatMap(\.tags).map(\.id) == [2,4,3,1,5], "stable tag sections with multiple artists and unknown kinds")
        try check(organizedCard.uploadDate?.timeIntervalSince1970 == 1_700_000_000 && organizedCard.scanlator == "春社" &&
                  sections[2].tags.first?.count == 45, "detail metadata including real tag counts")
        _ = try await organized.list(.tagged(sections[1].tags[0]), page: 1)
        try check(await tagAPI.calls.last?.url?.query?.contains("tag_id=3") == true, "drill down by ID not the display name")
        _ = try await api.list(.popular, page: 1)
        _ = try await api.refresh(.latest, page: 1)
        try check(await mock.calls.count == 7, "reopening and pulling quickly reuse existing results")
        let simultaneous = ScriptedHTTP([page, page])
        let fresh = SiteCatalog(http: simultaneous)
        try await withThrowingTaskGroup(of: Int.self) { group in
            for _ in 1...20 {
                group.addTask { try await fresh.list(.search("海"), page: 1).items.count }
            }
            for try await count in group { try check(count == 1, "all subscribers see the page") }
        }
        try check(await simultaneous.calls.count == 1, "20 concurrent searches become one GET")
        await fresh.clearCache()
        _ = try await fresh.list(.search("海"), page: 1)
        try check(await simultaneous.calls.count == 2, "clear cache also clears metadata")
        let limited = RateLimitedHTTP()
        let cooling = SiteCatalog(key: temp, http: limited)
        for _ in 0..<3 {
            do {
                _ = try await cooling.favorite(.site(8), desired: true)
                throw CheckFailure(description: "expected server backoff")
            } catch ShelfError.tooMany(let wait) { try check((1...37).contains(wait), "retry window") }
        }
        try check(await limited.calls == 1, "no replay of a throttled write, including repeated taps")
        let budget = Throttle()
        for _ in 0..<8 { try await budget.take(path: "galleries/popular", signedIn: false) }
        let waiting = Task { try await budget.acquire(path: "galleries/popular", signedIn: false) }
        for _ in 0..<1000 {
            if await !budget.status.queued.isEmpty { break }
            await Task.yield()
        }
        try check(await !budget.status.queued.isEmpty, "local budget waits instead of reporting 429")
        waiting.cancel()
        do { try await waiting.value; throw CheckFailure(description: "uncanceled budget wait") }
        catch is CancellationError {}
        try check(await budget.status.queued.isEmpty, "cancel cleans up the countdown")
        let directories = Throttle()
        for i in 0..<15 {
            try await directories.take(path: i.isMultiple(of: 2) ? "tags/artist" : "tags/group", signedIn: false)
        }
        do {
            try await directories.take(path: "tags/character", signedIn: false)
            throw CheckFailure(description: "type changes bypassed shared directory budget")
        } catch ShelfError.tooMany {}
        let media = Throttle()
        try await media.acquire(path: "media", signedIn: false)
        let cover = Task {
            try await media.acquire(path: "media", signedIn: false, priority: .thumbnail)
            return ContinuousClock.now
        }
        let pageRequest = Task {
            try await media.acquire(path: "media", signedIn: false, priority: .visible)
            return ContinuousClock.now
        }
        try check(try await pageRequest.value < cover.value, "a reader page gets the next media slot before thumbnails")
        print("合成请求 / 20 次并发搜索 → 1 次 GET · 3 次限流收藏 → 1 次 POST")
        let tagPage = #"{"result":[{"id":40,"type":"artist","name":"Ink"}],"num_pages":3}"#
        let directory = ScriptedHTTP([tagPage])
        let browsing = SiteCatalog(key: temp, http: directory)
        let artists = try await browsing.directory(.artist, page: 2)
        try check(artists.numPages == 3 && artists.result.first?.id == 40, "tag pagination")
        try check(try await browsing.tags([40]).first?.name == "Ink", "reuse tag details")
        let catalogRequests = await directory.calls
        try check(catalogRequests.count == 1 && catalogRequests[0].url?.path == "/api/v2/tags/artist"
                  && catalogRequests[0].value(forHTTPHeaderField: "Authorization") == nil, "anonymous directory")
        let serverRows = (1...120).map { #"{"id":\#($0),"type":"tag","name":"Tag \#($0)","count":12}"# }
        let serverPage = #"{"result":[\#(serverRows.joined(separator: ","))],"num_pages":41,"per_page":120,"total":4829}"#
        let variable = ScriptedHTTP([serverPage, page, serverPage.replacingOccurrences(of: ":120,\"total\"", with: ":1001,\"total\"")])
        let liveShape = SiteCatalog(key: temp, http: variable)
        let tags = try await liveShape.directory(.tag, page: 1)
        try check(tags.result.count == 120 && tags.numPages == 41, "fixed-size tag page exceeds request limit")
        try check(try await liveShape.list(.tagged(tags.result[119]), page: 1).items.first?.id == .site(8),
                  "last of 120 tags opens its gallery list")
        do {
            _ = try await liveShape.directory(.tag, page: 2)
            throw CheckFailure(description: "invalid directory size accepted")
        } catch ShelfError.invalidResponse {}
        for group in TagGroup.allCases {
            try check(try await !DemoCatalog().directory(group, page: 1).result.isEmpty, "demo directory \(group)")
        }
        let falseReply = SiteCatalog(key: temp, http: ScriptedHTTP([#"{"favorited":true}"#]))
        do {
            _ = try await falseReply.favorite(.site(8), desired: false)
            throw CheckFailure(description: "accepted an unconfirmed delete")
        } catch ShelfError.favoriteUnconfirmed {}
        let gate = Throttle()
        let now = Date()
        for _ in 1...8 { try await gate.take(path: "galleries/popular", signedIn: false, now: now) }
        do {
            try await gate.take(path: "galleries/popular", signedIn: false, now: now)
            throw CheckFailure(description: "budget not enforced")
        } catch ShelfError.tooMany(60) {}
        try await gate.take(path: "galleries/popular", signedIn: false, now: now.addingTimeInterval(61))
        await gate.hold(42, now: now)
        let restored = Throttle(resumeUntil: await gate.status.serverUntil)
        do {
            try await restored.acquire(path: "search", signedIn: false)
            throw CheckFailure(description: "relaunch discarded Retry-After")
        } catch ShelfError.tooMany(let seconds) {
            try check((1...42).contains(seconds), "relaunch waits only for the remaining time")
        }
        let expired = Throttle(resumeUntil: now.addingTimeInterval(-1))
        try await expired.acquire(path: "search", signedIn: false)
        try check(await expired.status.serverUntil == nil, "a stale timer does not block a fresh launch")
        do {
            try await gate.take(path: "media", signedIn: false, now: now)
            throw CheckFailure(description: "media should back off too")
        } catch ShelfError.tooMany(42) {}
        let resume = ResumeInfo(url: URL(fileURLWithPath: "/unused"), offset: 17, validator: "abc")
        let response = HTTPURLResponse(url: request.url!, statusCode: 206, httpVersion: nil,
                                      headerFields: ["ETag": "abc", "Content-Range": "bytes 17-40/41"])!
        try check(try resume.checkRange(response) == 41, "partial range check")
        let stale = HTTPURLResponse(url: request.url!, statusCode: 206, httpVersion: nil,
                                   headerFields: ["ETag": "changed", "Content-Range": "bytes 17-40/41"])!
        try expectError(.corruptArchive) { _ = try resume.checkRange(stale) }
    }
}
