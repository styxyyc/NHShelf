// Appended only to the temporary, instrumented UITest bundle.
extension NHShelfUITests {
    @MainActor private func metrics(_ app: XCUIApplication, _ mode: String, _ run: Int, launchMS: Int) throws -> [String:Int] {
        let output = element("probe-meter",in: app)
        XCTAssertTrue(output.waitForExistence(timeout: 6))
        let json = try XCTUnwrap(output.value as? String)
        let decoded = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String:Any])
        print("NH_RESPONSE mode=\(mode) trial=\(run) launchMS=\(launchMS) \(json)")
        let record = decoded.compactMapValues { ($0 as? NSNumber)?.intValue }
        XCTAssertEqual(record["network"],0)
        XCTAssertGreaterThan(record["peakBytes"] ?? 0,0)
        XCTAssertGreaterThan(record["firstCardMS"] ?? 0,0)
        XCTAssertLessThan(record["firstCardMS"] ?? .max,launchMS)
        if mode == "shelf" {
            XCTAssertGreaterThan(record["scrollTicks"] ?? 0, 0)
            XCTAssertGreaterThan(record["typedLookups"] ?? 0, 0)
            XCTAssertEqual(record["ocrRequests"],0)
        } else {
            XCTAssertGreaterThan(record["firstImageMS"] ?? 0,0)
            XCTAssertEqual(decoded["visiblePages"] as? [Int],[1,2,3,4,3,2,1])
            let turns = try XCTUnwrap(decoded["turnMS"] as? [Int])
            XCTAssertEqual(turns.count,6)
            XCTAssertTrue(turns.allSatisfy { $0 > 0 })
            if mode == "on" { XCTAssertGreaterThan(record["ocrRequests"] ?? 0,0) }
            else { XCTAssertEqual(record["ocrRequests"],0) }
        }
        return record
    }

    @MainActor func testProfileLargeShelf() throws {
        for pass in 1...PROBE_RUNS {
            let start = Date()
            let app = launch(arguments:["-ProbeShelf"])
            let book = element("book-site-1",in:app)
            XCTAssertTrue(book.wait(for: \.isHittable,toEqual:true,timeout:16))
            let launchTime = Int(-start.timeIntervalSinceNow*1000)
            let field = app.searchFields.firstMatch
            field.tap()
            field.typeText("4018")
            let count = element("shelf-count",in:app)
            require(count,key:"label",equals:"1 本")
            XCTAssertTrue(element("book-site-4018",in:app).isHittable)
            field.typeText("x")
            require(count,key:"label",equals:"0 本")
            let cancel = app.buttons["取消"].firstMatch
            if cancel.exists { cancel.tap() }
            else {
                field.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: 5))
                field.typeText("\n")
            }
            XCTAssertTrue(book.wait(for: \.isHittable,toEqual:true,timeout:10))
            XCTAssertEqual(count.label.filter(\.isNumber), "5020")
            // Submitting an empty search can leave the iPad software keyboard
            // on screen. Keep all three drags on the shelf, at the same length.
            let frame = app.frame
            let keyboard = app.keyboards.firstMatch
            // XCUI reports the key rows without the suggestion / editing bar.
            let bottom = keyboard.exists ? min(frame.maxY, keyboard.frame.minY - 96) : frame.maxY
            let startY = min(0.78, (bottom - frame.minY - 32) / frame.height)
            let endY = startY - 0.43
            XCTAssertGreaterThan(endY * frame.height + frame.minY, count.frame.maxY)
            for _ in 0..<3 {
                let start = app.coordinate(withNormalizedOffset: CGVector(dx:0.46,dy:startY))
                start.press(forDuration:0.12,thenDragTo:app.coordinate(withNormalizedOffset:CGVector(dx:0.46,dy:endY)),
                            withVelocity:.default,thenHoldForDuration:0.05)
            }
            XCTAssertFalse(book.isHittable)
            _ = try metrics(app,"shelf",pass,launchMS:launchTime)
            app.terminate()
        }
    }

    @MainActor func testProfileReader() throws {
        for pass in 1...PROBE_RUNS {
            for mode in pass.isMultiple(of: 2) ? ["on","off"] : ["off","on"] {
                let start = Date()
                let app = launch(arguments:["-ProbeReader",mode == "on" ? "-TranslateProbe" : "-PlainProbe"])
                let first = element("book-sample-1",in:app)
                XCTAssertTrue(first.wait(for: \.isHittable,toEqual:true,timeout:12))
                let launchTime = Int(-start.timeIntervalSinceNow*1000)
                first.tap()
                XCTAssertTrue(element("preview-strip-1",in:app).waitForExistence(timeout:8))
                hit("read-book",in:app)
                let number = element("reader-page",in:app)
                require(number,key:"value",equals:"1 / 7")
                for (i, n) in [2,3,4,3,2,1].enumerated() {
                    if i < 3 { app.swipeLeft() } else { app.swipeRight() }
                    require(number,key:"value",equals:"\(n) / 7")
                }
                hit("reader-close",in:app)
                XCTAssertTrue(element("read-book",in:app).waitForExistence(timeout:7))
                _ = try metrics(app,mode,pass,launchMS:launchTime)
                app.terminate()
            }
        }
    }
}

