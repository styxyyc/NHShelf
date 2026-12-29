#if targetEnvironment(simulator) && canImport(NHShelfRust)
import XCTest
import CryptoKit
@testable import NHShelf

final class ExchangeFileTests: XCTestCase {
    private var fixtures: URL {
        URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../../Core/samples/exchange").standardizedFileURL
    }

    @MainActor func testPreviewConfirmAndRestart() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .account(77), sandbox: root)
        let disk = DiskShelf(paths: paths)
        try paths.prepare()
        var library = Library()
        for id in [42,43] {
            library[.site(id)] = Entry(card: Card(id: .site(id), title: "Synthetic", cover: .bundled(0), pageCount: 10))
        }
        let store = ShelfStore(profile: paths.profile, service: DemoCatalog(), disk: disk, library: library)
        let input = fixtures.appendingPathComponent("android-v1.json")
        let preview = try await disk.prepareExchange(library, input: input).0
        let before = try await disk.exchangeBaseline()
        XCTAssertNil(before)
        XCTAssertEqual(store.library, library)
        XCTAssertTrue(preview.summary.contains("进度变化 1"))
        try await store.applyExchange(preview)
        let reopened = DiskShelf(paths: paths)
        let saved = try await reopened.exchangeBaseline()
        XCTAssertEqual(saved, preview.baseline)
        let restored = try JSONDecoder().decode(Library.self, from: Data(contentsOf: paths.snapshot))
        XCTAssertEqual(restored[.site(42)]?.page, 2)
        XCTAssertEqual(restored[.site(42)]?.lastVisible, 2)
        XCTAssertTrue(restored[.site(43)]?.favorite == true)
        let replay = try await reopened.prepareExchange(restored, input: input).0
        XCTAssertEqual(replay.library, restored)
        let empty = try await reopened.prepareExchange(restored, delta: true).1
        XCTAssertEqual(empty, try Data(contentsOf: fixtures.appendingPathComponent("empty-delta-v1.json")))
        var edited = restored
        edited.record(try XCTUnwrap(restored[.site(42)]?.card), page: 3)
        let full = try await reopened.prepareExchange(edited)
        XCTAssertTrue(String(decoding: full.1, as: UTF8.self).contains(#""furthest":8"#))
        let uncommitted = try await reopened.exchangeBaseline()
        XCTAssertEqual(uncommitted, saved)
        let guest = DiskShelf(paths: Paths(profile: .guest, sandbox: root))
        let separate = try await guest.exchangeBaseline()
        XCTAssertNil(separate)
        let wrong = root.appendingPathComponent("wrong.json")
        try Data(#"{"version":2,"profile":"account-77","records":[]}"#.utf8).write(to: wrong)
        do { _ = try await reopened.prepareExchange(edited, input: wrong); XCTFail() } catch is ExchangeIssue {}
        let unchanged = try await reopened.exchangeBaseline()
        XCTAssertEqual(unchanged, saved)
        await store.deactivate()
    }

    func testCompetingPositionsAndSharedBaseline() throws {
        XCTAssertEqual(AppleCore.abiVersion, 1)
        let apple = try Data(contentsOf: URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("AppleShelf-account-77-v1.json"))
        let pc = try Data(contentsOf: fixtures.appendingPathComponent("windows-v1.json"))
        let android = try Data(contentsOf: fixtures.appendingPathComponent("android-v1.json"))
        let empty = try Data(contentsOf: fixtures.appendingPathComponent("empty-delta-v1.json"))
        func merged(_ a: Data, _ b: Data, delta: Bool = false) throws -> Data {
            try XCTUnwrap(AppleCore.exchange(a, b, delta: delta))
        }
        let full = try merged(apple, pc)
        XCTAssertEqual(full, try merged(pc, apple))
        let code = ExchangeFile.newCode()
        let opened = try ExchangeFile.decode(ExchangeFile.seal(full, code: code), code: code)
        let object = try XCTUnwrap(JSONSerialization.jsonObject(with: opened) as? [String: Any])
        let rows = try XCTUnwrap(object["records"] as? [[String: Any]])
        let row = try XCTUnwrap(rows.first { $0["field"] as? String == "reading" })
        XCTAssertEqual(row["device"] as? String, "desktop")
        XCTAssertEqual(row["value"] as? [String: Int], ["page":9, "furthest":9, "total":10])
        let ext = try XCTUnwrap(row["extensions"] as? [String: Any])
        XCTAssertEqual(ext["appleDevice"] as? String, "apple")
        XCTAssertEqual(ext["appleRevision"] as? Int, 2)
        XCTAssertEqual(ext["appleFinished"] as? Bool, false)
        XCTAssertEqual(try merged(full, apple, delta: true), empty)
        let latest = try merged(full, android)
        let changes = try merged(full, android, delta: true)
        XCTAssertEqual(try merged(full, changes), latest)
        XCTAssertNotEqual(try merged(apple, changes), latest)
        XCTAssertEqual(try merged(apple, latest), latest)
    }

    func testCompatibleSample() throws {
        let service = PublicShelf(owner: .account(77), alias: "account-77", device: "apple")
        var copy = PortableShelf(profile: "account-77", library: Library(), options: AppOptions(), credential: nil)
        let card = Card(id: .site(42), title: "Synthetic", cover: .bundled(0), pageCount: 10)
        copy.library.record(card, page: 7)
        copy.library.markFavorite(card, true)
        let first = try service.export(copy)
        copy.library.record(card, page: 3)
        let sample = try service.export(copy, previous: first)
        print("APPLE_ACCOUNT_SAMPLE " + String(decoding: sample, as: UTF8.self))
        for name in ["windows","android"] {
            let other = try Data(contentsOf: fixtures.appendingPathComponent(name + "-v1.json"))
            XCTAssertNotNil(AppleCore.exchange(sample, other, delta: false))
        }
    }

    func testPackages() throws {
        let data = try Data(contentsOf: fixtures.appendingPathComponent("merged-v1.json"))
        let code = ExchangeFile.newCode()
        var package = try ExchangeFile.seal(data, code: code)
        XCTAssertEqual(try ExchangeFile.decode(package, code: code), data)
        XCTAssertThrowsError(try ExchangeFile.decode(package, code: ExchangeFile.newCode()))
        package[package.count-1] ^= 1
        XCTAssertThrowsError(try ExchangeFile.decode(package, code: code))
        XCTAssertThrowsError(try ExchangeFile.decode(Data("NHSF2".utf8), code: code))
        let body = Data("{\"version\":1,\"exchange\":".utf8) + data + Data("}".utf8)
        let combined = try XCTUnwrap(AES.GCM.seal(body, using: SymmetricKey(data: XCTUnwrap(Data(base64Encoded: code)))).combined)
        let urlCode = code.replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
        let clear = try ExchangeFile.decode(Data([1]) + combined, code: urlCode, android: true)
        XCTAssertEqual(AppleCore.exchange(clear, data, delta: false), data)
        let records = Data([0]) + body
        let digest = SHA256.hash(data: records).map { String(format:"%02x",$0) }.joined()
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("NHShelf-\(digest).nhrecords")
        defer { try? FileManager.default.removeItem(at: url) }
        try records.write(to: url)
        XCTAssertEqual(AppleCore.exchange(try ExchangeFile.read(url, code: ""), data, delta: false), data)
        try (records + Data([0])).write(to: url)
        XCTAssertThrowsError(try ExchangeFile.read(url, code: ""))
    }

    func testAndroidArchive() throws {
        let code = ExchangeFile.newCode()
        let data = try Data(contentsOf: fixtures.appendingPathComponent("android-v1.json"))
        let body = Data("{\"version\":1,\"exchange\":".utf8) + data + Data("}".utf8)
        let key = SymmetricKey(data: try XCTUnwrap(Data(base64Encoded: code)))
        let manifest = Data([1]) + (try XCTUnwrap(AES.GCM.seal(body, using: key).combined))
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".zip")
        defer { try? FileManager.default.removeItem(at: file) }
        try ComicArchive.write(to: file, count: 1) { _ in (manifest, "png") }
        var zip = try Data(contentsOf: file)
        // Both ZIP headers use the same nine-byte name.
        for _ in 0..<2 {
            let range = try XCTUnwrap(zip.range(of: Data("00001.png".utf8)))
            zip.replaceSubrange(range, with: "shelf.dat".utf8)
        }
        try zip.write(to: file)
        let result = try ExchangeFile.read(file, code: code)
        XCTAssertEqual(AppleCore.exchange(result, data, delta: false), data)
        XCTAssertThrowsError(try ExchangeFile.read(file, code: ExchangeFile.newCode()))
    }

    func testDesktopPacket() throws {
        let folder = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../.build/packet-check").standardizedFileURL
        let file = folder.appendingPathComponent("win.nhbackup")
        guard FileManager.default.fileExists(atPath: file.path) else { throw XCTSkip("Local .NET fixture required") }
        let code = try String(contentsOf: folder.appendingPathComponent("test-code"), encoding: .utf8)
        let data = try ExchangeFile.read(file, code: code)
        let expected = try Data(contentsOf: fixtures.appendingPathComponent("merged-v1.json"))
        XCTAssertEqual(AppleCore.exchange(data, expected, delta: false), expected)
        let output = try ExchangeFile.seal(expected, code: code)
        try output.write(to: folder.appendingPathComponent("apple.nhbackup"))
    }
}
#endif
