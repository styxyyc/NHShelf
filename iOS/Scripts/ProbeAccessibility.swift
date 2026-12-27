// Run only on the local demo fixture. This supplementary study retains
// every native diagnostic, including system views, separately from the
// behavioural UI test suite. A finding remains a test failure.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    /// Public accessibilityCustomActions in the real, foreground hierarchy.
    /// The detached host in a logic test does not expose the SwiftUI button.
    @MainActor func testSystemCoverActions() throws {
        let app = launch(arguments: ["-CheckCoverAccess"])
        let target = element("nh-command-check", in: app)
        let common = ["以这本书探索","收藏","加入书单","加入待读","下载"]
        let ordinary = ["继续阅读","查看详情","固定到继续阅读","从继续阅读隐藏"] + common
            + ["从头阅读","无痕阅读","标为读完","标为未读","分享链接"]
        let hidden = ["阅读","查看详情"] + common + ["无痕阅读","分享链接"]
        for (index, expected) in [ordinary, hidden].enumerated() {
            if index == 1 { hit("nh-toggle", in: app) }
            XCTAssertTrue(target.wait(for: \.isHittable, toEqual: true, timeout: 8))
            XCTAssertEqual(target.label, "试读本")
            hit("nh-inspect", in: app)
            let result = element("nh-probe", in: app)
            let predicate = NSPredicate(format: "value BEGINSWITH %@", "\(index+1) ")
            let ready = XCTNSPredicateExpectation(predicate: predicate, object: result)
            XCTAssertEqual(XCTWaiter.wait(for: [ready], timeout: 5), .completed)
            let text = try XCTUnwrap(result.value as? String)
            print("NH_COMMAND \(text)")
            XCTAssertTrue(text.contains("hidden=\(index == 1)"))
            XCTAssertTrue(text.contains("matches=1 "))
            let titles = try XCTUnwrap(text.split(separator: " ", maxSplits: 4).last)
            XCTAssertEqual(titles.split(separator: "|").map(String.init), expected)
        }
    }

    /// Additional independent readings on a fixed demo scene. Measure
    /// glyphs together with the surrounding surface, never the entire cover.
    @MainActor private func sampleControls(_ page: String, in app: XCUIApplication) throws {
        var targets = [(String, CGRect, Bool)]()
        func control(_ key: String, _ item: XCUIElement) {
            if item.exists && item.frame.intersects(app.frame) {
                targets.append((key, item.frame, true))
            }
        }
        switch page {
        case "发现","发现大字深色":
            control("continue-all",element("continue-all",in:app))
            let card = element("continue-sample-1",in:app).frame
            let large = page != "发现"
            let width: CGFloat = large ? 62 : 84
            // Top-left corner of the small text-only language mark.
            let corner = CGRect(x:card.minX+14+5, y:card.midY-width/1.44+5,
                                width:large ? 52 : 26, height:large ? 36 : 15)
            targets.append(("language-mark",corner,false))
        case "详情":
            control("read-book",element("read-book",in:app))
            control("caption",app.staticTexts["椿工作室 · 100 页"].firstMatch)
            control("artist",app.staticTexts["作者"].firstMatch)
            control("language",app.staticTexts["语言"].firstMatch)
        case "跳页":
            control("jump-confirm",element("jump-confirm",in:app))
            control("jump-cancel",app.buttons["取消"].firstMatch)
            control("total",element("jump-total",in:app))
        case "续读","预览":
            control("title",app.staticTexts["赤色轨道"].firstMatch)
            control("reader-guide",element("reader-guide",in:app))
        case "探索":
            control("explore-read",element("explore-read",in:app))
            control("position",element("explore-position",in:app))
        case "书架","下载":
            if page == "书架" { control("select-books",element("select-books",in:app)) }
            let field = app.searchFields.firstMatch.frame
            targets.append(("search-hint",CGRect(x:field.minX+44,y:field.midY-12,width:61,height:24),false))
        case "我的":
            // Keep samples on the default-size text, clear of the search
            // icon, the row symbol, the disclosure arrow and the tab strip.
            let field = app.searchFields.firstMatch.frame
            let privacy = element("preferences-privacy",in:app).frame
            let version = element("preferences-version",in:app).frame
            targets.append(("settings-prompt",CGRect(x:field.minX+36, y:field.midY-12,
                                                       width:74,height:24),false))
            targets.append(("settings-last",CGRect(x:privacy.minX+55, y:privacy.midY-12,
                                                     width:92,height:24),false))
            targets.append(("settings-version",CGRect(x:version.midX-48, y:version.minY,
                                                        width:96,height:version.height),false))
        default: return
        }
        let pixels = try ControlPixels(XCUIScreen.main.screenshot(), in: app)
        for (key,box,inset) in targets {
            print("NH_CONTROL " + (try pixels.sample(box, page:page, key:key, inset:inset)))
        }
    }

    @MainActor private func audit(_ page: String, _ app: XCUIApplication, _ key: String) async throws {
        XCTAssertTrue(element(key,in:app).waitForExistence(timeout:8), page)
        // Existence can precede sheet settling, remote image decode and
        // navigation completion. Sample a stable frame of the demo app.
        try await Task.sleep(for: .milliseconds(900))
        // Keep going through the other screens even if this screen has
        // findings. Never acknowledge or filter any accessibility issue.
        continueAfterFailure = true
        defer { continueAfterFailure = false }
        do { try sampleControls(page, in: app) }
        catch { XCTFail("Cannot measure screen pixels for " + page) }
        try app.performAccessibilityAudit(for: .all) { issue in
            let item = issue.element
            let row = ["page":page, "type":String(issue.auditType.rawValue),
                       "id":item?.identifier ?? "", "label":String((item?.label ?? "").prefix(128)),
                       "frame":item.map { String(describing:$0.frame) } ?? "",
                       "short":issue.compactDescription,"detail":issue.detailedDescription]
            print("NH_AX_ISSUE " + String(decoding:try JSONEncoder().encode(row),as:UTF8.self))
            return false
        }
        print("NH_AX_SCREEN " + page)
    }

    /// Separate control, also retaining all native findings. Compare the same
    /// one-line page alone, inside three tabs and inside five tabs.
    @MainActor func testAuditSystemTabs() async throws {
        for (name, option, count) in [("无栏","-SamplePlain",0), ("三栏","-SampleThree",3), ("五栏","-SampleFive",5),
                                      ("原生搜索","-SampleSearch",0)] {
            let app = launch(arguments:["-TestNativeTabs", option])
            XCTAssertTrue(element("native-sample",in:app).waitForExistence(timeout:8))
            for (index, title) in ["发现","探索","书架","下载","我的"].enumerated() {
                let exists = app.tabBars.buttons[title].firstMatch.exists || app.buttons[title].firstMatch.exists
                XCTAssertEqual(exists,index < count, title)
            }
            if option == "-SampleSearch" {
                XCTAssertTrue(app.searchFields.firstMatch.waitForExistence(timeout:5))
                XCTAssertEqual(app.searchFields.firstMatch.placeholderValue,"搜索")
            }
            try await audit(name,app,"native-sample")
            app.terminate()
        }
    }

    /// Fixed samples on the placeholder characters, away from the
    /// magnifier, rounded border and navigation buttons. This runs in a
    /// separate test, never in place of the full native audit.
    @MainActor func testSearchHintContrast() async throws {
        for (name, dark, large) in [("浅色", false, false), ("深色", true, false),
                                     ("大字浅色", false, true), ("大字深色", true, true)] {
            let flags = large ? ["-UIPreferredContentSizeCategoryName",
                                 "UICTContentSizeCategoryAccessibilityXXXL"] : []
            let app = launch(dark: dark, arguments: flags)
            for section in ["书架","下载","我的"] {
                openTab(section, in: app)
                let field = app.searchFields.firstMatch
                XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 6))
                try await Task.sleep(for: .milliseconds(650))
                let bounds = field.frame
                let prompt = try XCTUnwrap(field.placeholderValue)
                XCTAssertFalse(prompt.isEmpty)
                XCTAssertTrue(app.frame.contains(bounds))
                XCTAssertGreaterThanOrEqual(bounds.height, large ? 88 : 44)
                if section == "我的" {
                    let account = element("preferences-account", in: app).frame
                    XCTAssertEqual(bounds.minX, account.minX, accuracy: 1)
                    XCTAssertEqual(bounds.maxX, account.maxX, accuracy: 1)
                    XCTAssertLessThanOrEqual(bounds.maxY, account.minY+1)
                }
                let box = large ? CGRect(x: bounds.minX+72, y: bounds.midY-27, width: 180, height: 54)
                                : CGRect(x: bounds.minX+44, y: bounds.midY-12, width: 61, height: 24)
                XCTAssertTrue(bounds.contains(box))
                let pixels = try ControlPixels(XCUIScreen.main.screenshot(), in: app)
                let row = try pixels.sample(box, page: name, key: section, inset: false)
                let data = try JSONDecoder().decode([String:String].self, from: Data(row.utf8))
                let more = data.merging(["frame":String(describing:bounds), "prompt":prompt]) { _,value in value }
                print("NH_SEARCH " + String(decoding:try JSONEncoder().encode(more),as:UTF8.self))
            }
            app.terminate()
        }
    }

    @MainActor func testAuditReadingPath() async throws {
        let app = launch(arguments:["-TestHundred"])
        try await audit("发现",app,"resume-sample-1")
        hit("continue-sample-1",in:app)
        try await audit("详情",app,"preview-strip-1")
        hit("preview-strip-1",in:app)
        try await audit("预览",app,"reader-image-1")
        hit("reader-close",in:app)
        hit("read-book",in:app)
        try await audit("续读",app,"reader-image-68")
        hit("reader-page",in:app)
        try await audit("跳页",app,"jump-confirm")
        app.terminate()
        let tabs = launch()
        openTab("探索",in:tabs)
        try await audit("探索",tabs,"explore-read")
        openTab("书架",in:tabs)
        try await audit("书架",tabs,"shelf-sections")
        openTab("下载",in:tabs)
        try await audit("下载",tabs,"import")
        openTab("我的",in:tabs)
        try await audit("我的",tabs,"preferences-appearance")
        tabs.terminate()
        let large = launch(dark:true,arguments:["-TestHundred","-UIPreferredContentSizeCategoryName",
                                              "UICTContentSizeCategoryAccessibilityXXXL"])
        try await audit("发现大字深色",large,"resume-sample-1")
        hit("resume-sample-1",in:large)
        try await audit("续读大字深色",large,"reader-image-68")
    }
}
#endif

