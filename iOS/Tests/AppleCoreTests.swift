#if os(iOS) && targetEnvironment(simulator)
import XCTest
import UIKit
#if canImport(NHShelfRust)
import NHShelfRust
#endif
@testable import NHShelf

final class AppleCoreTests: XCTestCase {
    #if canImport(NHShelfRust)
    #if DEBUG && NHSHELF_DISCOVERY
    func testDiscoveryStaticParity() throws {
        XCTAssertEqual(AppleCore.abiVersion, 1)
        let file = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("DiscoveryParity.json")
        let expected = try JSONDecoder().decode([String: [String]].self, from: Data(contentsOf: file))
        let batches = expectation(description: "Rust returned every rank batch")
        batches.expectedFulfillmentCount = expected.count
        let actual = RecommendationRanker.$observeBatch.withValue({ used in
            XCTAssertTrue(used, "Unexpected Swift fallback")
            batches.fulfill()
        }) { DiscoveryParity.run() }
        wait(for: [batches], timeout: 1)
        XCTAssertEqual(actual, expected)
    }

    func testTopicsAndTail() throws {
        let rain = Tag(id: 10, type: "tag", name: "rain", count: 20)
        let author = Tag(id: 20, type: "artist", name: "north", count: 20)
        let sun = Tag(id: 30, type: "tag", name: "sun", count: 5)
        let group = Tag(id: 40, type: "group", name: "blue", count: 50000)
        func card(_ id: Int, _ tags: [Tag]) -> Card {
            Card(id: .site(id), title: "Test \(id)", cover: .bundled(0), pageCount: 24, favorites: 0, tags: tags)
        }
        let seed = card(1, [rain, author])
        let read = card(2, [rain, sun])
        let liked = card(3, [group])
        var input = RecommendationInput(mode: .favorites, favorites: [seed])
        input.known = Dictionary(uniqueKeysWithValues: [rain, author, sun, group].map { ($0.id, $0) })
        input.reading = [TasteSignal(card: read, strength: 1)]
        input.votes = [TasteSignal(card: liked, strength: 0.4)]
        XCTAssertEqual(input.sharedTopics(), [10, 40])
        XCTAssertEqual(input.topics(), input.nativeTopics())
        input.options.excluded = ["group:blue"]
        input.round = 1
        XCTAssertEqual(input.sharedTopics(), input.nativeTopics())
        XCTAssertFalse(input.topics().contains(40))
        input.mode = .similar
        input.seed = seed
        XCTAssertEqual(input.sharedTopics(), input.nativeTopics())
        input.mode = .daily
        input.seed = nil
        XCTAssertEqual(input.sharedTopics(), [])
        var edition = card(5, [rain, author])
        edition.title = seed.title
        let pool = [seed, read, liked, edition].map { Suggestion(card: $0) }
        let base = RecommendationBackground(pool: pool, known: input.known)
        let prefix = [card(6, [rain, author])]
        let calls = expectation(description: "Rust tail after feedback and undo")
        calls.expectedFulfillmentCount = 3
        func tail(_ votes: [TasteSignal]) -> [RecommendationChoice] {
            input.votes = votes
            let ranker = RecommendationRanker(input: input, background: base)
            let actual = RecommendationRanker.$observeBatch.withValue({ used in
                XCTAssertTrue(used)
                calls.fulfill()
            }) { ranker.rank(pool, limit: 4, prefix: prefix) }
            let expected = ranker.legacyRank(pool, limit: 4, prefix: prefix, collapseEditions: true)
            XCTAssertEqual(actual.map { $0.card.id }, expected.map { $0.card.id })
            for (pick, old) in zip(actual, expected) {
                XCTAssertEqual(pick.score, old.score, accuracy: 0.000001)
                XCTAssertEqual(pick.reasons, old.reasons)
            }
            print("TAIL", actual.map { ($0.card.id.key, $0.score) })
            return actual
        }
        let before = tail([])
        XCTAssertEqual(before.count, 3)
        let after = tail([TasteSignal(card: liked, strength: 1)])
        let original = try XCTUnwrap(before.first { $0.card.id == liked.id })
        let boosted = try XCTUnwrap(after.first { $0.card.id == liked.id })
        XCTAssertGreaterThan(boosted.score, original.score)
        let undone = tail([])
        XCTAssertEqual(undone.map { $0.card.id }, before.map { $0.card.id })
        XCTAssertEqual(undone.map(\.score), before.map(\.score))
        wait(for: [calls], timeout: 1)
    }

