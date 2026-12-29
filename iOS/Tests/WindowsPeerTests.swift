#if targetEnvironment(simulator) && canImport(NHShelfRust)
import XCTest
import SwiftUI
@testable import NHShelf

final class WindowsPeerTests: XCTestCase {
    @MainActor func testShelfDelta() async throws {
        struct Ticket: Decodable { let port: Int; let code: String }
        let file = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../.build/r4host/ticket").standardizedFileURL
        guard FileManager.default.fileExists(atPath: file.path) else { throw XCTSkip("Isolated MobileHost required") }
        let ticket = try JSONDecoder().decode(Ticket.self, from: Data(contentsOf: file))
        let profile = Profile.account(-Int.random(in: 1000...9999999))
        let key = SecureItem(service: "windows-progress", name: profile.key)
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? key.removeWindowsPeer(); try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: profile, sandbox: root)
        try paths.prepare()
        var library = Library()
        let card = Card(id: .site(42), title: "Synthetic", cover: .bundled(0), pageCount: 10)
        library.record(card, page: 4)
        library.markFavorite(card, true)
        let store = ShelfStore(profile: profile, service: DemoCatalog(), disk: DiskShelf(paths: paths), library: library)
        let sync = store.windows
        try await sync.pair("127.0.0.1:\(ticket.port)", code: ticket.code, remember: false)
        let entry = try XCTUnwrap(store.library[card.id])
        try await sync.compare(entry, store: store)
        try await sync.synchronize(entry, store: store, upload: false, automatic: true, includeShelf: true)
        let peer = try JSONDecoder().decode(Link.self, from: XCTUnwrap(key.read())).peer
        let initial = try XCTUnwrap(sync.remote)
        let unchanged = try await peer.exchange(initial, value: nil)
        XCTAssertNil(unchanged)
        store.later(card, add: true)
        store.record(card, page: 7)
        for _ in 0..<80 where sync.automatic?.point?.later != true {
            try await Task.sleep(for: .milliseconds(100))
        }
        let updated = try await peer.read(card, profile: profile.key)
        XCTAssertTrue(updated.value.later)
        XCTAssertEqual(updated.page, 7)
        var pc = updated.value
        pc.favorite = false
        pc.page = 2
        _ = try await peer.exchange(updated, value: pc)
        sync.schedule(store)
        for _ in 0..<80 where sync.automatic?.page != 2 {
            try await Task.sleep(for: .milliseconds(100))
        }
        XCTAssertEqual(store.library[card.id]?.page, 2)
        XCTAssertEqual(store.library[card.id]?.favorite, false)
        XCTAssertEqual(sync.automatic?.point?.furthest, 7)
        try await sync.disconnect()
        await store.deactivate()
    }

    private struct Link: Decodable { let peer: WindowsPeer }

    @MainActor func testAutomaticScope() async throws {
        struct Ticket: Decodable { let port: Int; let code: String }
        let file = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../.build/peer-check/auto/ticket").standardizedFileURL
        guard FileManager.default.fileExists(atPath: file.path) else { throw XCTSkip("Isolated MobileHost required") }
        let ticket = try JSONDecoder().decode(Ticket.self, from: Data(contentsOf: file))
        let profile = Profile.account(-Int.random(in: 1000...9999999))
        let key = SecureItem(service: "windows-progress", name: profile.key)
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? key.removeWindowsPeer(); try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: profile, sandbox: root)
        try paths.prepare()
        var library = Library()
        let card = Card(id: .site(42), title: "Synthetic", cover: .bundled(0), pageCount: 10)
        library.record(card, page: 1)
        let store = ShelfStore(profile: profile, service: DemoCatalog(), disk: DiskShelf(paths: paths), library: library)
        let sync = store.windows
        try await sync.pair("127.0.0.1:\(ticket.port)", code: ticket.code, remember: false)
        XCTAssertNil(sync.automatic)
        let entry = try XCTUnwrap(store.library[card.id])
        try await sync.compare(entry, store: store)
        try await sync.synchronize(entry, store: store, upload: false, automatic: true)
        XCTAssertEqual(store.library[card.id]?.page, 4)
        store.record(card, page: 7)
        for _ in 0..<60 where sync.automatic?.page != 7 {
            try await Task.sleep(for: .milliseconds(100))
        }
        XCTAssertEqual(sync.automatic?.page, 7)
        let reloaded = WindowsSync(profile: profile)
        reloaded.restore()
        XCTAssertEqual(reloaded.automatic?.page, 7)
        store.record(card, page: 9)
        store.privateMode = true
        try await Task.sleep(for: .milliseconds(2200))
        store.privateMode = false
        try await sync.compare(XCTUnwrap(store.library[card.id]), store: store)
        XCTAssertEqual(sync.remote?.page, 7)
        var changed = entry
        changed.card.mediaID = "777"
        XCTAssertFalse(try XCTUnwrap(sync.automatic).matches(changed))
        try sync.stopAutomatic()
        try await sync.disconnect()
        XCTAssertNil(sync.address)
        await store.deactivate()
    }

    @MainActor func testNewForms() throws {
        let profile = Profile.account(-Int.random(in: 1000...9999999))
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: profile, sandbox: root)
        try paths.prepare()
        let store = ShelfStore(profile: profile, service: DemoCatalog(), disk: DiskShelf(paths: paths), library: Library())
        let accounts = Accounts()
        for form in [AnyView(ExchangeSettings()), AnyView(WindowsSettings(sync: store.windows))] {
            let host = UIHostingController(rootView: NavigationStack { form }.environment(store).environment(accounts))
            for size in [CGSize(width: 390, height: 844), CGSize(width: 820, height: 1180)] {
                host.view.frame = CGRect(origin: .zero, size: size)
                host.view.setNeedsLayout()
                host.view.layoutIfNeeded()
                XCTAssertEqual(host.view.bounds.size, size)
            }
        }
    }

    func testLocalHost() async throws {
        XCTAssertThrowsError(try WindowsPeer("203.0.113.4:8787"))
        XCTAssertThrowsError(try WindowsPeer("192.168.1.2:8787/api"))
        struct Ticket: Decodable { let port: Int; let code: String }
        let file = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../.build/peer-check/live/ticket").standardizedFileURL
        guard FileManager.default.fileExists(atPath: file.path) else { throw XCTSkip("Local MobileHost required") }
        let ticket = try JSONDecoder().decode(Ticket.self, from: Data(contentsOf: file))
        let host = try WindowsPeer("127.0.0.1:\(ticket.port)")
        let authorized = try await host.pair(code: ticket.code, remember: false)
        let key = SecureItem(service: "windows-progress", name: UUID().uuidString)
        defer { try? key.removeWindowsPeer() }
        try key.write(JSONEncoder().encode(authorized))
        let peer = try JSONDecoder().decode(WindowsPeer.self, from: XCTUnwrap(key.read()))
        let card = Card(id: .site(42), title: "Synthetic", cover: .bundled(0), pageCount: 10)
        let base = try await peer.read(card, profile: "account-77")
        XCTAssertTrue(base.value.favorite)
        XCTAssertEqual(base.value.furthest, 6)
        XCTAssertEqual(base.page, 4)
        let first = try await peer.submit(base, page: 8)
        XCTAssertEqual(first.0.page, 8)
        let stale = try await peer.submit(base, page: 5)
        XCTAssertTrue(stale.1)
        XCTAssertEqual(stale.0.page, 8)
        let reread = try await peer.submit(stale.0, page: 2)
        XCTAssertEqual(reread.0.page, 2)
        XCTAssertEqual(reread.0.value.furthest, 8)
        XCTAssertTrue(reread.0.value.favorite)
        var changed = card
        changed.mediaID = "888"
        do {
            _ = try await peer.read(changed, profile: "account-77")
            XCTFail("Accepted another edition")
        } catch is ExchangeIssue {}
        try await peer.logout()
        try key.removeWindowsPeer()
        XCTAssertNil(try key.read())
    }
}
#endif
