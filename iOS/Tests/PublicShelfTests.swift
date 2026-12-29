#if os(iOS) && canImport(NHShelfRust)
import XCTest
@testable import NHShelf

final class PublicShelfTests: XCTestCase {
    private let service = PublicShelf(owner: .account(777), alias: "fixture", device: "apple")
    private let card = Card(id: .site(42), title: "Private title", cover: .remote(path: "galleries/314/1.jpg", thumbnail: true), pageCount: 10)
    private func snapshot() -> PortableShelf {
        var library = Library()
        library[card.id] = Entry(card: card)
        library[card.id]?.bookmarks = [3]
        library[card.id]?.downloaded = true
        return PortableShelf(profile: "account-777", library: library, options: AppOptions(), credential: Data("secret".utf8))
    }

    func testExportAndReplay() throws {
        var copy = snapshot()
        copy.library.markFavorite(card, true)
        copy.library.record(card, page: 8)
        let first = try service.export(copy)
        copy.library.record(card, page: 2)
        copy.library.markFavorite(card, false)
        copy.library[card.id]?.laterAt = .now
        let second = Card(id: .site(43), title: "Private title", cover: .bundled(1), pageCount: 12)
        copy.library.markFavorite(second, true)
        copy.library.record(second, page: 11, lastVisible: 12)
        let sample = try service.export(copy, previous: first)
        let text = String(decoding: sample, as: UTF8.self)
        for token in ["secret", "account-777", "Private title", "credential", "bookmarks"] {
            XCTAssertFalse(text.contains(token))
        }
        print("APPLE_V1_SAMPLE " + text)
        var target = snapshot()
        target.library[second.id] = Entry(card: second)
        let result = try service.receive(sample, into: target)
        target.library = result.library
        XCTAssertEqual(target.library[card.id]?.page, 2)
        XCTAssertEqual(target.library[card.id]?.lastVisible, 2)
        XCTAssertEqual(target.library[card.id]?.bookmarks, [3])
        XCTAssertTrue(target.library[card.id]?.downloaded == true)
        XCTAssertNotNil(target.library[card.id]?.laterAt)
        XCTAssertTrue(target.library[second.id]?.favorite == true)
        XCTAssertTrue(target.library[second.id]?.finished == true)
        XCTAssertEqual(try service.receive(sample, into: target, previous: result.baseline).library, target.library)
        let delta = try service.export(target, previous: result.baseline, delta: true)
        XCTAssertTrue(String(decoding: delta, as: UTF8.self).contains(#""records":[]"#))
        XCTAssertEqual(try service.export(target, previous: result.baseline), sample)
    }

    #if targetEnvironment(simulator)
    func testClientFiles() throws {
        let folder = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples/exchange").standardizedFileURL
        func read(_ name: String) throws -> Data {
            try Data(contentsOf: folder.appendingPathComponent(name + "-v1.json"))
        }
        let exchange = PublicShelf(owner: .account(77), alias: "account-77", device: "apple")
        let windows = try read("windows"), android = try read("android")
        let expected = try read("merged"), empty = try read("empty-delta")
        for (first, second) in [(windows, android), (android, windows)] {
            var copy = PortableShelf(profile: "account-77", library: Library(), options: AppOptions(), credential: nil)
            for id in [42,43] {
                copy.library[.site(id)] = Entry(card: Card(id: .site(id), title: "Fixture", cover: .bundled(0), pageCount: 10))
            }
            let initial = try exchange.receive(first, into: copy)
            copy.library = initial.library
            XCTAssertEqual(copy.library[.site(42)]?.page, first == android ? 2 : 9)
            let result = try exchange.receive(second, into: copy, previous: initial.baseline)
            copy.library = result.library
            XCTAssertEqual(result.baseline, expected)
            XCTAssertEqual(copy.library[.site(42)]?.page, 9)
            XCTAssertEqual(copy.library[.site(42)]?.favorite, false)
            XCTAssertEqual(copy.library[.site(43)]?.favorite, true)
            XCTAssertEqual(try exchange.export(copy, previous: result.baseline, delta: true), empty)
            XCTAssertEqual(AppleCore.exchange(result.baseline, android, delta: true), empty)
        }
    }
    #endif

    func testOfflineAndIsolation() throws {
        var copy = snapshot()
        copy.library.markFavorite(card, true)
        copy.library.record(card, page: 8)
        let base = try service.export(copy)
        copy.library.record(card, page: 2)
        let peer = Data(#"{"version":1,"profile":"fixture","records":[{"work":"site-42","edition":"work","field":"favorite","device":"pc","revision":2,"value":null,"extensions":{"custom":"keep"}},{"work":"site-42","edition":"media-314-pages-10","field":"reading","device":"android","revision":2,"value":{"page":9,"furthest":9,"total":10}},{"work":"site-42","edition":"media-999-pages-10","field":"reading","device":"pc","revision":5,"value":{"page":4,"furthest":4,"total":10}}]}"#.utf8)
        let result = try service.receive(peer, into: copy, previous: base)
        copy.library = result.library
        XCTAssertFalse(try XCTUnwrap(copy.library[card.id]).favorite)
        XCTAssertEqual(copy.library[card.id]?.page, 2)
        XCTAssertTrue(String(decoding: result.baseline, as: UTF8.self).contains(#""furthest":9"#))
        copy.library.markFavorite(card, true)
        copy.library[card.id]?.resetReading(clearHistory: false)
        let updated = try service.export(copy, previous: result.baseline)
        XCTAssertTrue(String(decoding: updated, as: UTF8.self).contains(#""custom":"keep""#))
        let cleared = try service.receive(updated, into: PortableShelf(profile: copy.profile, library: result.library,
            options: copy.options, credential: nil), previous: result.baseline)
        XCTAssertEqual(cleared.library[card.id]?.page, 0)
        XCTAssertTrue(cleared.library[card.id]?.favorite == true)
        XCTAssertThrowsError(try service.receive(Data(#"{"version":1,"profile":"other","records":[]}"#.utf8), into: copy))
        XCTAssertThrowsError(try PublicShelf(owner: .guest, alias: "fixture", device: "other").export(copy))
    }
}
#endif
