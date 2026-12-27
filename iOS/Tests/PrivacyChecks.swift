import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    @MainActor static func lockLifecycle() async throws {
        let file = URL(fileURLWithPath: "/Synthetic/Book.cbz")
        let coldFile = IncomingBook(url:file,owner:nil)
        let queued = IncomingBook(url:file,owner:.account(101))
        try check(coldFile.document(for:.guest) == file && queued.document(for:.account(101)) == file &&
                  queued.document(for:.account(100)) == nil && queued.document(for:.guest) == nil,
                  "opening a queued file across account changes cannot import into the new library")
        let suite = "NHLocked-" + UUID().uuidString
        guard let prefs = UserDefaults(suiteName: suite) else { throw CheckFailure(description: "isolated preferences") }
        defer { prefs.removePersistentDomain(forName: suite) }
        @MainActor final class Prompt { var attempts = 0; var answer = false }
        let prompt = Prompt()
        let gate = PrivacyAccess(defaults: prefs) { _ in prompt.attempts += 1; return prompt.answer }
        let zero = Date(timeIntervalSince1970: 10000)
        await gate.activate(at: zero)
        try check(gate.allowsContent && !gate.enabled, "default unlocked")
        await gate.setEnabled(true)
        try check(!gate.enabled && gate.problem != nil, "unavailable or canceled setup cannot lock user out")
        prompt.answer = true
        await gate.setEnabled(true)
        try check(gate.enabled && gate.allowsContent, "explicit enrollment")
        let initial = prompt.attempts
        gate.deactivate()
        try check(gate.obscured, "hide before switcher snapshot")
        await gate.activate(at: zero)
        try check(prompt.attempts == initial && gate.allowsContent, "permission prompt alone does not relock")
        for delay in LockDelay.allCases {
            gate.delay = delay
            gate.deactivate()
            gate.background(at: zero)
            prompt.answer = false
            let count = prompt.attempts
            if delay.rawValue > 0 {
                await gate.activate(at: zero.addingTimeInterval(TimeInterval(delay.rawValue - 1)))
                try check(prompt.attempts == count && gate.allowsContent, "within grace \(delay)")
                gate.background(at: zero)
            }
            await gate.activate(at: zero.addingTimeInterval(TimeInterval(delay.rawValue)))
            try check(!gate.allowsContent && gate.locked && prompt.attempts == count + 1, "grace expired \(delay)")
            gate.deactivate()
            await gate.activate(at: zero)
            try check(gate.locked && prompt.attempts == count + 1, "canceled prompt does not loop")
            prompt.answer = true
            await gate.unlock()
            try check(gate.allowsContent && !gate.locked, "retry successful")
        }
        let restart = PrivacyAccess(defaults: prefs) { _ in false }
        try check(restart.enabled && restart.locked && !restart.allowsContent, "cold launch hides data before any request")
        await restart.activate()
        await restart.setEnabled(false)
        try check(restart.enabled && !restart.allowsContent, "cannot switch off lock during failed verification")
        // The system can resolve a prompt after the app has really entered
        // the background. A late success must never dismiss the new lock.
        @MainActor final class DeferredReply {
            var attempts = 0
            var pending: CheckedContinuation<Bool,Never>?
            func verify() async -> Bool {
                attempts += 1
                if attempts > 1 { return true }
                return await withCheckedContinuation { pending = $0 }
            }
        }
        let reply = DeferredReply()
        let delayed = PrivacyAccess(defaults:prefs) { _ in await reply.verify() }
        let first = Task { await delayed.activate(at:zero) }
        for _ in 0..<2000 {
            if reply.pending != nil { break }
            try await Task.sleep(for:.milliseconds(1))
        }
        guard let pending = reply.pending else { throw CheckFailure(description:"missing delayed authentication prompt") }
        reply.pending = nil
        await delayed.unlock()
        delayed.deactivate()
        delayed.background(at:zero)
        await delayed.activate(at:zero.addingTimeInterval(901))
        pending.resume(returning:true)
        await first.value
        try check(reply.attempts == 1 && !delayed.evaluating && delayed.locked &&
                  delayed.obscured && !delayed.allowsContent, "late unlock cannot cross a background transition")
        await delayed.unlock()
        try check(reply.attempts == 2 && delayed.allowsContent, "a fresh authentication allows access")
        delayed.cover = false
        delayed.switching = true
        try check(delayed.obscured && !delayed.allowsContent, "switching libraries always shields the old interface")
        delayed.switching = false
        delayed.delay = .fifteen
        delayed.background(at:zero)
        try check(delayed.obscured, "an enabled lock always protects the app switcher")
        await delayed.activate(at:zero.addingTimeInterval(-1))
        try check(reply.attempts == 3 && delayed.allowsContent, "clock rollback requires authentication")

        await gate.setEnabled(false)
        try check(!gate.enabled, "verified disable")
    }
}