    @MainActor func testDiscoveryPageAndExposure() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        func page(_ ids: [Int]) -> String {
            let rows = ids.map { id in
                #"{"id":\#(id),"english_title":"Test","thumbnail":"galleries/42/t.jpg","num_pages":10}"#
            }
            return #"{"result":[\#(rows.joined(separator: ","))],"num_pages":2,"per_page":3}"#
        }
        let api = SiteCatalog(http: ScriptedHTTP([page([1,2,3]), page([2,4,5])]))
        let store = ShelfStore(profile: .guest, service: api, disk: DiskShelf(paths: paths), library: Library())
        let results = Results()
        let feed = Feed.chart(.week, language: nil)
        let calls = expectation(description: "Two chart pages, one append, one candidate filter")
        calls.expectedFulfillmentCount = 4
        await AppleCore.$observePage.withValue({ calls.fulfill() }) {
            await results.fetch(feed, in: store, reset: true)
            await results.fetch(feed, in: store)
            XCTAssertEqual(results.cards.compactMap(\.id.remote), [1,2,3,4,5])
            XCTAssertEqual(results.ranks[.site(2)], 2)
            XCTAssertEqual(results.ranks[.site(4)], 5)
            var input = RecommendationInput(mode: .daily)
            input.omittedKeys = [BookID.site(2).key]
            input.omitted = [.site(4)]
            let pool = results.cards.map { Suggestion(card: $0) }
            let eligible = input.eligible(pool + pool, keeping: Array(results.cards.prefix(1)))
            XCTAssertEqual(eligible.compactMap(\.card.id.remote), [3,5])
        }
        await fulfillment(of: [calls], timeout: 1)
        await store.deactivate()
    }
    #endif

    func testStrictDeflateAndRawOrder() throws {
        XCTAssertEqual(AppleCore.abiVersion, 1)
        let compressed = Data([51,52,50,54,49,53,51,183,176,4,0])
        let crc: UInt32 = 0xcbf43926
        XCTAssertEqual(try AppleCore.inflate(compressed, size: 9, crc: crc), Data("123456789".utf8))
        XCTAssertThrowsError(try AppleCore.inflate(compressed + Data([1,2,3,4]), size: 9, crc: crc))
        XCTAssertThrowsError(try AppleCore.inflate(compressed.dropLast(), size: 9, crc: crc))
        XCTAssertThrowsError(try AppleCore.inflate(compressed, size: 8, crc: crc))
        XCTAssertThrowsError(try AppleCore.inflate(compressed, size: 9, crc: 0))

        let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples/catalog.cbz").standardizedFileURL
        var raw: OpaquePointer?
        var count = 0
        XCTAssertEqual(nh_raw_open(url.path, &raw, &count), 0)
        let book = try XCTUnwrap(raw)
        defer { nh_close(book) }
        XCTAssertEqual(count, 5)
        let archive = try ComicArchive(url: url)
        for (index, name) in ["漫画/10.png", "漫画/2.png", "漫画/1.png", "notes.txt", "漫画/ComicInfo.xml"].enumerated() {
            var info = NHEntry()
            XCTAssertTrue(nh_raw_info(book, index, &info))
            let actual = String(decoding: UnsafeBufferPointer(start: info.name, count: info.name_len), as: UTF8.self)
            XCTAssertEqual(actual, name)
            guard let page = archive.entries.firstIndex(where: { $0.name == name }) else { continue }
            var data = Data(count: Int(info.size))
            XCTAssertTrue(data.withUnsafeMutableBytes {
                nh_raw_read(book, index, info.crc, $0.bindMemory(to: UInt8.self).baseAddress, $0.count)
            })
            XCTAssertEqual(data, try archive.contents(at: page))
        }
    }

    func testArchivePipeline() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let url = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples/catalog.cbz").standardizedFileURL
        let archive = try ComicArchive(url: url)
        let book = try await LocalBooks(paths: paths).installArchive(url)
        XCTAssertEqual(book.card.original, "海 & 风")
        XCTAssertEqual(book.pages.count, 3)
        for i in archive.entries.indices {
            let page = try Data(contentsOf: paths.page(book.card.id, i+1))
            XCTAssertEqual(AppleCore.crc32(page), archive.entries[i].checksum)
            XCTAssertEqual(page, try archive.contents(at: i))
        }
        XCTAssertEqual(AppleCore.crc32(Data("56789".utf8), previous: AppleCore.crc32(Data("1234".utf8))), 0xcbf43926)
        let stored = root.appendingPathComponent("stored.cbz")
        let formats = ["heic","heif","tiff","jpg","webp","png"]
        try ComicArchive.write(to: stored, count: formats.count) { (Data([UInt8($0)]), formats[$0-1]) }
        let zip = try ComicArchive(url: stored)
        XCTAssertEqual(zip.entries.count, formats.count)
        XCTAssertEqual(try zip.contents(at: 0), Data([1]))
        var bytes = try Data(contentsOf: stored)
        bytes[30 + zip.entries[0].name.utf8.count] ^= 1
        try bytes.write(to: stored)
        XCTAssertThrowsError(try zip.contents(at: 0))
    }

    func testNativeCompatibility() throws {
        let xml = "<ComicInfo><Group>Studio</Group><Publisher>Press</Publisher><Characters>A,B</Characters><Number>2</Number></ComicInfo>"
        XCTAssertEqual(AppleCore.comicInfo(Data(xml.utf8), xml: xml)?["Characters"], "A,B")
        var card = Card(id: .local(UUID()), title: "Sample", cover: .bundled(0), pageCount: 3)
        ComicMetadata(Data(xml.utf8))?.apply(to: &card)
        XCTAssertEqual(card.tags.map(\.name), ["Studio","Press","A","B"])
        XCTAssertEqual(card.volume, "2")
        let special = "<ComicInfo><Title>A</Title><Title><![CDATA[B]]></Title><Volume>V</Volume></ComicInfo>"
        ComicMetadata(Data(special.utf8))?.apply(to: &card)
        XCTAssertEqual(card.original, "B")
        XCTAssertEqual(card.volume, "V")
        XCTAssertEqual(AppleCore.coverPage(count: 3, saved: 2), 2)
        XCTAssertEqual(AppleCore.coverPage(count: 3, saved: nil), 1)
        XCTAssertTrue(AppleCore.plainMatch("Painter42", "ter4"))
        XCTAssertFalse(AppleCore.plainMatch("A-B", "ab"))
        XCTAssertTrue(AppleCore.plainMatch("月海", "海"))
        let response = try XCTUnwrap(HTTPURLResponse(url: URL(fileURLWithPath: "/unused"), statusCode: 206,
            httpVersion: nil, headerFields: ["ETag":"\"a\"", "Content-Range":"bytes 1-2/3", "Content-Length":"-1"]))
        XCTAssertThrowsError(try ResumeInfo(url: response.url!, offset: 1, validator: "\"a\"").checkRange(response))
    }

    func testExchange() throws {
        let pc = Data(#"{"version":1,"profile":"test","records":[{"work":"site-7","edition":"work","field":"favorite","device":"pc","revision":1,"value":true},{"work":"site-7","edition":"media-8-pages-20","field":"reading","device":"pc","revision":1,"value":{"page":12,"furthest":16,"total":20}}]}"#.utf8)
        let android = Data(#"{"version":1,"profile":"test","records":[{"work":"site-7","edition":"work","field":"favorite","device":"android","revision":2,"value":null},{"work":"site-7","edition":"media-8-pages-20","field":"reading","device":"android","revision":2,"value":{"page":2,"furthest":4,"total":20}},{"work":"site-7","edition":"work","field":"later","device":"android","revision":1,"value":true}]}"#.utf8)
        let merged = try XCTUnwrap(AppleCore.exchange(pc, android, delta: false))
        XCTAssertEqual(AppleCore.exchange(android, pc, delta: false), merged)
        func records(_ data: Data) throws -> [[String: Any]] {
            let doc = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
            return try XCTUnwrap(doc["records"] as? [[String: Any]])
        }
        let rows = try records(merged)
        XCTAssertEqual(rows.count, 3)
        func value(_ field: String) -> Any? { rows.first { $0["field"] as? String == field }?["value"] }
        XCTAssertTrue(value("favorite") is NSNull)
        XCTAssertEqual(value("later") as? Bool, true)
        XCTAssertEqual(value("reading") as? [String:Int], ["page":2,"furthest":16,"total":20])
        XCTAssertTrue(try records(XCTUnwrap(AppleCore.exchange(merged, android, delta: true))).isEmpty)
        XCTAssertNil(AppleCore.exchange(pc, Data(#"{"version":1,"profile":"other","records":[]}"#.utf8), delta: false))
    }

    func testBusinessRules() throws {
        let xml = "<ComicInfo><Title>海 &amp; 风</Title><Writer>Lee</Writer><LanguageISO>zh-Hans</LanguageISO><Tags>旅行</Tags></ComicInfo>"
        XCTAssertEqual(AppleCore.comicInfo(Data(xml.utf8), xml: xml)?["Title"], "海 & 风")
        let extended = "<ComicInfo><Title>A</Title><Title>B</Title><Group>X</Group></ComicInfo>"
        XCTAssertNil(AppleCore.comicInfo(Data(extended.utf8), xml: extended))
        XCTAssertNotNil(ComicMetadata(Data(extended.utf8)))
        let hot = Data(#"[{"id":1},{"id":1},{"id":2,"blacklisted":true}]"#.utf8)
        let doc = try XCTUnwrap(AppleCore.listing(hot, hot: true))
        XCTAssertEqual(String(decoding: doc, as: UTF8.self), #"{"result":[{"id":1}]}"#)
        let url = URL(fileURLWithPath: "/unused")
        let resume = ResumeInfo(url: url, offset: 17, validator: "\"abc\"")
        func response(_ length: String) throws -> HTTPURLResponse {
            try XCTUnwrap(HTTPURLResponse(url: url, statusCode: 206, httpVersion: nil,
                headerFields: ["ETag":"\"abc\"", "Content-Range":"bytes 17-40/41", "Content-Length":length]))
        }
        XCTAssertEqual(try resume.checkRange(response("24")), 41)
        XCTAssertThrowsError(try resume.checkRange(response("23")))
    }

    @MainActor func testPages() throws {
        let samples = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples").standardizedFileURL
        let url = samples.appendingPathComponent("pages.cbz")
        print("Rust crate", AppleCore.version)
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.first as? UIWindowScene)
        let window = try XCTUnwrap(scene.windows.first { !$0.isHidden })
        let view = UIImageView(frame: window.bounds)
        window.addSubview(view)
        defer { view.removeFromSuperview() }
        weak var released: AppleCore.Book?
        do {
            let book = try AppleCore.Book(url)
            released = book
            XCTAssertEqual(book.count, 3)
            let native = try ComicArchive(url: url)
            for index in [0, 1, 2, 0] {
                let name = String(decoding: try book.read(index, nameOnly: true), as: UTF8.self)
                XCTAssertEqual(name, "漫画/\([1,2,10][index]).png")
                let data = try book.read(index)
                XCTAssertEqual(data, try native.contents(at: index))
                view.image = try XCTUnwrap(UIImage(data: data))
                let rendered = UIGraphicsImageRenderer(size: CGSize(width: 1, height: 1)).image { _ in
                    view.drawHierarchy(in: CGRect(x: 0, y: 0, width: 1, height: 1), afterScreenUpdates: true)
                }
                let context = try XCTUnwrap(CGContext(data: nil, width: 1, height: 1, bitsPerComponent: 8,
                    bytesPerRow: 4, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
                context.draw(try XCTUnwrap(rendered.cgImage), in: CGRect(x: 0, y: 0, width: 1, height: 1))
                let pixel = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
                XCTAssertEqual(Int(pixel[index]), index == 1 ? 128 : 255, accuracy: 2)
                XCTAssertLessThan(pixel[(index+1)%3], 3)
                XCTAssertLessThan(pixel[(index+2)%3], 3)
            }
        }
        XCTAssertNil(released)
        XCTAssertThrowsError(try AppleCore.Book(samples.appendingPathComponent("truncated.cbz")))
        _ = try AppleCore.Book(url)
    }
    #else
    func testNeedsCore() throws { throw XCTSkip("Run Scripts/apple-core.sh first") }
    #endif
}
#endif
