// Exercise the same nine local books at both speeds, including reversal
// across a batch boundary. Frames are sampled by the app, not by XCTest.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    @MainActor func testExploreIntervals() async throws {
        let app = launch()
        openTab("探索",in:app)
        let position = element("explore-position",in:app)
        let poster = element("explore-cover",in:app)
        let read = element("explore-read",in:app)
        XCTAssertTrue(poster.waitForExistence(timeout:9))
        hit("explore-source",in:app)
        hit("explore-mode-favorites",in:app)
        require(position,key:"label",equals:"1 / 6")
        try await Task.sleep(for:.milliseconds(800))
        let frame = read.frame
        let a = poster.coordinate(withNormalizedOffset:CGVector(dx:0.78,dy:0.51))
        let b = poster.coordinate(withNormalizedOffset:CGVector(dx:0.22,dy:0.51))
        var titles = [0:poster.label]
        var current = 0
        for _ in 0..<PROBE_RUNS {
            for (index,delta) in [1,-1,1,1,1,1,1,1,-1,1,1,-1,-1,-1,-1,-1,-1,-1].enumerated() {
                let start = delta == 1 ? a : b
                let next = delta == 1 ? b : a
                start.press(forDuration:0.04,thenDragTo:next,withVelocity:index % 3 == 0 ? .slow : .fast,
                            thenHoldForDuration:0)
                current += delta
                let label = current < 6 ? "\(current+1) / 6" : "\(current-5) / 3"
                require(position,key:"label",equals:label)
                XCTAssertTrue(read.isHittable)
                XCTAssertEqual(frame,read.frame)
                if let title = titles[current] { XCTAssertEqual(poster.label,title) }
                else { XCTAssertFalse(titles.values.contains(poster.label)); titles[current] = poster.label }
            }
            XCTAssertEqual(current,0)
            XCTAssertEqual(titles.count,8)
        }
        try await Task.sleep(for:.milliseconds(940))
        print("NH_PAN_PASS \(titles.count)")
    }
}
#endif