extension Checks {
    @MainActor static func privateSession() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let suite = "NHPrivacy-" + UUID().uuidString
        guard let prefs = UserDefaults(suiteName: suite) else { throw CheckFailure(description: "isolated preferences") }
        defer { prefs.removePersistentDomain(forName: suite); try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        let api = RangeCatalog()
        let disk = DiskShelf(paths: paths)
        let store = ShelfStore(profile: .guest, service: api, disk: disk, library: try await disk.open(demo: false), defaults: prefs)
        try await disk.enableBackup(key: nil)
        let card = api.card
        store.library.record(card, page: 4)
        store.library.explore.select(.similar, seed: card)
        store.library.recentSearches = ["saved"]
        store.library.shelfSection = .device
        let style = ShelfStyle(sort: .progress, layout: store.options.layout, filter: .reading)
        store.setShelfStyle(style, for: .favorites)
        store.selectedFolder = "before"
        let spot = ShelfSpot(keys: [card.id.key], index: 0, offset: -0.21)
        store.recordShelfSpot(spot, for: .favorites)
        try await store.flush()
        let archive = try Data(contentsOf: paths.portable)
        let previous = store.images.privacy.ticket
        store.privateMode = true
        try check(store.library.explore.seed == nil && !store.library.explore.options.learnReading, "private deck is temporary")
        try check(store.options.keepHistory && !store.canRecord, "privacy leaves regular preferences intact")
        try check(store.shelfSpots.isEmpty && store.selectedFolder == nil, "do not resume old shelf positions or folders")
        try check(store.library.style(for: .favorites, defaults: store.options).filter == .all, "no hidden reading filter")
        store.setShelfStyle(ShelfStyle(sort: .title, layout: store.options.layout), for: .favorites)
        store.selectedFolder = "temporary"
        store.setRead(card, finished: true)
        try check(store.library[card.id]?.page == 4, "no private progress via a stale batch request")
        let page = try await api.detail(card.id).pages[0]
        _ = try await store.images.original(page.image)
        store.read(card)
        try check(store.reader?.privateReading == true && store.reader?.page == 1, "hide last page")
        store.record(card, page: 5)
        store.logReading(card, seconds: 9)
        store.bookmark(card, page: 5)
        store.later(card, add: true)
        store.reader = nil
        store.library.explore.select(.daily, seed: nil)
        try await store.flush()
        try check(try Data(contentsOf: paths.portable) == archive, "original encrypted backup unaffected by private activity")
        try check(try FileManager.default.contentsOfDirectory(atPath: paths.images.path).isEmpty, "no new image files")
        let copy = try await DiskShelf(paths: paths).open(demo: false)
        try check(copy.style(for: .favorites, defaults: store.options) == style &&
                  copy.shelfPositions?[ShelfSection.favorites.rawValue] == spot, "preserve private session boundary on disk")
        try check(copy.explore.seed?.id == card.id && copy.recentSearches == ["saved"], "restore previous history, deck and source")
        try check(copy[card.id]?.page == 4 && copy[card.id]?.readingSeconds == nil, "no time or position leakage")
        try check(copy[card.id]?.bookmarks.contains(5) == true && copy[card.id]?.laterAt != nil, "retain explicit actions")
        Accounts.coldStart(prefs)
        try check(prefs.bool(forKey: "device.private"), "optional persistence over cold launch")
        store.exitPrivate = true
        Accounts.coldStart(prefs)
        try check(!prefs.bool(forKey: "device.private") && store.privateMode, "only cold start resets private mode")
        store.privateMode = false
        try check(!store.images.privacy.permits(previous) && store.images.privacy.ticket != nil,
                  "ignore late requests across privacy boundaries")
        try check(store.library.explore.seed?.id == card.id && store.canRecord, "recover preferences exactly")
        try check(store.library.style(for: .favorites, defaults: store.options) == style && store.selectedFolder == "before"
                  && store.shelfSpots[ShelfSection.favorites.rawValue] == spot && store.library.shelfSection == .device,
                  "restore ordinary shelf presentation without retaining private navigation")
        for preview in [true,false] {
            store.read(card, privately: !preview, preview: preview)
            _ = try await store.images.original(page.image)
            try await store.flush()
            try check(try FileManager.default.contentsOfDirectory(atPath: paths.images.path).isEmpty &&
                      Data(contentsOf: paths.portable) == archive, "preview and one-off private reading do not publish")
            store.reader = nil
        }
        store.readingBlocked = true
        store.read(card)
        try check(store.reader == nil, "a locked shelf cannot be opened with a command")
        store.readingBlocked = false
        _ = try await store.images.original(page.image)
        try check(try !FileManager.default.contentsOfDirectory(atPath: paths.images.path).isEmpty, "cache resumes after privacy")
        await store.deactivate()
    }
}

