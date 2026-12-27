import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

struct CheckFailure: Error, CustomStringConvertible {
    let description: String
}

func check(_ value: Bool, _ name: String, file: StaticString = #fileID, line: UInt = #line) throws {
    if !value { throw CheckFailure(description: "\(file):\(line) \(name)") }
}

func expectError(_ expected: ShelfError, _ body: () throws -> Void) throws {
    do {
        try body()
        throw CheckFailure(description: "Expected \(expected)")
    } catch let error as ShelfError {
        try check(error == expected, "Got \(error) instead of \(expected)")
    }
}

enum Checks {
    static func reading() throws {
        let pages = (1...10).map { page in
            ComicPage(number: page, width: page == 5 ? 1800 : 800, height: 1200,
                      image: .bundled(page), thumbnail: .bundled(page))
        }
        let plan = PagePlan(pages: pages, paired: true, order: .forward)
        try check(plan.groups == [[1],[2,3],[4],[5],[6,7],[8,9],[10]], "cover and panorama stand alone")
        try check(plan.label(at: 3) == "2–3 / 10", "spread label")
        try check(plan.turn(from: 3, tappedRight: true) == 4, "turn one spread")
        try check(plan.turn(from: 1, forward: false) == nil, "bound first page")
        var shelf = Library()
        var custom = ReaderSettings()
        custom.mode = .continuous
        custom.order = .backward
        try check(custom.navigationOrder == .forward, "vertical reading ignores previous manga direction")
        custom.mode = .automatic
        try check(custom.navigationOrder == .backward, "return to manga direction")
        guard let preset = ReaderProfile("  日漫  ", settings: custom, existing: []) else {
            throw CheckFailure(description: "named reader profile")
        }
        shelf.readerProfiles.append(preset)
        let savedShelf = try JSONDecoder().decode(Library.self, from: JSONEncoder().encode(shelf))
        try check(savedShelf.readerProfiles.first?.settings == custom, "remember reader profiles")
        try check(ReaderProfile("日漫", settings: custom, existing: savedShelf.readerProfiles) == nil, "duplicate name")
        let lastPair = DemoCatalog.card(1)
        shelf.record(lastPair, page: lastPair.pageCount - 1, lastVisible: lastPair.pageCount)
        try check(shelf[lastPair.id]?.finished == true && shelf[lastPair.id]?.page == lastPair.pageCount - 1, "last spread completes without moving anchor")
        try check(!ReaderSettings().usesPairs(width: 410, height: 820), "narrow iPad window")
        try check(ReaderSettings().usesPairs(width: 1180, height: 820), "iPad wide window")
        let column = StripPlan(pages: pages)
        let oldWidth = 820.0, newWidth = 410.0
        let startY = column.y(4, width: oldWidth) + 95
        let anchor = StripAnchor(top: startY, viewport: 810, width: oldWidth, total: column.y(column.count, width: oldWidth))
        let top = anchor.top(viewport: 760, width: newWidth, total: column.y(column.count, width: newWidth))
        try check(abs((top + 760 * StripAnchor.focus) / newWidth - (startY + 810 * StripAnchor.focus) / oldWidth) < 0.001,
                  "keep the line under the reading focus when resizing")
        try check(column.index(at: top + 760 * StripAnchor.focus, width: newWidth) == 4, "stay on the same panorama")
        let end = StripAnchor(top: 700, viewport: 300, width: 440, total: 1000)
        try check(end.top(viewport: 840, width: 800, total: 1450) == 610, "bottom pinning")
        try check(ReaderSizing.pixelBudget(width: 1180, height: 820, scale: 2)
                  == ReaderSizing.pixelBudget(width: 1168, height: 820, scale: 2), "avoid resize decode churn")
        let rtl = PagePlan(pages: pages, paired: true, order: .backward, groupFrom: 3)
        try check(rtl.spread(at: 4) == [4,3], "RTL grouping override")
        try check(rtl.turn(from: 3, tappedRight: false) == 5, "RTL tap")
        let single = PagePlan(pages: pages, paired: false, order: .backward)
        for n in 1...10 {
            try check(plan.spread(at: n).contains(n) && single.spread(at: n) == [n], "rotation anchor \(n)")
        }
        try check(ReaderSettings().usesPairs(width: 956, height: 440), "landscape")
        try check(!ReaderSettings().usesPairs(width: 440, height: 956), "portrait")
        try check(GesturePolicy.action(fraction: 0.1, order: .backward, zoomed: true) == .controls, "zoom taps")
        try check(GesturePolicy.action(fraction: 0.2, order: .forward, zoomed: false, zones: .narrow) == .controls, "narrow zones")
        try check(GesturePolicy.action(fraction: 0.92, order: .forward, zoomed: false, zones: .disabled) == .controls, "disabled tap")
        try check(GesturePolicy.toolbarForward(dx: -90, dy: 10, order: .forward) == true &&
                  GesturePolicy.toolbarForward(dx: -90, dy: 10, order: .backward) == false &&
                  GesturePolicy.toolbarForward(dx: -90, dy: 85, order: .forward) == nil, "toolbar respects direction and rejects diagonal drags")
        try check(GesturePolicy.canExit(zoomed: false, top: 0, vx: 10, vy: 250, touches: 1) &&
                  !GesturePolicy.canExit(zoomed: true, top: 0, vx: 20, vy: 500, touches: 1) &&
                  !GesturePolicy.canExit(zoomed: false, top: 80, vx: 10, vy: 250, touches: 1) &&
                  !GesturePolicy.canExit(zoomed: false, top: 0, vx: 10, vy: 250, touches: 2), "exit only from unzoomed top")
        try check(!GesturePolicy.finishExit(dx: 14, dy: 53, vy: 200, height: 700) &&
                  GesturePolicy.finishExit(dx: 10, dy: 123, vy: 200, height: 700), "cancelled drags stay in reader")
        var queue = Exploration()
        let samples = DemoCatalog.all
        queue.deck = Deck(cards: Array(samples[3...8]), index: 2, batch: 2)
        queue.previous = Deck(cards: Array(samples[0...2]), index: 2, batch: 1)
        let near = queue.coverSlots(upcoming: [])
        try check(near.map(\.position) == [0, 1, -1, 2, -2] && near.map(\.id) == [5,6,4,7,3].map(BookID.sample),
                  "two neighbors each way, closest first")
        let still = ExploreSlot.visible(in: near, revealing: 0)
        let left = ExploreSlot.visible(in: near, revealing: 1)
        let right = ExploreSlot.visible(in: near, revealing: -1)
        try check(still.map(\.id) == [.sample(5)] && left.map(\.id) == [5,6].map(BookID.sample)
                  && right.map(\.id) == [5,4].map(BookID.sample), "without preload request only the revealed neighbour")
        let cancelled = ExploreSlot.departing(in: near, mounted: left, active: still)
        try check(cancelled.map(\.id) == [.sample(6)] && cancelled.first?.position == 1,
                  "keep only the revealed neighbour while a short drag cancels")
        queue.deck.index = 3
        let turned = queue.coverSlots(upcoming: [])
        let center = ExploreSlot.visible(in: turned, revealing: 0)
        let exit = ExploreSlot.departing(in: turned, mounted: left, active: center)
        try check(exit.map(\.id) == [.sample(5)] && exit.first?.position == -1,
                  "the former center slides out on the other side after release")
        let reversal = ExploreSlot.visible(in: turned, revealing: -1)
        try check(ExploreSlot.departing(in: turned, mounted: center + exit, active: reversal).isEmpty &&
                  ExploreSlot.departing(in: near, mounted: reversal, active: still) == cancelled,
                  "a quick reversal reuses the same two covers without extras")
        try check(ExploreSlot.departing(in: turned, mounted: center, active: center).isEmpty,
                  "a settled cover must not activate either adjacent request")
        queue.deck.index = 0
        try check(queue.coverSlots(upcoming: []).map(\.id) == [3,4,2,5,1].map(BookID.sample), "previous batch in cache")
        queue.deck.index = 5
        let finalSlots = queue.coverSlots(upcoming: Array(samples[9...10]))
        try check(finalSlots.map(\.id) == [8,9,7,10,6].map(BookID.sample), "next batch in cache")
        let grace = ExploreSlot.trailing(old: near, retained: queue.coverSlots(upcoming: []), active: finalSlots)
        try check(grace.count <= 4 && grace.contains { $0.id == .sample(5) } &&
                  Set(grace.map(\.id)).isDisjoint(with: finalSlots.map(\.id)), "bounded grace during rapid swipes")
        try check(GesturePolicy.exploreDelta(start: 20, width: 440, dx: 100, dy: 0, touches: 1) == 0, "edge swipe")
        try check(GesturePolicy.exploreDelta(start: 80, width: 440, dx: 120, dy: 85, touches: 1) == 0, "diagonal")
        try check(GesturePolicy.exploreDelta(start: 80, width: 440, dx: 120, dy: 0, touches: 2) == 0, "pinch")
        try check(GesturePolicy.exploreDelta(start: 90, width: 440, dx: 98, dy: 4, touches: 1) == -1, "swipe")
        try check(GesturePolicy.exploreDelta(start: 160, width: 440, dx: -33, dy: 4, touches: 1, velocity: -750) == 1, "quick flick")
        try check(GesturePolicy.exploreDelta(start: 160, width: 440, dx: -33, dy: 4, touches: 1, velocity: 750) == 0, "reversed flick")
        try check(try Lookup.parse("作品 ID： １２３\u{200b}４５") == .book(12345, page: nil), "pasted ID")
        try check(try Lookup.parse("＃ ４２") == .book(42, page: nil), "full-width hash")
        try check(Lookup.filenameID("[NHentai-123456] Vol. 2") == 123456 && Lookup.filenameID("作品 [2024]") == nil,
                  "archive marker, not year or volume")
        try check(try Lookup.parse("https://nhentai.net/g/15/4/") == .book(15, page: 4), "deep link")
        try expectError(.invalidQuery) { _ = try Lookup.parse("https://example.org/g/1") }
    }
}
