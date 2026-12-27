import XCTest
import UIKit

final class NHShelfUITests: XCTestCase {
    @MainActor
    private func launch(reset: Bool = true, dark: Bool = false, arguments: [String] = []) -> XCUIApplication {
        continueAfterFailure = false
        // A failed assertion can terminate an orientation test before its defer runs.
        if reset && XCUIDevice.shared.orientation.isLandscape { XCUIDevice.shared.orientation = .portrait }
        let app = XCUIApplication()
        app.launchArguments = ["-NHShelfUITests", "-AppleLanguages", "(zh-Hans)", "-AppleLocale", "zh_CN",
                               "-appearance", dark ? "深色" : "浅色"]
        if reset { app.launchArguments.append("-ResetTestShelf") }
        app.launchArguments += arguments
        app.launch()
        return app
    }

    @MainActor private func element(_ id: String, in app: XCUIApplication) -> XCUIElement {
        app.descendants(matching: .any)[id].firstMatch
    }

    @MainActor private func hit(_ id: String, in app: XCUIApplication,
                                file: StaticString = #filePath, line: UInt = #line) {
        let target = element(id, in: app)
        if !target.exists {
            XCTAssertTrue(target.waitForExistence(timeout: 8), "Missing \(id)", file: file, line: line)
        }
        target.tap()
    }

    @MainActor private func openTab(_ title: String, in app: XCUIApplication) {
        let tab = app.tabBars.buttons[title].firstMatch
        if tab.exists { tab.tap() }
        else { app.buttons[title].firstMatch.tap() }
    }

    @MainActor private func require(_ element: XCUIElement, key: String, equals value: String,
                                    file: StaticString = #filePath, line: UInt = #line) {
        let goal = XCTNSPredicateExpectation(predicate: NSPredicate(format: "%K == %@", key, value), object: element)
        let result = XCTWaiter.wait(for: [goal], timeout: 6)
        XCTAssertEqual(result, .completed, "Expected \(key) \(value) on \(element)", file: file, line: line)
    }

    @MainActor private func capture(_ name: String, grouped: Bool = false, clearHeader: Bool = false,
                                    file: StaticString = #filePath, line: UInt = #line) {
        let frame = XCUIScreen.main.screenshot()
        let screenshot = XCTAttachment(screenshot: frame)
        screenshot.name = name
        screenshot.lifetime = .keepAlways
        add(screenshot)
        guard grouped else { return }
        // The actual status area and the tab margins must agree with the
        // grouped surface. Sample both gutters, avoiding labels and controls.
        let w = 240, h = 400
        guard let image = frame.image.cgImage,
              let context = CGContext(data:nil,width:w,height:h,bitsPerComponent:8,bytesPerRow:4*w,
                space:CGColorSpace(name:CGColorSpace.sRGB)!,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue),
              let data = context.data else {
            XCTFail("无法读取页面背景",file:file,line:line)
            return
        }
        context.interpolationQuality = .high
        context.draw(image,in:CGRect(x:0,y:0,width:w,height:h))
        let pixels = data.assumingMemoryBound(to:UInt8.self)
        for channel in 0...2 {
            func sample(_ rows:ClosedRange<Int>) -> Int {
                var values = [Int]()
                for y in rows {
                    for x in [2,3,w-3,w-4] { values.append(Int(pixels[4*(y*w+x)+channel])) }
                }
                return values.sorted()[values.count/2]
            }
            let middle = sample(96...264)
            if clearHeader {
                // The side gutters can be clear while text still shows
                // through the middle, between the clock and battery.
                var center = [Int]()
                for y in 3...7 {
                    for x in 73..<167 { center.append(Int(pixels[4*(y*w+x)+channel])) }
                }
                let top = center.sorted()[center.count / 2]
                XCTAssertLessThanOrEqual(abs(top-middle),5,"\(name) 顶部中间透字或有色带，中间 \(top)，页面 \(middle)",
                                         file:file,line:line)
            }
            for edge in [sample(3...9),sample((h-10)...(h-4))] {
                XCTAssertLessThanOrEqual(abs(edge-middle),5,"\(name) 背景断层，边缘 \(edge)，页面 \(middle)",
                                         file:file,line:line)
            }
        }
    }

    @MainActor private func back(_ name: String, in app: XCUIApplication) {
        let bar = app.navigationBars[name].firstMatch
        XCTAssertTrue(bar.waitForExistence(timeout: 6))
        bar.buttons.firstMatch.tap()
    }

    @MainActor private func toggle(_ id: String, in app: XCUIApplication) {
        let item = app.switches[id].firstMatch
        XCTAssertTrue(item.waitForExistence(timeout: 6))
        let original = item.value as? String
        // A SwiftUI Form exposes the full row as a switch on iPad. The native
        // thumb remains a fixed distance from its trailing edge at every width.
        item.coordinate(withNormalizedOffset: CGVector(dx: 1, dy: 0.5))
            .withOffset(CGVector(dx: -32, dy: 0)).tap()
        require(item, key: "value", equals: original == "1" ? "0" : "1")
    }

    @MainActor func testDiscoverRankings() {
        let app = launch(arguments: ["-TestRankingLanguages"])
        XCTAssertTrue(element("discover-rankings", in: app).waitForExistence(timeout: 8))
        let tag = element("discover-tags", in: app)
        let chart = element("discover-rankings", in: app)
        XCTAssertTrue(tag.isHittable && chart.isHittable)
        XCTAssertLessThan(tag.frame.midX, chart.frame.midX)
        XCTAssertEqual(tag.frame.midY, chart.frame.midY, accuracy: 3)
        XCTAssertLessThan(chart.frame.midX, app.frame.midX)
        XCTAssertTrue(app.buttons["最新上架"].firstMatch.isSelected)
        capture("排行榜 · 入口")
        hit("discover-rankings", in: app)
        let picker = app.segmentedControls["ranking-period"].firstMatch
        XCTAssertTrue(picker.waitForExistence(timeout: 6))
        for (period, first, label) in [("日榜", 11, "繁体中文"), ("周榜", 0, "简体中文"),
                                      ("月榜", 4, "英文"), ("总榜", 7, "日文")] {
            let segment = picker.buttons[period].firstMatch
            if period != "日榜" { segment.tap() }
            let leader = element("book-sample-\(first)", in: app)
            require(leader, key: "value", equals: "第 1 名、\(label)")
            XCTAssertTrue(segment.isSelected && leader.isHittable)
            capture("排行榜 · " + period)
        }
        picker.buttons["日榜"].firstMatch.tap()
        hit("book-sample-11", in: app)
        require(element("detail-tag-811", in: app), key: "label", equals: "语言，繁体中文")
        capture("语言 · 繁中详情")
        hit("detail-tag-811", in: app)
        XCTAssertTrue(element("book-sample-11", in: app).waitForExistence(timeout: 6))
        back("繁体中文", in: app)
        XCTAssertTrue(element("detail-more", in: app).waitForExistence(timeout: 5))
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(picker.waitForExistence(timeout: 6))
        XCTAssertTrue(picker.buttons["日榜"].isSelected)
        hit("filter", in: app)
        hit("filter-language", in: app)
        app.buttons["英文"].firstMatch.tap()
        app.buttons["完成"].firstMatch.tap()
        require(element("book-sample-9", in: app), key: "value", equals: "第 3 名、英文")
        XCTAssertFalse(element("book-sample-11", in: app).exists)
        picker.buttons["周榜"].firstMatch.tap()
        require(element("book-sample-0", in: app), key: "value", equals: "第 1 名、简体中文")
        picker.buttons["日榜"].firstMatch.tap()
        require(element("book-sample-9", in: app), key: "value", equals: "第 3 名、英文")
        back("排行榜", in: app)
        app.buttons["今日热门"].firstMatch.tap()
        XCTAssertTrue(app.buttons["今日热门"].firstMatch.isSelected)
        XCTAssertTrue(element("book-sample-7", in: app).waitForExistence(timeout: 5))
    }

    @MainActor func testRequestQueueDoesNotCoverControls() {
        let app = launch(arguments: ["-TestRequestQueue"])
        let wait = element("request-countdown", in: app)
        XCTAssertTrue(wait.waitForExistence(timeout: 8))
        XCTAssertGreaterThan(wait.frame.minY, app.frame.midY)
        for key in ["discover-tags", "discover-rankings", "filter", "search"] {
            XCTAssertTrue(element(key, in: app).isHittable, key)
        }
        capture("排队提示")
        hit("discover-tags", in: app)
        XCTAssertTrue(element("directory-tag-201", in: app).waitForExistence(timeout: 8))
        back("标签", in: app)
        hit("resume-sample-0", in: app)
        XCTAssertTrue(element("reader-page", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("reader-close", in: app).isHittable)
        XCTAssertGreaterThanOrEqual(wait.frame.minY, element("reader-page", in: app).frame.maxY - 1)
        capture("阅读 · 排队提示")
        hit("reader-close", in: app)
    }

    @MainActor func testRankedListAndFlags() {
        let app = launch(dark: true, arguments: ["-TestRankingLanguages"])
        hit("discover-rankings", in: app)
        hit("layout-options", in: app)
        app.buttons["列表"].firstMatch.tap()
        require(element("book-sample-11", in: app), key: "value", equals: "第 1 名、繁体中文")
        require(element("book-sample-10", in: app), key: "value", equals: "第 2 名、简体中文")
        require(element("book-sample-9", in: app), key: "value", equals: "第 3 名、英文")
        capture("排行榜 · 深色列表")
        app.swipeUp()
        let week = app.segmentedControls["ranking-period"].buttons["周榜"].firstMatch
        XCTAssertTrue(week.isHittable)
        week.tap()
        let leader = element("book-sample-0", in: app)
        require(leader, key: "value", equals: "第 1 名、简体中文")
        XCTAssertTrue(leader.isHittable)
    }

    @MainActor func testPreferencesAndHaptics() {
        let app = launch()
        openTab("我的", in: app)
        XCTAssertTrue(element("preferences-appearance", in: app).waitForExistence(timeout: 5))
        capture("我的",grouped:true,clearHeader:true)
        let field = app.searchFields.firstMatch
        let account = element("preferences-account", in: app)
        let last = element("preferences-privacy", in: app)
        let version = element("preferences-version", in: app)
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        XCTAssertEqual(field.placeholderValue, "搜索设置")
        XCTAssertGreaterThanOrEqual(field.frame.height, 44)
        XCTAssertTrue(account.isHittable)
        let phone = app.frame.width < 680
        let controls = ["appearance", "browsing", "recommendations", "reading", "haptics",
                        "statistics", "folders", "network", "privacy"]
        let frame = app.frame
        let tabButton = app.tabBars.buttons["我的"].firstMatch
        let bottom = tabButton.exists ? tabButton : app.buttons["我的"].firstMatch
        print("NH_SETTINGS_GEOMETRY",frame,field.frame,account.frame,last.frame,version.frame,bottom.frame)
        XCTAssertFalse(app.navigationBars.staticTexts["我的"].firstMatch.exists)
        XCTAssertLessThan(field.frame.minY - frame.minY, phone ? 96 : 122)
        XCTAssertLessThanOrEqual(field.frame.maxY,account.frame.minY + 1)
        XCTAssertEqual(field.frame.minX, account.frame.minX, accuracy: 1)
        XCTAssertEqual(field.frame.maxX, account.frame.maxX, accuracy: 1)
        for name in controls {
            let row = element("preferences-" + name, in: app)
            XCTAssertTrue(row.isHittable,name)
            XCTAssertGreaterThanOrEqual(row.frame.height, 44, name)
        }
        XCTAssertTrue(version.exists)
        XCTAssertLessThanOrEqual(last.frame.maxY, version.frame.minY + 1)
        XCTAssertLessThan(version.frame.maxY, phone ? bottom.frame.minY : frame.maxY)
        hit("preferences-appearance", in: app)
        hit("accent-海蓝", in: app)
        app.buttons["右侧"].firstMatch.tap()
        capture("外观与导航",grouped:true)
        toggle("collapse-navigation", in: app)
        XCTAssertTrue(app.buttons["右侧"].firstMatch.waitForNonExistence(timeout: 4))
        toggle("collapse-navigation", in: app)
        XCTAssertTrue(app.buttons["右侧"].firstMatch.isSelected)
        hit("preferences-icons", in: app)
        let status = element("icon-status", in: app)
        XCTAssertTrue(status.waitForExistence(timeout: 5))
        let previous = status.value as? String
        for key in ["Classic", "Spine", "Turn", "Stack", "Bound"] {
            XCTAssertTrue(element("icon-style-" + key, in: app).exists)
        }
        for key in ["Coral", "Blue", "Bamboo", "Orange", "Iris", "Graphite"] {
            XCTAssertFalse(element("icon-palette-" + key, in: app).exists)
        }
        hit("icon-style-Spine", in: app)
        XCTAssertTrue(element("icon-style-Spine", in: app).isSelected)
        XCTAssertEqual(status.value as? String, previous)
        capture("应用图标")
        hit("icon-style-Turn", in: app)
        XCTAssertEqual(status.value as? String, previous)
        back("应用图标", in: app)
        back("外观与导航", in: app)
        hit("preferences-haptics", in: app)
        let strength = app.sliders["haptic-strength"].firstMatch
        strength.adjust(toNormalizedSliderPosition: 0.4)
        toggle("haptic-翻页", in: app)
        require(app.switches["haptic-跳页"].firstMatch, key: "value", equals: "1")
        toggle("haptic-跳页", in: app)
        toggle("haptic-跳页", in: app)
        capture("触感反馈")
        toggle("haptics-master", in: app)
        XCTAssertTrue(strength.waitForNonExistence(timeout: 5))
        toggle("haptics-master", in: app)
        let before = strength.value as? String
        app.terminate()
        let resumed = launch(reset: false)
        hit("preferences-haptics", in: resumed)
        require(resumed.switches["haptic-翻页"].firstMatch, key: "value", equals: "0")
        require(resumed.switches["haptic-跳页"].firstMatch, key: "value", equals: "1")
        require(resumed.switches["haptic-收藏"].firstMatch, key: "value", equals: "1")
        XCTAssertEqual(resumed.sliders["haptic-strength"].firstMatch.value as? String, before)
        back("触感反馈", in: resumed)
        hit("preferences-appearance", in: resumed)
        XCTAssertTrue(element("accent-海蓝", in: resumed).isSelected)
        XCTAssertTrue(resumed.buttons["右侧"].firstMatch.isSelected)
    }

    #if targetEnvironment(simulator)
    @MainActor func testIconLargerText() {
        let app = launch(arguments: ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityM"])
        openTab("我的", in: app)
        hit("preferences-appearance", in: app)
        hit("preferences-icons", in: app)
        let first = element("icon-style-Classic", in: app)
        let third = element("icon-style-Turn", in: app)
        XCTAssertTrue(first.waitForExistence(timeout: 5))
        XCTAssertGreaterThan(third.frame.minY, first.frame.maxY)
        XCTAssertLessThanOrEqual(element("icon-style-Spine", in: app).frame.maxX, app.frame.maxX)
        capture("应用图标 · 大字")
    }

    @MainActor func testChangingAppIconOnSimulator() throws {
        func enter(_ app: XCUIApplication) {
            openTab("我的", in: app)
            hit("preferences-appearance", in: app)
            hit("preferences-icons", in: app)
            XCTAssertTrue(element("icon-status", in: app).waitForExistence(timeout: 5))
        }
        var app = launch(dark: true)
        enter(app)
        func selected(_ prefix: String) throws -> XCUIElement {
            let predicate = NSPredicate(format: "identifier BEGINSWITH %@ AND selected == true", prefix)
            return try XCTUnwrap(app.buttons.matching(predicate).allElementsBoundByIndex.first)
        }
        let original = try XCTUnwrap(element("icon-status", in: app).value as? String)
        let originalStyle = try selected("icon-style-").identifier
        let target = original == "SpineCoral" ? "TurnCoral" : "SpineCoral"
        let targetStyle = target == "SpineCoral" ? "Spine" : "Turn"
        let system = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        func apply(_ expected: String) {
            hit("icon-apply", in: app)
            // On a fresh simulator the first SpringBoard icon update can
            // take over eight seconds. Its completion waits for confirmation.
            let systemAlert = system.alerts.firstMatch
            let alert = systemAlert.waitForExistence(timeout: 20) ? systemAlert : app.alerts.firstMatch
            if alert.exists {
                for _ in 0..<3 {
                    guard alert.exists, alert.buttons.count == 1,
                          ["好", "OK"].contains(alert.buttons.firstMatch.label) else { break }
                    alert.buttons.firstMatch.tap()
                    if alert.waitForNonExistence(timeout: 1.5) { break }
                }
            }
            require(element("icon-status", in: app), key: "value", equals: expected)
            XCTAssertFalse(app.buttons["icon-apply"].isEnabled)
        }
        hit("icon-style-" + targetStyle, in: app)
        XCTAssertEqual(element("icon-status", in: app).value as? String, original)
        XCTAssertTrue(app.buttons["icon-apply"].isEnabled)
        capture("应用图标 · 深色")
        apply(target)
        app.terminate()
        app = launch(reset: false, dark: true)
        enter(app)
        require(element("icon-status", in: app), key: "value", equals: target)
        XCTAssertTrue(element("icon-style-" + targetStyle, in: app).isSelected)
        capture("应用图标 · 已应用")
        hit("icon-default", in: app)
        XCTAssertTrue(element("icon-style-Classic", in: app).isSelected)
        XCTAssertEqual(element("icon-status", in: app).value as? String, target)
        apply("AppIcon")
        if original != "AppIcon" {
            hit(originalStyle, in: app)
            apply(original)
        }
    }
    #endif

    @MainActor func testCollapsingNavigation() {
        let app = launch()
        hit("layout-options", in: app)
        app.buttons["大封面"].firstMatch.tap()
        for side in ["左侧", "右侧"] {
            openTab("我的", in: app)
            if !app.buttons[side].firstMatch.exists { hit("preferences-appearance", in: app) }
            app.buttons[side].firstMatch.tap()
            openTab("发现", in: app)
            let mid = app.coordinate(withNormalizedOffset: CGVector(dx: 0.47, dy: 0.68))
            mid.press(forDuration: 0.05, thenDragTo: mid.withOffset(CGVector(dx: 0, dy: -203)))
            let dock = element("expand-navigation", in: app)
            capture("折叠导航 · " + side)
            XCTAssertTrue(dock.waitForExistence(timeout: 5))
            XCTAssertEqual(dock.frame.midX < app.frame.midX, side == "左侧")
            let tab = app.tabBars.buttons["书架"].firstMatch
            XCTAssertFalse(tab.exists && tab.isHittable)
            dock.tap()
            XCTAssertTrue(dock.waitForNonExistence(timeout: 5))
            app.swipeDown()
        }
    }

    @MainActor func testExplorePreferencesAndExclusions() {
        let app = launch()
        openTab("我的", in: app)
        hit("preferences-recommendations", in: app)
        hit("recommendation-size", in: app)
        app.buttons["12 本"].firstMatch.tap()
        toggle("recommendation-reading", in: app)
        hit("recommendation-exclusions", in: app)
        let field = app.textFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 6))
        field.tap()
        field.typeText("Sky,SKY,artist:North\n")
        XCTAssertTrue(app.staticTexts["artist:North"].firstMatch.waitForExistence(timeout: 5))
        XCTAssertEqual(app.staticTexts.matching(identifier: "Sky").count, 1)
        XCTAssertFalse(app.staticTexts["SKY"].firstMatch.exists)
        back("排除标签", in: app)
        app.terminate()
        let resumed = launch(reset: false)
        hit("preferences-recommendations", in: resumed)
        require(resumed.switches["recommendation-reading"].firstMatch, key: "value", equals: "0")
        XCTAssertTrue(resumed.staticTexts["12 本"].firstMatch.exists ||
                      String(describing: element("recommendation-size", in: resumed).value).contains("12"))
        hit("recommendation-exclusions", in: resumed)
        let remove = resumed.buttons["移除 Sky"].firstMatch
        XCTAssertTrue(remove.waitForExistence(timeout: 5))
        remove.tap()
        XCTAssertTrue(remove.waitForNonExistence(timeout: 5))
        XCTAssertTrue(resumed.staticTexts["artist:North"].firstMatch.exists)
    }

    @MainActor func testAccountAvatar() {
        let app = launch(arguments: ["-TestProfileAvatar"])
        openTab("我的", in: app)
        XCTAssertTrue(element("preferences-account", in: app).waitForExistence(timeout: 6))
        hit("preferences-account", in: app)
        let status = element("avatar-status", in: app)
        require(status, key: "label", equals: "已同步网站头像")
        XCTAssertTrue(element("avatar-edit", in: app).isHittable)
        hit("avatar-refresh", in: app)
        require(status, key: "label", equals: "已同步网站头像")
        capture("账号 · 头像",grouped:true)
        back("书库与账号", in: app)
        capture("我的 · 头像",grouped:true,clearHeader:true)

        // The search controller must also return after an interrupted edge
        // gesture followed by an actual interactive pop, without moving rows.
        let field = app.searchFields.firstMatch
        let account = element("preferences-account", in: app)
        XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 6))
        let initial = field.frame
        let row = account.frame
        account.tap()
        XCTAssertTrue(element("avatar-edit", in: app).wait(for: \.isHittable, toEqual: true, timeout: 6))
        let left = app.coordinate(withNormalizedOffset: CGVector(dx: 0.006, dy: 0.53))
        let short = app.coordinate(withNormalizedOffset: CGVector(dx: 0.13, dy: 0.53))
        let far = app.coordinate(withNormalizedOffset: CGVector(dx: 0.94, dy: 0.53))
        left.press(forDuration: 0.06, thenDragTo: short, withVelocity: .slow, thenHoldForDuration: 0.4)
        XCTAssertTrue(element("avatar-edit", in: app).isHittable)
        let accountBar = app.navigationBars["书库与账号"].firstMatch
        XCTAssertTrue(accountBar.exists)
        // Release while still moving forward. A second stationary hold can
        // cancel even a long interactive pop. Verify the navigation first.
        left.press(forDuration: 0.06, thenDragTo: far, withVelocity: .default, thenHoldForDuration: 0)
        XCTAssertTrue(accountBar.waitForNonExistence(timeout: 6), "长滑应从书库与账号返回我的")
        XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertTrue(account.isHittable)
        XCTAssertFalse(app.navigationBars["书库与账号"].firstMatch.exists)
        XCTAssertEqual(initial, field.frame)
        XCTAssertEqual(row, account.frame)
        field.tap()
        field.typeText("面容")
        XCTAssertTrue(element("settings-result-privacy", in: app).wait(for: \.isHittable, toEqual: true, timeout: 6))
    }

    @MainActor func testReaderDefaultsPrivacyAndStorage() {
        let app = launch()
        openTab("我的", in: app)
        hit("preferences-reading", in: app)
        hit("reader-prefetch", in: app)
        app.buttons["各 3 页"].firstMatch.tap()
        toggle("two-finger-exit", in: app)
        capture("阅读与手势",grouped:true)
        back("阅读与手势", in: app)
        hit("preferences-network", in: app)
        hit("cache-limit", in: app)
        app.buttons["128 MB"].firstMatch.tap()
        capture("网络与存储",grouped:true)
        hit("clear-cache", in: app)
        hit("confirm-clear-cache", in: app)
        back("网络与存储", in: app)
        hit("preferences-privacy", in: app)
        toggle("save-history", in: app)
        back("隐私与记录", in: app)
        hit("preferences-browsing", in: app)
        toggle("browse-open", in: app)
        toggle("browse-heart", in: app)
        capture("书架与发现")
        openTab("发现", in: app)
        XCTAssertFalse(element("heart-sample-1", in: app).exists)
        hit("book-sample-1", in: app)
        let page = element("reader-page", in: app)
        require(page, key: "value", equals: "1 / 7")
        hit("reader-actions", in: app)
        XCTAssertTrue(app.buttons["设为封面"].firstMatch.waitForExistence(timeout: 5))
        XCTAssertFalse(element("reader-similar", in: app).exists)
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.07, dy: 0.15)).tap()
        XCTAssertTrue(app.buttons["设为封面"].firstMatch.waitForNonExistence(timeout: 4))
        hit("reader-settings", in: app)
        XCTAssertTrue(element("reader-prefetch", in: app).waitForExistence(timeout: 5))
        XCTAssertTrue(app.staticTexts["各 3 页"].firstMatch.exists ||
                      String(describing: element("reader-prefetch", in: app).value).contains("3"))
        app.buttons["完成"].firstMatch.tap()
        app.swipeLeft()
        require(page, key: "value", equals: "2 / 7")
        let visible = element("reader-image-2", in: app)
        XCTAssertTrue(visible.waitForExistence(timeout: 6))
        visible.twoFingerTap()
        XCTAssertTrue(page.waitForNonExistence(timeout: 6))
        hit("book-sample-1", in: app)
        require(page, key: "value", equals: "1 / 7")
        hit("reader-close", in: app)
    }

    @MainActor func testLargeCoversFillWidth() {
        let app = launch()
        hit("layout-options", in: app)
        app.buttons["大封面"].firstMatch.tap()
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        for orientation in [UIDeviceOrientation.portrait, .landscapeLeft] {
            device.orientation = orientation
            let start = element("book-sample-1", in: app)
            XCTAssertTrue(start.waitForExistence(timeout: 7))
            let first = start.frame
            let cards = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'book-sample-'"))
            let row = cards.allElementsBoundByIndex.map(\.frame).filter { abs($0.minY - first.minY) < 3 }
            let last = row.map(\.maxX).max() ?? 0
            capture(orientation == .portrait ? "大封面" : "大封面 · 横屏")
            // The iPad sidebar changes the leading edge by 280 pt. Compare
            // against the content header, including the landscape safe area.
            XCTAssertGreaterThanOrEqual(row.count, 2)
            XCTAssertEqual(last, element("layout-options", in: app).frame.maxX, accuracy: 4,
                           "The cover grid should align with the trailing content margin")
        }
        device.orientation = .portrait
        hit("layout-options", in: app)
        let standard = app.buttons["标准"].firstMatch
        XCTAssertTrue(standard.waitForExistence(timeout: 5))
        standard.tap()
        XCTAssertTrue(element("book-sample-1", in: app).isHittable)
        XCTAssertLessThan(app.frame.width, app.frame.height)
    }


    @MainActor private func checkEmptyMountActions(in app: XCUIApplication) {
        var bottom: CGFloat = 0
        for id in ["choose-folder", "choose-archive", "import-archive-copy", "use-local-folder"] {
            let action = app.buttons[id].firstMatch
            XCTAssertTrue(action.waitForExistence(timeout: 6), id)
            XCTAssertTrue(action.isHittable, id)
            let bounds = action.frame
            // Frames on the 3× screen use thirds of a point. Subtracting
            // their edges can turn a 44 pt row into 43.99999999999994.
            let rounding = max(bounds.maxX, bounds.maxY).ulp
            XCTAssertGreaterThanOrEqual(bounds.width + rounding, 44, id)
            XCTAssertGreaterThanOrEqual(bounds.height + rounding, 44, id)
            XCTAssertGreaterThanOrEqual(bounds.minY + rounding, bottom, id)
            bottom = bounds.maxY
            #if MOUNT_FIXTURE
            print("MOUNT TARGET", id, bounds)
            #endif
        }
    }

    @MainActor func testLocalComicsDirectory() {
        let app = launch()
        openTab("我的", in: app)
        hit("preferences-folders", in: app)
        checkEmptyMountActions(in: app)
        hit("mount-help", in: app)
        for text in ["当前包标识", "dev.nhshelf.reader"] {
            let field = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS %@ OR value CONTAINS %@", text, text)).firstMatch
            XCTAssertTrue(field.waitForExistence(timeout: 6))
        }
        capture("挂载安装检查")
        app.buttons["完成"].firstMatch.tap()
        hit("use-local-folder", in: app)
        XCTAssertTrue(app.navigationBars["漫画"].firstMatch.waitForExistence(timeout: 10))
        XCTAssertTrue(app.staticTexts.containing(NSPredicate(format: "label CONTAINS 'NHshelf → 漫画'")).firstMatch.exists)
        capture("本机目录")
        app.terminate()
        let reopened = launch(reset: false)
        openTab("我的", in: reopened)
        hit("preferences-folders", in: reopened)
        XCTAssertTrue(element("mounted-漫画", in: reopened).waitForExistence(timeout: 6))
    }

    #if MOUNT_FIXTURE
    @MainActor private func checkLargeMountActions() throws {
        let app = launch(dark: true, arguments: ["-UIPreferredContentSizeCategoryName",
                                                 "UICTContentSizeCategoryAccessibilityXXXL"])
        defer { app.terminate() }
        openTab("我的", in: app)
        let entry = app.buttons["preferences-folders"].firstMatch
        for _ in 0..<5 {
            if entry.isHittable { break }
            app.swipeUp()
        }
        XCTAssertTrue(entry.isHittable)
        entry.tap()
        let first = app.buttons["choose-folder"].firstMatch
        XCTAssertTrue(first.waitForExistence(timeout: 6))
        capture("大字文件入口")
        try app.performAccessibilityAudit(for: [.hitRegion, .textClipped])
        for id in ["choose-folder", "choose-archive", "import-archive-copy", "use-local-folder"] {
            let action = app.buttons[id].firstMatch
            let tab = app.tabBars.firstMatch
            let bottom = tab.exists && tab.frame.midY > app.frame.midY ? tab.frame.minY : app.frame.maxY
            for _ in 0..<5 {
                if action.isHittable && action.frame.maxY <= bottom { break }
                app.swipeUp()
            }
            XCTAssertTrue(action.isHittable, id)
            XCTAssertLessThanOrEqual(action.frame.maxY, bottom, id)
            XCTAssertTrue(app.frame.contains(action.frame), id)
            XCTAssertGreaterThanOrEqual(action.frame.width, 44, id)
            XCTAssertGreaterThanOrEqual(action.frame.height + action.frame.maxY.ulp, 44, id)
        }
        capture("大字文件末项")
        try app.performAccessibilityAudit(for: [.hitRegion, .textClipped])
        app.buttons["use-local-folder"].firstMatch.tap()
        XCTAssertTrue(app.navigationBars["漫画"].firstMatch.waitForExistence(timeout: 10))
    }

    // Opt-in only. Requires an external NH-Folder-Test-* directory in Files
    // containing NH-CBZ.cbz and NH-ZIP.zip with a readable first page.
    @MainActor func testSystemFolderPicker() throws {
        try checkLargeMountActions()
        for target in ["copyCBZ", "copyZIP", "NH-CBZ", "", "menu", "NH-ZIP"] {
            let app = launch()
            let directory = target.isEmpty || target == "menu"
            let copying = target.hasPrefix("copy")
            let cbzSelected = target.hasSuffix("CBZ")
            if target == "menu" {
                openTab("下载", in: app)
                hit("import", in: app)
                app.buttons["挂载文件夹"].firstMatch.tap()
            } else {
                openTab("我的", in: app)
                hit("preferences-folders", in: app)
                if target == "copyCBZ" {
                    checkEmptyMountActions(in: app)
                    capture("系统文件入口")
                    try app.performAccessibilityAudit(for: [.hitRegion, .textClipped])
                }
                hit(copying ? "import-archive-copy" : (target == "NH-ZIP" ? "choose-archive" : "choose-folder"), in: app)
            }
            let open = element("DOCPicker.actionButton", in: app)
            let plain = app.cells.matching(NSPredicate(format: "label BEGINSWITH 'NH-Folder-Test-2'")).firstMatch
            let folder = app.cells.matching(NSPredicate(format: "label BEGINSWITH 'NH-Folder-Test-'")).firstMatch
            let cbz = app.cells.matching(NSPredicate(format: "label BEGINSWITH 'NH-CBZ'")).firstMatch
            let zip = app.cells.matching(NSPredicate(format: "label BEGINSWITH 'NH-ZIP'")).firstMatch
            // A fresh Files picker opens to Recents. Navigate to the fixture in
            // On My Device, and reuse the last directory on subsequent opens.
            let picker = element("Browse View (Picker)", in: app)
            XCTAssertTrue(picker.waitForExistence(timeout: 14))
            let browse = app.tabBars["DOC.browsingModeTabBar"].buttons["浏览"].firstMatch
            if browse.waitForExistence(timeout: 5), !browse.isSelected { browse.tap() }
            // Files may start inside this reader's own empty folder.
            // Go back only from that folder, never above the sample location.
            let home = app.buttons["NHshelf, 操作菜单"].firstMatch
            if home.waitForExistence(timeout: 2) {
                app.buttons["DOC.navBarButton.backInHistory"].firstMatch.tap()
            }
            let names = ["我的iPhone", "我的 iPhone", "我的iPad", "我的 iPad", "On My iPhone", "On My iPad"]
            let local = app.descendants(matching: .any).matching(NSPredicate(format: "label IN %@", names)).firstMatch
            if !cbz.waitForExistence(timeout: 2), !folder.exists,
               local.waitForExistence(timeout: 5) { local.tap() }
            if !cbz.waitForExistence(timeout: 2), folder.waitForExistence(timeout: 6) {
                (plain.exists ? plain : folder).tap()
            }
            if !cbz.waitForExistence(timeout: 2) { capture("Picker-Location") }
            if directory { XCTAssertTrue(open.waitForExistence(timeout: 6)) }
            XCTAssertTrue(cbz.waitForExistence(timeout: 6))
            XCTAssertTrue(zip.exists)
            XCTAssertTrue(cbz.isEnabled && zip.isEnabled)
            if target == "copyCBZ" { capture("兼容单本选择") }
            if directory {
                capture("系统目录选择")
                // Wait for Files to settle after navigating. A single Open must suffice.
                Thread.sleep(forTimeInterval: 3)
                open.tap()
                XCTAssertTrue(open.waitForNonExistence(timeout: 8))
            }
            else {
                (cbzSelected ? cbz : zip).tap()
                if copying { XCTAssertTrue(open.waitForNonExistence(timeout: 8)) }
            }
            let title = cbzSelected ? "NH-CBZ" : "NH-ZIP"
            let book = app.buttons[title].firstMatch
            let loaded = book.waitForExistence(timeout: 10)
            if !loaded { print("MOUNT ERROR", app.alerts.debugDescription, app.cells.debugDescription) }
            XCTAssertTrue(loaded)
            XCTAssertEqual(app.buttons[cbzSelected ? "NH-ZIP" : "NH-CBZ"].firstMatch.exists, directory)
            if directory { capture("目录打开后") }
            if target == "copyCBZ" { capture("兼容导入完成") }
            book.tap()
            hit("read-book", in: app)
            XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 10))
            app.terminate()
            let again = launch(reset: false)
            openTab("书架", in: again)
            again.buttons["本机"].firstMatch.tap()
            let second = again.buttons[directory ? "NH-CBZ" : title].firstMatch
            XCTAssertTrue(second.waitForExistence(timeout: 8))
            second.tap()
            hit("read-book", in: again)
            XCTAssertTrue(element("reader-image-1", in: again).waitForExistence(timeout: 10))
            again.terminate()
            print("MOUNT PASSED", target.isEmpty ? "folder" : target)
        }
    }

    #endif

    @MainActor func testIncomingCBZ() {
        let app = launch(arguments: ["-OpenTestCBZ"])
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 12))
        hit("reader-close", in: app)
        XCTAssertTrue(app.buttons["海边来信"].firstMatch.waitForExistence(timeout: 6))
        app.terminate()
        let reopened = launch(reset: false)
        openTab("书架", in: reopened)
        XCTAssertTrue(reopened.buttons["海边来信"].firstMatch.waitForExistence(timeout: 6))
        openTab("我的", in: reopened)
        hit("preferences-account", in: reopened)
        hit("add-account", in: reopened)
        hit("website-login", in: reopened)
        hit("connect-selected-key", in: reopened)
        XCTAssertTrue(element("login-feedback", in: reopened).waitForExistence(timeout: 5))
        hit("close-web-login", in: reopened)
        XCTAssertTrue(element("website-login", in: reopened).waitForExistence(timeout: 6))
        reopened.buttons["取消"].firstMatch.tap()
        hit("portable-library", in: reopened)
        XCTAssertTrue(element("choose-auto-backup", in: reopened).waitForExistence(timeout: 6))
        XCTAssertTrue(reopened.buttons["更新备份并显示恢复码"].waitForExistence(timeout: 6))
    }

    @MainActor func testMissingMountResumeAndRefresh() {
        let app = launch(arguments:["-MountTestBooks","-TestMissingMount"])
        let resume = app.buttons.matching(NSPredicate(format:"identifier BEGINSWITH 'resume-' AND label CONTAINS '第一卷'")).firstMatch
        XCTAssertTrue(resume.waitForExistence(timeout: 12))
        XCTAssertTrue(resume.label.contains("第 3 页"))
        resume.tap()
        hit("reader-retry",in:app)
        XCTAssertTrue(element("reader-manage-mounts",in:app).waitForExistence(timeout: 8))
        XCTAssertFalse(element("reader-page",in:app).exists)
        for key in ["reader-retry","reader-manage-mounts"] {
            let control = element(key,in:app)
            XCTAssertTrue(control.isHittable)
            XCTAssertGreaterThanOrEqual(control.frame.width,44,key)
            XCTAssertGreaterThanOrEqual(control.frame.height,44,key)
        }
        capture("续读 · 来源暂缺")
        hit("reader-manage-mounts",in:app)
        XCTAssertTrue(element("mounted-海风书库",in:app).waitForExistence(timeout:8))
        back("挂载文件夹",in:app)
        openTab("发现",in:app)
        XCTAssertTrue(resume.waitForExistence(timeout:6))
        XCTAssertTrue(resume.label.contains("第 3 页"))
        app.terminate()

        let again = launch(reset:false,arguments:["-ReturnTestMount"])
        openTab("发现",in:again)
        let retry = again.buttons.matching(NSPredicate(format:"identifier BEGINSWITH 'resume-' AND label CONTAINS '第一卷'")).firstMatch
        XCTAssertTrue(retry.waitForExistence(timeout: 10))
        XCTAssertTrue(retry.label.contains("第 3 页"))
        retry.tap()
        let button = element("reader-retry",in:again)
        if button.waitForExistence(timeout: 3) { button.tap() }
        require(element("reader-page",in:again),key:"value",equals:"3 / 4")
        XCTAssertTrue(element("reader-image-3",in:again).waitForExistence(timeout:8))
        hit("reader-close",in:again)
        XCTAssertTrue(retry.waitForExistence(timeout:6))
        XCTAssertTrue(retry.label.contains("第 3 页"))
    }

    @MainActor func testMountedShelfAndContinue() {
        let app = launch(arguments: ["-MountTestBooks"])
        XCTAssertTrue(app.buttons["第一卷"].firstMatch.waitForExistence(timeout: 12))
        XCTAssertTrue(element("local-folders", in: app).waitForExistence(timeout: 6))
        hit("local-folders", in: app)
        XCTAssertTrue(element("mounted-海风书库", in: app).waitForExistence(timeout: 5))
        capture("挂载文件夹")
        back("挂载文件夹", in: app)
        XCTAssertTrue(app.buttons["第一卷"].firstMatch.waitForExistence(timeout: 6))
        capture("书架 · 本机")
        hit("local-folders", in: app)
        hit("folder-more-海风书库", in: app)
        XCTAssertTrue(element("rescan-海风书库", in: app).waitForExistence(timeout: 5))
        capture("挂载 · 更多")
        hit("rescan-海风书库", in: app)
        hit("mounted-海风书库", in: app)
        hit("folder-directories", in: app)
        hit("directory-番外篇", in: app)
        XCTAssertTrue(app.navigationBars["选择目录"].firstMatch.waitForNonExistence(timeout: 6))
        let extra = app.buttons["海边小记"].firstMatch
        XCTAssertTrue(extra.waitForExistence(timeout: 6))
        XCTAssertFalse(app.buttons["第一卷"].firstMatch.exists)
        capture("挂载 · 子目录")
        hit("folder-directories", in: app)
        hit("directory-all", in: app)
        let first = app.buttons["第一卷"].firstMatch
        XCTAssertTrue(first.waitForExistence(timeout: 6))
        first.tap()
        hit("read-book", in: app)
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 7))
        hit("reader-pages", in: app)
        hit("page-4", in: app)
        XCTAssertTrue(element("reader-return", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-next", in: app).exists)
        hit("reader-return", in: app)
        for page in 2...4 {
            app.typeKey(.rightArrow, modifierFlags: [])
            require(element("reader-page", in: app), key: "value", equals: "\(page) / 4")
        }
        XCTAssertTrue(element("reader-image-4", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-next", in: app).exists)
        app.typeKey(.rightArrow, modifierFlags: [])
        for key in ["reader-next","reader-list","reader-review"] {
            let control = element(key,in:app)
            XCTAssertTrue(control.wait(for: \.isHittable,toEqual:true,timeout:5))
            XCTAssertGreaterThanOrEqual(control.frame.height,44,key)
        }
        capture("阅读 · 末页之后")
        hit("reader-review", in: app)
        require(element("reader-page", in:app),key:"value",equals:"4 / 4")
        XCTAssertTrue(element("reader-image-4",in:app).isHittable)
        app.typeKey(.rightArrow, modifierFlags: [])
        hit("reader-next", in: app)
        require(element("reader-page", in: app), key: "value", equals: "1 / 4")
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 7))
        hit("reader-close", in: app)
        app.terminate()
        let again = launch(reset: false)
        XCTAssertTrue(again.buttons["第二卷"].firstMatch.waitForExistence(timeout: 10))
        hit("local-folders", in: again)
        hit("folder-more-海风书库", in: again)
        hit("unmount-海风书库", in: again)
        again.buttons["卸载文件夹"].firstMatch.tap()
        XCTAssertTrue(element("mounted-海风书库", in: again).waitForNonExistence(timeout: 6))
    }

    @MainActor func testLongPressBookPreviewAndRead() {
        let app = launch()
        let cover = element("book-sample-1", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 8))
        cover.press(forDuration: 1.2)
        let read = app.buttons["阅读"].firstMatch
        XCTAssertTrue(read.waitForExistence(timeout: 6))
        capture("长按预览")
        read.tap()
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
        hit("reader-close", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 5))
        cover.press(forDuration: 1.2)
        hit("cover-similar", in: app)
        require(element("explore-seed", in: app), key: "label", equals: "更换起点，赤色轨道")
    }

    @MainActor func testExploreFromReaderAndRelaunch() {
        let app = launch()
        hit("resume-sample-0", in: app)
        XCTAssertTrue(element("reader-actions", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(app.keyboards.firstMatch.exists, "Opening a book must not summon the on-screen keyboard")
        hit("reader-actions", in: app)
        XCTAssertTrue(element("reader-similar", in: app).waitForExistence(timeout: 5))
        capture("阅读 · 更多")
        XCTAssertFalse(app.keyboards.firstMatch.exists, "The menu must not summon the on-screen keyboard")
        hit("reader-similar", in: app)
        require(element("explore-seed", in: app), key: "label", equals: "更换起点，潮汐来信")
        XCTAssertTrue(element("heart-sample-6", in: app).waitForExistence(timeout: 5))
        app.buttons["下一本"].firstMatch.tap()
        require(element("explore-position", in: app), key: "label", equals: "2 / 2")
        let title = element("explore-cover", in: app).label
        app.terminate()
        let reopened = launch(reset: false)
        require(element("explore-seed", in: reopened), key: "label", equals: "更换起点，潮汐来信")
        require(element("explore-position", in: reopened), key: "label", equals: "2 / 2")
        XCTAssertEqual(element("explore-cover", in: reopened).label, title)
    }

    @MainActor func testReaderKeyboardControls() {
        let app = launch()
        hit("resume-sample-0", in: app)
        let page = element("reader-page", in: app)
        require(page, key: "value", equals: "2 / 4")
        app.typeKey("f", modifierFlags: .command)
        XCTAssertFalse(element("browse-tags", in: app).exists)
        app.typeKey(.rightArrow, modifierFlags: [])
        require(page, key: "value", equals: "3 / 4")
        app.typeKey(.leftArrow, modifierFlags: [])
        require(page, key: "value", equals: "2 / 4")
        app.typeKey(" ", modifierFlags: [])
        require(page, key: "value", equals: "3 / 4")
        app.typeKey("b", modifierFlags: [])
        require(element("reader-bookmark", in: app), key: "label", equals: "移除书签")
        XCTAssertFalse(app.keyboards.firstMatch.exists)
        page.tap()
        let field = app.textFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 4))
        capture("阅读 · 跳页")
        field.coordinate(withNormalizedOffset: CGVector(dx: 0.84, dy: 0.5)).tap()
        field.typeText("4")
        require(field, key: "value", equals: "4")
        let go = app.navigationBars["跳页"].buttons["前往"].firstMatch
        XCTAssertTrue(go.isHittable)
        go.tap()
        require(page, key: "value", equals: "4 / 4")
        app.typeKey(.leftArrow, modifierFlags: [])
        require(page, key: "value", equals: "3 / 4")
        XCTAssertFalse(app.keyboards.firstMatch.exists)
        app.typeKey("w", modifierFlags: .command)
        XCTAssertTrue(page.waitForNonExistence(timeout: 6))
        let discovery = element("continue-sample-0", in: app)
        XCTAssertTrue(discovery.isHittable)
        let browse = element("browse-tags", in: app)
        XCTAssertFalse(browse.exists, "The underlying tab must not have opened search while reading")
        app.typeKey("f", modifierFlags: .command)
        XCTAssertTrue(browse.waitForExistence(timeout: 6))
        let search = app.searchFields.firstMatch
        XCTAssertTrue(search.wait(for: \.isHittable, toEqual: true, timeout: 6))
        search.tap()
        search.typeText("7")
        require(search, key: "value", equals: "7")
        app.typeKey("f", modifierFlags: .command)
        require(search, key: "value", equals: "7")
        if app.buttons["取消"].firstMatch.exists { app.buttons["取消"].firstMatch.tap() }
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(discovery.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertFalse(browse.exists, "A second shortcut in a field must not push another search")
    }

    @MainActor func testPressedPageActionsAndJump() {
        let app = launch()
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        hit("resume-sample-0", in: app)
        let page = element("reader-image-2", in: app)
        XCTAssertTrue(page.waitForExistence(timeout: 8))
        let label = element("reader-page", in: app)
        require(label, key: "value", equals: "2 / 4")
        page.press(forDuration: 1.1)
        let mark = app.buttons.matching(NSPredicate(format: "label == %@ AND identifier != %@",
                                                    "添加书签", "reader-bookmark")).firstMatch
        XCTAssertTrue(mark.waitForExistence(timeout: 5))
        capture("阅读 · 长按图片")
        mark.tap()
        require(element("reader-bookmark", in: app), key: "label", equals: "移除书签")
        device.orientation = .landscapeLeft
        require(label, key: "value", equals: "2–3 / 4")
        let third = element("reader-image-3", in: app)
        XCTAssertTrue(third.waitForExistence(timeout: 6))
        third.press(forDuration: 1.1)
        XCTAssertTrue(mark.waitForExistence(timeout: 5), "The second page in a spread has its own actions")
        mark.tap()
        require(label, key: "value", equals: "2–3 / 4")
        device.orientation = .portrait
        require(label, key: "value", equals: "2 / 4")
        hit("reader-actions", in: app)
        app.buttons["设为封面"].firstMatch.tap()
        hit("reader-actions", in: app)
        XCTAssertTrue(app.buttons["恢复默认封面"].firstMatch.waitForExistence(timeout: 5))
        app.buttons["恢复默认封面"].firstMatch.tap()
        let slider = app.sliders["reader-scrubber"].firstMatch
        XCTAssertTrue(slider.waitForExistence(timeout: 5))
        slider.adjust(toNormalizedSliderPosition: 1)
        require(label, key: "value", equals: "4 / 4")
        hit("reader-return", in: app)
        require(label, key: "value", equals: "2 / 4")
        hit("reader-close", in: app)
    }

    @MainActor func testToolbarSwipeAndExit() {
        let app = launch()
        hit("resume-sample-0", in: app)
        let label = element("reader-page", in: app)
        require(label, key: "value", equals: "2 / 4")
        let origin = label.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        origin.press(forDuration: 0.06, thenDragTo: origin.withOffset(CGVector(dx: -108, dy: 0)))
        require(label, key: "value", equals: "3 / 4")
        origin.press(forDuration: 0.06, thenDragTo: origin.withOffset(CGVector(dx: 108, dy: 0)))
        require(label, key: "value", equals: "2 / 4")
        let center = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.4))
        center.press(forDuration: 0.05, thenDragTo: center.withOffset(CGVector(dx: 0, dy: 195)))
        XCTAssertTrue(element("continue-sample-0", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-close", in: app).exists)
    }

    @MainActor func testReaderRotationAndBookmarks() {
        let app = launch()
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        device.orientation = .portrait
        XCTAssertTrue(element("continue-sample-0", in: app).waitForExistence(timeout: 8))
        capture("发现")
        hit("resume-sample-0", in: app)
        hit("reader-bookmark", in: app)
        require(element("reader-bookmark", in: app), key: "label", equals: "移除书签")
        hit("reader-pages", in: app)
        XCTAssertTrue(element("page-3", in: app).waitForExistence(timeout: 6))
        capture("页面预览")
        hit("page-3", in: app)
        let label = element("reader-page", in: app)
        require(label, key: "value", equals: "3 / 4")
        XCTAssertTrue(element("reader-image-3", in: app).waitForExistence(timeout: 8))
        capture("阅读 · 竖屏")
        device.orientation = .landscapeLeft
        require(label, key: "value", equals: "2–3 / 4")
        capture("阅读 · 横屏")
        hit("reader-close", in: app)
        XCTAssertTrue(element("continue-sample-0", in: app).waitForExistence(timeout: 8))
        capture("发现 · 横屏")
    }

    @MainActor func testDownloadAndRelaunch() {
        let app = launch()
        hit("book-sample-1", in: app)
        XCTAssertTrue(element("download-sample-1", in: app).waitForExistence(timeout: 8))
        capture("作品详情")
        hit("download-sample-1", in: app)
        let saved = element("download-sample-1", in: app)
        require(saved, key: "label", equals: "已下载")
        XCTAssertFalse(saved.isEnabled)
        capture("作品详情 · 已下载")
        openTab("下载", in: app)
        XCTAssertTrue(element("local-sample-1", in: app).waitForExistence(timeout: 15))
        capture("下载")
        XCTAssertFalse(element("import-inline", in: app).exists)
        hit("import", in: app)
        XCTAssertTrue(app.buttons["导入图片或压缩包"].firstMatch.waitForExistence(timeout: 5))
        XCTAssertTrue(app.buttons["挂载文件夹"].firstMatch.exists)
        app.buttons["管理挂载"].firstMatch.tap()
        XCTAssertTrue(element("choose-folder", in: app).waitForExistence(timeout: 5))
        capture("挂载 · 未添加")
        back("挂载文件夹", in: app)
        app.terminate()
        let reopened = launch(reset: false)
        hit("local-sample-1", in: reopened)
        XCTAssertTrue(element("reader-image-1", in: reopened).waitForExistence(timeout: 8))
        capture("下载后重开")
        hit("reader-close", in: reopened)
        openTab("发现", in: reopened)
        hit("book-sample-1", in: reopened)
        require(element("download-sample-1", in: reopened), key: "label", equals: "已下载")
    }

    @MainActor func testDetailTagsAndInlinePreview() {
        let app = launch(arguments: ["-TestLongPreview"])
        hit("book-sample-1", in: app)
        let strip = element("preview-strip-1", in: app)
        XCTAssertTrue(strip.waitForExistence(timeout: 8))
        XCTAssertTrue(strip.isHittable, "Preview should be visible before scrolling")
        XCTAssertTrue(element("detail-tag-101", in: app).isHittable)
        XCTAssertTrue(element("detail-tag-165194", in: app).isHittable)
        XCTAssertFalse(element("detail-tag-401", in: app).exists)
        capture("详情 · 收起标签")
        hit("detail-tags", in: app)
        let group = element("detail-tag-401", in: app)
        XCTAssertTrue(group.waitForExistence(timeout: 5))
        capture("详情 · 所有标签")
        hit("detail-tags", in: app)
        XCTAssertTrue(group.waitForNonExistence(timeout: 5))
        hit("preview-expand", in: app)
        let first = element("preview-page-1", in: app)
        XCTAssertTrue(first.waitForExistence(timeout: 5))
        XCTAssertTrue(strip.waitForNonExistence(timeout: 5))
        let last = element("preview-page-37", in: app)
        let collapse = element("preview-collapse", in: app)
        for _ in 0..<8 where !collapse.isHittable { app.swipeUp() }
        XCTAssertTrue(collapse.isHittable)
        XCTAssertTrue(last.isHittable)
        capture("详情 · 全部预览")
        last.tap()
        require(element("reader-page", in: app), key: "value", equals: "37 / 37")
        XCTAssertTrue(element("reader-confirm", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-next", in: app).exists)
        hit("reader-close", in: app)
        XCTAssertTrue(last.waitForExistence(timeout: 6))
        XCTAssertNotEqual(last.value as? String, "上次阅读")
        last.tap()
        XCTAssertTrue(element("reader-image-37", in: app).waitForExistence(timeout: 6))
        hit("reader-confirm", in: app)
        XCTAssertTrue(element("reader-confirm", in: app).waitForNonExistence(timeout: 5))
        hit("reader-close", in: app)
        require(last, key: "value", equals: "上次阅读")
        hit("preview-collapse", in: app)
        XCTAssertTrue(strip.waitForExistence(timeout: 6))
        XCTAssertTrue(strip.isHittable)
        XCTAssertTrue(element("preview-expand", in: app).isHittable)
        XCTAssertFalse(last.exists)
    }

    @MainActor func testVeryLongPreview() {
        let arguments = ["-TestVeryLongPreview"]
        let app = launch(arguments: arguments)
        let resume = element("resume-sample-1", in: app)
        XCTAssertTrue(resume.waitForExistence(timeout: 6))
        let original = resume.label
        hit("continue-sample-1", in: app)
        let title = element("detail-title", in: app)
        let thumbnail = element("preview-strip-1", in: app)
        let toggle = element("preview-expand", in: app)
        let page = element("reader-page", in: app)
        XCTAssertTrue(thumbnail.wait(for: \.isHittable, toEqual: true, timeout: 8))
        let titleText = title.label
        XCTAssertGreaterThan(titleText.count, 80)
        XCTAssertTrue(app.frame.contains(thumbnail.frame))
        capture("详情 · 超长标题与首行")
        toggle.tap()
        let one = element("preview-page-1", in: app)
        XCTAssertTrue(one.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertFalse(thumbnail.exists)
        let drag = app.coordinate(withNormalizedOffset: CGVector(dx: 0.49, dy: 0.77))
        for _ in 0..<2 {
            drag.press(forDuration: 0.1, thenDragTo: drag.withOffset(CGVector(dx: 0, dy: -230)),
                       withVelocity: .slow, thenHoldForDuration: 0.15)
        }
        let target = element("preview-page-16", in: app)
        XCTAssertTrue(target.wait(for: \.isHittable, toEqual: true, timeout: 5))
        let position = target.frame.midY
        capture("详情 · 五千页展开")
        target.tap()
        require(page, key: "value", equals: "16 / 5000")
        XCTAssertTrue(element("reader-image-16", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("reader-confirm", in: app).isHittable)
        hit("reader-close", in: app)
        XCTAssertTrue(target.wait(for: \.isHittable, toEqual: true, timeout: 5))
        XCTAssertEqual(target.frame.midY, position, accuracy: 2)
        for _ in 0..<3 where !toggle.isHittable { app.swipeDown() }
        XCTAssertTrue(toggle.isHittable)
        toggle.tap()
        XCTAssertTrue(thumbnail.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertFalse(one.exists)
        hit("detail-preview", in: app)
        let current = element("page-4999", in: app)
        let last = element("page-5000", in: app)
        XCTAssertTrue(current.wait(for: \.isHittable, toEqual: true, timeout: 8))
        XCTAssertTrue(last.isHittable)
        capture("详情 · 五千页定位")
        last.tap()
        require(page, key: "value", equals: "5000 / 5000")
        XCTAssertTrue(element("reader-image-5000", in: app).waitForExistence(timeout: 8))
        XCTAssertTrue(element("reader-confirm", in: app).isHittable)
        XCTAssertFalse(element("reader-next", in: app).exists)
        hit("reader-close", in: app)
        XCTAssertTrue(thumbnail.wait(for: \.isHittable, toEqual: true, timeout: 5))
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(resume.wait(for: \.isHittable, toEqual: true, timeout: 5))
        XCTAssertEqual(resume.label, original)
        let number = 4_999.formatted(.number.locale(Locale(identifier: "zh_CN")))
        XCTAssertEqual(resume.label, "继续阅读《\(titleText)》，第 \(number) 页")
        resume.tap()
        require(page, key: "value", equals: "4999 / 5000")
        XCTAssertFalse(element("reader-confirm", in: app).exists)
        hit("reader-close", in: app)
        app.terminate()
        let reopened = launch(reset: false, arguments: arguments)
        hit("resume-sample-1", in: reopened)
        require(element("reader-page", in: reopened), key: "value", equals: "4999 / 5000")
    }

    @MainActor func testDimmedArtworkKeepsLanguageMark() throws {
        let app = launch()
        hit("book-sample-2", in: app)
        hit("detail-more", in: app)
        let finish = app.buttons["标为读完"].firstMatch
        XCTAssertTrue(finish.waitForExistence(timeout: 6))
        finish.tap()
        XCTAssertTrue(finish.waitForNonExistence(timeout: 6))
        hit("detail-more", in: app)
        XCTAssertTrue(app.buttons["标为未读"].firstMatch.waitForExistence(timeout: 6))
        app.terminate()

        // Compare the same finished book at rest, away from the heart,
        // status badges and tab bar. The text should keep its solid backing.
        func sample(_ book: XCUIElement, in catalog: XCUIApplication) throws -> (art: [UInt8], mark: [UInt8]) {
            XCTAssertTrue(book.wait(for: \.isHittable, toEqual: true, timeout: 6))
            require(book, key: "value", equals: "无字")
            let frame = book.frame
            let shot = try XCTUnwrap(XCUIScreen.main.screenshot().image.cgImage)
            let scale = CGFloat(shot.width) / catalog.frame.width
            func crop(_ box: CGRect) throws -> [UInt8] {
                XCTAssertTrue(frame.contains(box))
                let pixels = box.applying(CGAffineTransform(scaleX: scale, y: scale)).integral
                let image = try XCTUnwrap(shot.cropping(to: pixels))
                var gray = [UInt8](repeating: 0, count: image.width * image.height)
                try gray.withUnsafeMutableBytes { bytes in
                    let ctx = try XCTUnwrap(CGContext(data: bytes.baseAddress, width: image.width, height: image.height,
                        bitsPerComponent: 8, bytesPerRow: image.width, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: 0))
                    ctx.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
                }
                return gray
            }
            let art = try crop(CGRect(x: frame.midX-24, y: frame.minY+57, width: 48, height: 48))
            let mark = try crop(CGRect(x: frame.minX+12, y: frame.minY+10, width: 24, height: 12))
            return (art,mark)
        }

        let original = launch(reset: false)
        openTab("发现", in: original)
        let first = try sample(element("book-sample-2",in:original), in:original)
        capture("发现 · 已读原色")
        openTab("我的", in: original)
        hit("preferences-browsing", in: original)
        let dim = original.switches["淡化已读作品"].firstMatch
        require(dim, key: "value", equals: "0")
        if !dim.isHittable { original.swipeUp() }
        toggle("淡化已读作品", in: original)
        original.terminate()

        let changed = launch(reset: false)
        openTab("发现", in: changed)
        let second = try sample(element("book-sample-2",in:changed), in:changed)
        capture("发现 · 淡化已读")
        func level(_ values: [UInt8], _ percent: Int) -> Int {
            Int(values.sorted()[values.count*percent/100])
        }
        print("NH_DIM art", level(first.art,50), level(second.art,50),
              "mark", level(first.mark,5), level(first.mark,99), level(second.mark,5), level(second.mark,99))
        XCTAssertGreaterThan(level(second.art,50)-level(first.art,50), 20)
        for mark in [first.mark,second.mark] {
            XCTAssertLessThan(level(mark,5), 55)
            XCTAssertGreaterThan(level(mark,99), 220)
        }
        for percent in [5,99] {
            XCTAssertEqual(level(first.mark,percent),level(second.mark,percent),accuracy: 5)
        }
    }

    @MainActor func testDefaultExpandedTags() {
        let app = launch()
        openTab("我的", in: app)
        hit("preferences-browsing", in: app)
        let toggleTags = app.switches["browse-detail-tags"].firstMatch
        require(toggleTags, key: "value", equals: "0")
        if !toggleTags.isHittable { app.swipeUp() }
        toggle("browse-detail-tags", in: app)
        app.terminate()
        let restarted = launch(reset: false)
        openTab("发现", in: restarted)
        hit("book-sample-1", in: restarted)
        XCTAssertTrue(element("detail-tag-401", in: restarted).waitForExistence(timeout: 6))
        hit("detail-tags", in: restarted)
        XCTAssertTrue(element("detail-tag-401", in: restarted).waitForNonExistence(timeout: 5))
    }

    @MainActor func testClassifiedTagsAndLater() {
        let app = launch()
        require(element("book-sample-1", in: app), key: "value", equals: "无字")
        hit("book-sample-1", in: app)
        hit("detail-more", in: app)
        hit("detail-later", in: app)
        require(element("detail-tag-165194", in: app), key: "label", equals: "语言，无字")
        hit("detail-tags", in: app)
        for (tag, name, included, excluded) in [(101, "椿工作室", 7, 2), (401, "星图社", 4, 2),
                                                (302, "画集", 2, 0), (201, "科幻", 7, 2)] {
            hit("detail-tag-\(tag)", in: app)
            XCTAssertTrue(app.navigationBars[name].firstMatch.waitForExistence(timeout: 6))
            XCTAssertTrue(element("book-sample-\(included)", in: app).waitForExistence(timeout: 6))
            XCTAssertFalse(element("book-sample-\(excluded)", in: app).exists)
            if tag == 401 { capture("组别作品") }
            app.navigationBars[name].buttons.firstMatch.tap()
            XCTAssertTrue(element("detail-more", in: app).waitForExistence(timeout: 5))
        }
        openTab("书架", in: app)
        app.buttons["待读"].firstMatch.tap()
        XCTAssertTrue(element("book-sample-1", in: app).waitForExistence(timeout: 5))
    }

    @MainActor func testTapZonesSwipeAndImmersion() {
        let app = launch()
        hit("resume-sample-0", in: app)
        let label = element("reader-page", in: app)
        require(label, key: "value", equals: "2 / 4")
        let center = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        center.tap()
        XCTAssertTrue(label.waitForNonExistence(timeout: 5))
        capture("沉浸阅读")
        center.tap()
        XCTAssertTrue(label.waitForExistence(timeout: 5))
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.86, dy: 0.5)).tap()
        require(label, key: "value", equals: "3 / 4")
        app.swipeRight()
        require(label, key: "value", equals: "2 / 4")
        hit("reader-settings", in: app)
        XCTAssertTrue(app.buttons["完成"].firstMatch.waitForExistence(timeout: 5))
        capture("阅读设置")
        hit("reader-layout", in: app)
        let continuous = app.buttons["条漫"].firstMatch
        XCTAssertTrue(continuous.waitForExistence(timeout: 4))
        continuous.tap()
        app.buttons["完成"].firstMatch.tap()
        let strip = element("reader-strip", in: app)
        XCTAssertTrue(strip.waitForExistence(timeout: 6))
        require(label, key: "value", equals: "2 / 4")
        let pageTwo = element("reader-image-2", in: app)
        XCTAssertTrue(pageTwo.waitForExistence(timeout: 5))
        let originalY = pageTwo.frame.minY
        capture("条漫")
        pageTwo.press(forDuration: 1.1)
        let makeCover = app.buttons["设为封面"].firstMatch
        XCTAssertTrue(makeCover.waitForExistence(timeout: 5))
        makeCover.tap()
        require(label, key: "value", equals: "2 / 4")
        app.swipeUp()
        // On the 11-inch Air a single flick can move a tall page without
        // crossing the reading position. Verify actual movement first.
        if label.value as? String == "2 / 4" {
            XCTAssertLessThan(pageTwo.frame.minY, originalY - 50)
            app.swipeUp()
            if label.value as? String == "2 / 4" { app.swipeUp() }
        }
        let moved = XCTNSPredicateExpectation(predicate: NSPredicate(format: "value IN %@", ["3 / 4", "4 / 4"]),
                                              object: label)
        XCTAssertEqual(XCTWaiter.wait(for: [moved], timeout: 5), .completed)
        capture("条漫 · 滚动后")
        hit("reader-close", in: app)
    }

    @MainActor func testExploreLess() {
        let app = launch()
        openTab("探索", in: app)
        hit("explore-skip", in: app)
        require(element("less-title", in: app), key: "label", equals: "街角的夏天")
        hit("less-cancel", in: app)
        require(element("explore-position", in: app), key: "label", equals: "1 / 6")
        hit("explore-skip", in: app)
        XCTAssertTrue(app.buttons["仅此作品"].firstMatch.waitForExistence(timeout: 6))
        XCTAssertTrue(app.buttons["仅此作品"].firstMatch.isSelected)
        capture("探索 · 少看")
        app.buttons["指定标签"].firstMatch.tap()
        XCTAssertFalse(element("less-apply", in: app).isEnabled)
        toggle("less-tag-105", in: app)
        XCTAssertTrue(element("less-apply", in: app).isEnabled)
        capture("探索 · 少看作者")
        hit("less-apply", in: app)
        require(element("explore-position", in: app), key: "label", equals: "2 / 6")
        app.buttons["上一本"].firstMatch.tap()
        require(element("explore-skip", in: app), key: "label", equals: "已少看")
        app.terminate()
        let resumed = launch(reset: false)
        require(element("explore-skip", in: resumed), key: "label", equals: "已少看")
        hit("explore-more", in: resumed)
        hit("explore-preferences", in: resumed)
        hit("recommendation-history", in: resumed)
        require(element("less-history-sample-11", in: resumed), key: "label", equals: "墨川")
        capture("探索 · 少看记录")
        hit("feedback-undo-sample-11", in: resumed)
        XCTAssertTrue(element("less-history-sample-11", in: resumed).waitForNonExistence(timeout: 5))
        back("偏好与屏蔽记录", in: resumed)
        resumed.buttons["完成"].firstMatch.tap()
        require(element("explore-skip", in: resumed), key: "label", equals: "少看")
        hit("explore-skip", in: resumed)
        hit("less-apply", in: resumed)
        require(element("explore-position", in: resumed), key: "label", equals: "2 / 6")
        resumed.buttons["上一本"].firstMatch.tap()
        hit("explore-skip", in: resumed)
        hit("less-undo", in: resumed)
        require(element("explore-skip", in: resumed), key: "label", equals: "少看")
    }

    @MainActor func testExploreAuthorNavigation() {
        let app = launch()
        openTab("探索", in: app)
        if app.frame.width > 680 {
            let cover = element("explore-cover", in: app)
            let position = element("explore-position", in: app)
            let first = element("explore-tag-105", in: app)
            let second = element("explore-tag-104", in: app)
            require(cover, key: "label", equals: "街角的夏天")
            XCTAssertTrue(first.isHittable)
            let initial = first.frame
            print("NH_TAG_HIT first",initial)
            XCTAssertGreaterThanOrEqual(initial.width,44)
            XCTAssertGreaterThanOrEqual(initial.height,44)
            XCTAssertLessThanOrEqual(initial.maxY,element("explore-later",in:app).frame.minY+1)
            cover.swipeLeft()
            require(cover, key: "label", equals: "浮光")
            XCTAssertTrue(second.isHittable)
            XCTAssertFalse(first.exists)
            let tag = element("explore-tag-302", in: app)
            XCTAssertTrue(tag.isHittable)
            for link in [second,tag] {
                XCTAssertGreaterThanOrEqual(link.frame.width,44)
                XCTAssertGreaterThanOrEqual(link.frame.height,44)
                XCTAssertEqual(link.frame.midY, initial.midY,accuracy:1)
            }
            tag.swipeLeft()
            require(position, key: "label", equals: "2 / 6")
            cover.swipeRight()
            require(cover, key: "label", equals: "街角的夏天")
            XCTAssertTrue(first.isHittable)
            XCTAssertFalse(second.exists)
            cover.swipeLeft()
            require(cover, key: "label", equals: "浮光")
            XCTAssertTrue(second.isHittable)
            second.tap()
            XCTAssertTrue(app.navigationBars["森田"].waitForExistence(timeout: 6))
            XCTAssertTrue(element("book-sample-10", in: app).waitForExistence(timeout: 6))
            back("森田", in: app)
            require(position, key: "label", equals: "2 / 6")
            cover.swipeRight()
            require(position, key: "label", equals: "1 / 6")
        }
        hit("explore-cover", in: app)
        hit("detail-tag-105", in: app)
        XCTAssertTrue(app.navigationBars["墨川"].waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-sample-5", in: app).waitForExistence(timeout: 6))
        back("墨川", in: app)
        XCTAssertTrue(element("read-book", in: app).waitForExistence(timeout: 5))
    }

    @MainActor func testLongExploreTagStrip() {
        let app = launch(arguments: ["-TestLongExploreTags"])
        openTab("探索", in:app)
        let cover = element("explore-cover",in:app)
        let position = element("explore-position",in:app)
        let read = element("explore-read",in:app)
        let pad = app.frame.width > 680
        require(cover,key:"label",equals:"街角的夏天")
        XCTAssertTrue(read.isHittable)
        let button = read.frame
        let author = element("explore-tag-105",in:app)
        let next = element("explore-tag-104",in:app)
        let last = element("explore-tag-311140",in:app)
        if pad {
            XCTAssertTrue(author.isHittable)
            let start = app.coordinate(withNormalizedOffset:CGVector(dx:0.75,dy:author.frame.midY/app.frame.height))
            let end = app.coordinate(withNormalizedOffset:CGVector(dx:0.25,dy:author.frame.midY/app.frame.height))
            for _ in 0..<12 {
                if last.isHittable { break }
                start.press(forDuration:0.06,thenDragTo:end,withVelocity:.fast,thenHoldForDuration:0)
            }
            XCTAssertTrue(last.wait(for:\.isHittable,toEqual:true,timeout:6))
            XCTAssertGreaterThanOrEqual(last.frame.height,44)
            XCTAssertFalse(author.isHittable)
            require(position,key:"label",equals:"1 / 6")
            XCTAssertEqual(button,read.frame)
            capture("探索 · 长标签末尾")
            last.tap()
            XCTAssertTrue(app.navigationBars["分组-11-40"].firstMatch.waitForExistence(timeout:6))
            XCTAssertTrue(element("book-sample-11",in:app).waitForExistence(timeout:6))
            back("分组-11-40",in:app)
            require(cover,key:"label",equals:"街角的夏天")
        } else {
            XCTAssertFalse(author.isHittable)
        }
        cover.swipeLeft()
        require(position,key:"label",equals:"2 / 6")
        require(cover,key:"label",equals:"浮光")
        XCTAssertEqual(button,read.frame)
        if pad {
            XCTAssertTrue(next.isHittable)
            XCTAssertFalse(last.exists)
        }
        cover.swipeRight()
        require(cover,key:"label",equals:"街角的夏天")
        require(position,key:"label",equals:"1 / 6")
        XCTAssertEqual(button,read.frame)
        if pad {
            XCTAssertTrue(author.isHittable)
            // This point lies outside the old 33pt chip. A horizontal
            // swipe must scroll, but a tap in its extra padding must open it.
            XCTAssertGreaterThanOrEqual(author.frame.height,44)
            author.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.08)).tap()
            XCTAssertTrue(app.navigationBars["墨川"].waitForExistence(timeout:6))
            back("墨川",in:app)
            require(position,key:"label",equals:"1 / 6")
            require(cover,key:"label",equals:"街角的夏天")
            XCTAssertEqual(button,read.frame)
        }
    }

    @MainActor func testExploreWithLargerText() {
        let app = launch(arguments: ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityM"])
        openTab("探索", in: app)
        let read = element("explore-read", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 8))
        XCTAssertTrue(read.isHittable)
        let frame = read.frame
        let posterY = cover.frame.minY
        cover.swipeLeft()
        require(element("explore-position", in: app), key: "label", equals: "2 / 6")
        XCTAssertEqual(read.frame, frame)
        XCTAssertEqual(cover.frame.minY, posterY, accuracy: 1)
        let less = element("explore-skip", in: app)
        if !less.isHittable { cover.swipeUp() }
        XCTAssertTrue(less.isHittable)
        XCTAssertEqual(read.frame, frame)
        capture("探索 · 大字")

        // On the phone the same type size needs a vertical scroll in
        // landscape. The horizontal gesture must not trap the feedback row.
        if app.frame.width < 600 {
            let device = XCUIDevice.shared
            defer { device.orientation = .portrait }
            device.orientation = .landscapeLeft
            XCTAssertGreaterThan(app.frame.width, app.frame.height)
            XCTAssertTrue(read.wait(for: \.isHittable, toEqual: true, timeout: 5))
            let landscape = read.frame
            let before = less.frame.minY
            cover.swipeUp()
            XCTAssertTrue(less.wait(for: \.isHittable, toEqual: true, timeout: 5))
            XCTAssertLessThan(less.frame.minY, before)
            XCTAssertEqual(read.frame, landscape)
            XCTAssertFalse(element("read-book", in: app).exists)
            require(element("explore-position", in: app), key: "label", equals: "2 / 6")
        }
    }

    @MainActor func testExploreVerticalReadBar() {
        let app = launch()
        openTab("探索", in: app)
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        let read = element("explore-read", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 8))
        for orientation in [UIDeviceOrientation.portrait, .landscapeLeft] {
            device.orientation = orientation
            // Wait for the system rotation transform to settle before sampling.
            let deadline = Date().addingTimeInterval(8)
            while Date() < deadline {
                let bounds = app.frame
                let button = read.frame
                if (bounds.width > bounds.height) == (orientation == .landscapeLeft),
                   (44...64).contains(button.height), button.minY > bounds.midY { break }
                RunLoop.current.run(until: Date().addingTimeInterval(0.1))
            }
            XCTAssertGreaterThanOrEqual(read.frame.height, 44)
            XCTAssertLessThanOrEqual(read.frame.height, 64)
            XCTAssertGreaterThanOrEqual(read.frame.width, 96)
            XCTAssertTrue(read.isHittable)
            let less = element("explore-skip", in: app)
            XCTAssertTrue(less.isHittable)
            XCTAssertGreaterThanOrEqual(less.frame.height, 44)
            XCTAssertLessThanOrEqual(less.frame.maxY, read.frame.minY + 1)
            XCTAssertLessThan(read.frame.minY - less.frame.maxY, 24)
            capture(orientation == .portrait ? "探索 · 操作区" : "探索 · 横屏操作区")
            let frame = read.frame
            let poster = cover.frame
            let still = read.screenshot().pngRepresentation
            // Start and finish within the very same NavigationLink. This used
            // to activate the cover on release when there was no scroll view.
            let center = cover.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.50))
            for direction in [-1.0, 1.0] {
                center.press(forDuration: 0.05, thenDragTo: center.withOffset(CGVector(dx: 5, dy: direction * 52)))
                XCTAssertTrue(read.isHittable)
                XCTAssertFalse(element("read-book", in: app).exists)
                XCTAssertEqual(poster, cover.frame)
                XCTAssertEqual(frame, read.frame)
            }
            for _ in 0..<2 {
                cover.swipeUp()
                XCTAssertTrue(read.isHittable)
                XCTAssertEqual(frame, read.frame)
                XCTAssertEqual(poster, cover.frame)
                XCTAssertTrue(still == read.screenshot().pngRepresentation)
                app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35)).press(
                    forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.76)))
                XCTAssertTrue(read.isHittable)
                XCTAssertEqual(frame, read.frame)
                XCTAssertTrue(still == read.screenshot().pngRepresentation)
            }
            require(element("explore-position", in: app), key: "label", equals: "1 / 6")
            cover.swipeLeft()
            require(element("explore-position", in: app), key: "label", equals: "2 / 6")
            XCTAssertEqual(poster, cover.frame)
            XCTAssertEqual(frame, read.frame)
            cover.swipeRight()
            require(element("explore-position", in: app), key: "label", equals: "1 / 6")
            XCTAssertEqual(poster, cover.frame)
            XCTAssertEqual(frame, read.frame)
        }
        read.tap()
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
    }

    @MainActor func testExploreWhitespaceSwipe() {
        let app = launch()
        openTab("探索", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 7))
        let read = element("explore-read", in: app)
        XCTAssertTrue(read.isHittable)
        let initialFrame = read.frame
        let center = app.coordinate(withNormalizedOffset: CGVector(dx: 0, dy: 0))
        let y = cover.frame.midY - app.frame.minY
        let left = center.withOffset(CGVector(dx: 42, dy: y))
        let right = center.withOffset(CGVector(dx: app.frame.width - 42, dy: y))
        XCTAssertLessThan(42 + app.frame.minX, cover.frame.minX)
        XCTAssertGreaterThan(app.frame.maxX - 42, cover.frame.maxX)
        right.press(forDuration: 0.05, thenDragTo: left)
        require(element("explore-position", in: app), key: "label", equals: "2 / 6")
        XCTAssertEqual(read.frame, initialFrame)
        left.press(forDuration: 0.05, thenDragTo: right)
        require(element("explore-position", in: app), key: "label", equals: "1 / 6")
        XCTAssertEqual(read.frame, initialFrame)
        let still = read.screenshot().pngRepresentation
        for _ in 0..<3 {
            XCTAssertTrue(read.screenshot().pngRepresentation == still, "阅读按钮静止时画面应保持一致")
        }
        read.tap()
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
    }

    // The cover and the title/action stack share a vertical centre.
    // On a short display compare the space above and below the controls
    // inside the actual navigation bars. The cover itself is decorative.
    @MainActor private func checkShortDetail(_ app: XCUIApplication,
                                            file: StaticString = #filePath, line: UInt = #line) {
        let title = element("detail-title", in: app)
        let button = element("read-book", in: app)
        let top = app.navigationBars.firstMatch
        let tabs = app.tabBars.firstMatch
        for view in [top,tabs,title,button] {
            XCTAssertTrue(view.waitForExistence(timeout: 6), file: file, line: line)
        }
        XCTAssertTrue(button.isHittable, file: file, line: line)
        let above = title.frame.minY - top.frame.maxY
        let below = tabs.frame.minY - button.frame.maxY
        print("NH_DETAIL_WIDE",app.frame,top.frame,title.frame,button.frame,tabs.frame,above,below)
        XCTAssertGreaterThanOrEqual(above, 0, file: file, line: line)
        XCTAssertGreaterThanOrEqual(below, 0, file: file, line: line)
        // Allow for the 16 pt upper inset and the system glass around controls.
        XCTAssertEqual(above, below, accuracy: 32, file: file, line: line)
    }

    @MainActor private func revealShortTags(_ app: XCUIApplication, artist: Int,
                                            file: StaticString = #filePath, line: UInt = #line) {
        // Reveal the first row with a controlled drag. Both chips must
        // clear the glass and be independently reachable.
        let author = element("detail-tag-\(artist)", in: app)
        let language = element("detail-tag-165194", in: app)
        let bars = app.tabBars.firstMatch
        let top = app.navigationBars.firstMatch
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.74, dy: 0.74))
        let end = app.coordinate(withNormalizedOffset: CGVector(dx: 0.74, dy: 0.35))
        start.press(forDuration: 0.06, thenDragTo: end, withVelocity: .slow, thenHoldForDuration: 0.4)
        for tag in [author, language] {
            XCTAssertTrue(tag.wait(for: \.isHittable, toEqual: true, timeout: 6), file: file, line: line)
            XCTAssertGreaterThanOrEqual(tag.frame.minY, top.frame.maxY, file: file, line: line)
            XCTAssertLessThanOrEqual(tag.frame.maxY, bars.frame.minY, file: file, line: line)
        }
        print("NH_DETAIL_INFO", author.frame, language.frame, bars.frame)
    }

    @MainActor func testLandscapeDetailAndReturn() {
        let app = launch(dark: true)
        let phone = app.frame.width < 680
        openTab("探索", in: app)
        let cover = element("explore-cover", in: app)
        require(cover, key: "label", equals: "街角的夏天")
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        device.orientation = .landscapeLeft
        hit("explore-cover", in: app)
        require(element("detail-title", in: app), key: "label", equals: "街角的夏天")
        XCTAssertTrue(element("read-book", in: app).isHittable)
        capture("横屏 · 深色详情")
        if phone {
            checkShortDetail(app)
            revealShortTags(app, artist: 105)
        }
        let author = element("detail-tag-105", in: app)
        XCTAssertTrue(author.wait(for: \.isHittable, toEqual: true, timeout: 6))
        let origin = author.frame
        author.tap()
        XCTAssertTrue(app.navigationBars["墨川"].waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-sample-5", in: app).waitForExistence(timeout: 6))
        back("墨川", in: app)
        XCTAssertTrue(author.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertEqual(author.frame.midY, origin.midY, accuracy: 3)
        XCTAssertEqual(author.frame.midX, origin.midX, accuracy: 3)
        XCTAssertFalse(element("reader-page", in: app).exists)
        capture("横屏 · 作者返回")
        if !phone {
            // Check the left link separately. With both panes open this
            // was indistinguishable from the detail's link in the UI tree.
            let chip = element("explore-tag-105", in: app)
            XCTAssertTrue(chip.wait(for: \.isHittable, toEqual: true, timeout: 6))
            let previous = chip.frame
            XCTAssertLessThan(previous.maxX, origin.minX)
            XCTAssertGreaterThanOrEqual(previous.height, 44)
            chip.tap()
            let bar = app.navigationBars["墨川"].firstMatch
            XCTAssertTrue(bar.waitForExistence(timeout: 6))
            XCTAssertGreaterThan(bar.frame.minX, previous.maxX)
            XCTAssertTrue(element("book-sample-5", in: app).waitForExistence(timeout: 6))
            XCTAssertTrue(chip.isHittable)
            back("墨川", in: app)
            XCTAssertTrue(author.wait(for: \.isHittable, toEqual: true, timeout: 6))
            XCTAssertEqual(author.frame.midX, origin.midX, accuracy: 3)
            XCTAssertEqual(author.frame.midY, origin.midY, accuracy: 3)
            XCTAssertEqual(chip.frame.midX, previous.midX, accuracy: 3)
            XCTAssertEqual(chip.frame.midY, previous.midY, accuracy: 3)
            require(element("explore-position", in: app), key: "label", equals: "1 / 6")
            XCTAssertFalse(element("reader-page", in: app).exists)
            print("NH_TWO_TAGS", previous, chip.frame, origin, author.frame)
        }
    }

    @MainActor func testExploreSwipeAndPreview() {
        let app = launch()
        let phone = app.frame.width < 680
        openTab("探索", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 7))
        cover.swipeLeft()
        XCTAssertTrue(element("heart-sample-10", in: app).waitForExistence(timeout: 6))
        cover.swipeRight()
        XCTAssertTrue(element("heart-sample-11", in: app).waitForExistence(timeout: 6))
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        device.orientation = .landscapeLeft
        XCTAssertTrue(cover.waitForExistence(timeout: 6))
        XCTAssertTrue(element("explore-later", in: app).isHittable)
        capture("探索 · 横屏")
        hit("explore-later", in: app)
        require(element("explore-later", in: app), key: "label", equals: "已加入")
        hit("explore-like", in: app)
        require(element("explore-like", in: app), key: "label", equals: "撤销多看")
        XCTAssertTrue(element("heart-sample-11", in: app).exists)
        cover.swipeLeft()
        XCTAssertTrue(element("heart-sample-10", in: app).waitForExistence(timeout: 6))
        require(cover, key: "label", equals: "浮光")
        cover.press(forDuration: 1.1)
        let details = app.buttons["查看详情"].firstMatch
        XCTAssertTrue(details.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertFalse(element("reader-page", in: app).exists)
        capture("探索 · 横屏长按")
        details.tap()
        XCTAssertTrue(element("download-sample-10", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(details.waitForNonExistence(timeout: 6))
        XCTAssertFalse(element("reader-page", in: app).exists)
        capture("探索 · 长按后详情")
        if phone {
            checkShortDetail(app)
            revealShortTags(app, artist: 104)
            capture("探索 · 手机横屏信息")
        }
        device.orientation = .portrait
        XCTAssertLessThan(app.frame.width, app.frame.height)
        openTab("书架", in: app)
        app.buttons["待读"].firstMatch.tap()
        XCTAssertTrue(element("book-sample-11", in: app).waitForExistence(timeout: 5))
    }

    @MainActor func testExplorationAndFavoriteStayInSync() {
        let app = launch(dark: true)
        XCTAssertTrue(element("continue-sample-0", in: app).waitForExistence(timeout: 8))
        capture("发现 · 深色")
        openTab("探索", in: app)
        let first = element("heart-sample-11", in: app)
        XCTAssertTrue(first.waitForExistence(timeout: 6))
        first.tap()
        require(first, key: "label", equals: "取消收藏")
        capture("探索")
        app.buttons["下一本"].firstMatch.tap()
        XCTAssertTrue(first.waitForNonExistence(timeout: 6))
        app.buttons["上一本"].firstMatch.tap()
        require(first, key: "label", equals: "取消收藏")
        openTab("书架", in: app)
        app.buttons["收藏"].firstMatch.tap()
        XCTAssertTrue(element("book-sample-11", in: app).waitForExistence(timeout: 5))
        capture("书架 · 收藏")
        let filter = app.searchFields.firstMatch
        XCTAssertTrue(filter.waitForExistence(timeout: 4))
        filter.tap()
        filter.typeText("zzzz")
        XCTAssertTrue(element("book-sample-11", in: app).waitForNonExistence(timeout: 4))
    }

    @MainActor func testFavoritesStayPutDuringSync() throws {
        let app = launch(arguments: ["-TestFavoriteScroll"])
        let loading = element("shelf-syncing", in: app)
        XCTAssertTrue(loading.waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-site-90", in: app).waitForExistence(timeout: 5))
        require(element("shelf-count", in: app), key: "label", equals: "90 本")
        app.swipeUp(velocity: .slow)
        let cards = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'book-site-'"))
        let middle = app.frame.height / 2
        let item = try XCTUnwrap(cards.allElementsBoundByIndex.first { element in
            let frame = element.frame
            return frame.maxY > middle && frame.minY < middle + 70
        })
        let key = item.identifier
        XCTAssertNotEqual(key, "book-site-90")
        let fixed = element(key, in: app)
        let old = fixed.frame
        XCTAssertTrue(loading.exists, "must sample the screen before the new pages arrive")
        XCTAssertTrue(loading.waitForNonExistence(timeout: 24))
        XCTAssertTrue(fixed.isHittable)
        let after = fixed.frame
        print("Favorite scroll 90→105 \(key) \(old.origin) → \(after.origin)")
        XCTAssertEqual(after.minX, old.minX, accuracy: 1)
        XCTAssertEqual(after.minY, old.minY, accuracy: 1)
        app.swipeDown(velocity: .fast)
        require(element("shelf-count", in: app), key: "label", equals: "105 本")
        XCTAssertTrue(element("book-site-105", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-site-105", in: app).isHittable)
        hit("shelf-sort", in: app)
        app.buttons["标题"].firstMatch.tap()
        hit("shelf-sort", in: app)
        app.buttons["最近"].firstMatch.tap()
        XCTAssertEqual(cards.firstMatch.identifier, "book-site-105")
        openTab("发现", in: app)
        openTab("书架", in: app)
        XCTAssertTrue(element("book-site-105", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-site-105", in: app).isHittable)
    }

    @MainActor func testFavoriteQueuesAndReview() {
        let app = launch()
        openTab("探索", in: app)
        let position = element("explore-position", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 6))
        hit("explore-source", in: app)
        XCTAssertTrue(element("explore-mode-favorites", in: app).waitForExistence(timeout: 4))
        capture("探索 · 来源")
        hit("explore-mode-favorites", in: app)
        require(position, key: "label", equals: "1 / 6")
        var seen = Set<String>()
        for index in 1...6 {
            require(position, key: "label", equals: "\(index) / 6")
            XCTAssertTrue(seen.insert(cover.label).inserted)
            app.buttons["下一本"].firstMatch.tap()
        }
        require(position, key: "label", equals: "1 / 3")
        XCTAssertFalse(seen.contains(cover.label))
        capture("探索 · 收藏接续")
        let next = cover.label
        hit("explore-more", in: app)
        hit("explore-previous", in: app)
        require(position, key: "label", equals: "6 / 6")
        XCTAssertTrue(seen.contains(cover.label))
        app.buttons["下一本"].firstMatch.tap()
        require(position, key: "label", equals: "1 / 3")
        XCTAssertEqual(cover.label, next)
        for _ in 0..<3 { app.buttons["下一本"].firstMatch.tap() }
        XCTAssertTrue(element("explore-retry", in: app).waitForExistence(timeout: 6))
        require(position, key: "label", equals: "3 / 3")
        XCTAssertFalse(seen.contains(cover.label))
    }

    @MainActor func testSelectSeedAndPersonalize() {
        let app = launch()
        hit("book-sample-1", in: app)
        hit("detail-more", in: app)
        XCTAssertTrue(element("detail-similar", in: app).waitForExistence(timeout: 4))
        capture("作品详情 · 更多")
        hit("detail-similar", in: app)
        let seed = element("explore-seed", in: app)
        require(seed, key: "label", equals: "更换起点，赤色轨道")
        XCTAssertTrue(element("heart-sample-7", in: app).waitForExistence(timeout: 5))
        capture("探索 · 相似作品")
        hit("explore-seed", in: app)
        XCTAssertTrue(element("seed-sample-0", in: app).waitForExistence(timeout: 6))
        capture("探索 · 选择作品")
        hit("seed-sample-0", in: app)
        require(seed, key: "label", equals: "更换起点，潮汐来信")
        XCTAssertTrue(element("heart-sample-6", in: app).waitForExistence(timeout: 6))
        hit("explore-like", in: app)
        require(element("explore-like", in: app), key: "label", equals: "撤销多看")
        hit("explore-more", in: app)
        hit("explore-preferences", in: app)
        XCTAssertTrue(element("recommendation-size", in: app).waitForExistence(timeout: 6))
        capture("探索 · 推荐设置")
        hit("recommendation-history", in: app)
        XCTAssertTrue(app.buttons["撤销"].firstMatch.waitForExistence(timeout: 6))
        app.buttons["撤销"].firstMatch.tap()
        XCTAssertTrue(app.buttons["撤销"].firstMatch.waitForNonExistence(timeout: 5))
        back("偏好与屏蔽记录", in: app)
        app.buttons["完成"].firstMatch.tap()
        require(element("explore-like", in: app), key: "label", equals: "多看这类")
        hit("explore-pick", in: app)
        let search = app.searchFields.firstMatch
        XCTAssertTrue(search.waitForExistence(timeout: 5))
        search.tap()
        search.typeText("5\n")
        hit("seed-sample-4", in: app)
        require(seed, key: "label", equals: "更换起点，柠檬与猫")
        XCTAssertTrue(element("heart-sample-10", in: app).waitForExistence(timeout: 6))
    }

    @MainActor func testShelfSectionSwipes() {
        let app = launch()
        openTab("书架", in: app)
        let control = app.segmentedControls["shelf-sections"].firstMatch
        XCTAssertTrue(control.waitForExistence(timeout: 6))
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.80, dy: 0.52))
        let end = app.coordinate(withNormalizedOffset: CGVector(dx: 0.22, dy: 0.52))
        for name in ["收藏", "待读", "本机", "书签", "历史"] {
            start.press(forDuration: 0.06, thenDragTo: end)
            XCTAssertTrue(control.buttons[name].firstMatch.wait(for: \.isSelected, toEqual: true, timeout: 5), name)
        }
        end.press(forDuration: 0.06, thenDragTo: start)
        XCTAssertTrue(control.buttons["书签"].firstMatch.isSelected)
        control.buttons["收藏"].firstMatch.tap()
        XCTAssertTrue(element("book-sample-5", in: app).waitForExistence(timeout: 5))
        hit("select-books", in: app)
        hit("select-sample-5", in: app)
        start.press(forDuration: 0.06, thenDragTo: end)
        XCTAssertTrue(control.buttons["收藏"].firstMatch.isSelected)
        XCTAssertTrue(element("batch-later", in: app).isEnabled)
    }

    @MainActor func testBatchSelectionAndStats() {
        let app = launch()
        openTab("我的", in: app)
        hit("preferences-statistics", in: app)
        XCTAssertTrue(app.navigationBars["阅读统计"].firstMatch.waitForExistence(timeout: 6))
        capture("阅读统计")
        back("阅读统计", in: app)
        hit("shortcut-收藏", in: app)
        hit("select-books", in: app)
        hit("select-sample-5", in: app)
        hit("select-sample-3", in: app)
        XCTAssertTrue(element("batch-later", in: app).isEnabled)
        for id in ["batch-later", "batch-download", "batch-reading"] {
            XCTAssertTrue(element(id, in: app).isHittable, id)
        }
        capture("书架 · 批量选择")
        hit("batch-later", in: app)
        XCTAssertTrue(element("select-books", in: app).waitForExistence(timeout: 6))
        openTab("我的", in: app)
        require(element("shortcut-待读", in: app), key: "value", equals: "2 本")
        hit("shortcut-待读", in: app)
        XCTAssertTrue(element("book-sample-5", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-sample-3", in: app).exists)
        hit("select-books", in: app)
        app.buttons["全选"].firstMatch.tap()
        hit("batch-later", in: app)
        XCTAssertTrue(element("book-sample-5", in: app).waitForNonExistence(timeout: 6))
        openTab("我的", in: app)
        require(element("shortcut-待读", in: app), key: "value", equals: "0 本")
    }

    @MainActor func testAutomaticTranslationPreferences() {
        let app = launch()
        hit("resume-sample-0", in: app)
        hit("reader-actions", in: app)
        let translate = app.buttons["翻译与嵌字"].firstMatch
        XCTAssertTrue(translate.waitForExistence(timeout: 6))
        translate.tap()
        let enabled = app.switches["translate-auto"].firstMatch
        require(enabled, key: "value", equals: "0")
        toggle("translate-auto", in: app)
        XCTAssertTrue(element("translate-target", in: app).exists)
        require(app.switches["translate-lettering"].firstMatch, key: "value", equals: "1")
        hit("translate-source", in: app)
        app.buttons["日语"].firstMatch.tap()
        capture("阅读 · 翻译设置")
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(element("reader-translation", in: app).waitForExistence(timeout: 8))
        app.swipeLeft()
        require(element("reader-page", in: app), key: "value", equals: "3 / 4")
        hit("reader-translation", in: app)
        XCTAssertTrue(app.navigationBars["翻译与嵌字"].firstMatch.waitForExistence(timeout: 6))
        require(app.switches["translate-lettering"].firstMatch, key: "value", equals: "1")
        capture("阅读 · 本页翻译")
        toggle("translate-lettering", in: app)
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(enabled.waitForNonExistence(timeout: 6))
        hit("reader-close", in: app)
        hit("resume-sample-0", in: app)
        hit("reader-translation", in: app)
        require(enabled, key: "value", equals: "1")
        require(app.switches["translate-lettering"].firstMatch, key: "value", equals: "0")
        toggle("translate-auto", in: app)
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(element("reader-translation", in: app).waitForNonExistence(timeout: 6))
        hit("reader-close", in: app)
    }

    @MainActor func testReadingTextFromPressedPage() {
        let app = launch()
        hit("resume-sample-0", in: app)
        let image = element("reader-image-2", in: app)
        XCTAssertTrue(image.waitForExistence(timeout: 8))
        image.press(forDuration: 1.1)
        app.buttons["提取文字"].firstMatch.tap()
        let title = app.navigationBars["第 2 页 · 提取文字"].firstMatch
        XCTAssertTrue(title.waitForExistence(timeout: 6))
        capture("提取文字")
        hit("close-text", in: app)
        XCTAssertTrue(title.waitForNonExistence(timeout: 6))
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
        hit("reader-close", in: app)
    }

    @MainActor func testTagDirectoryAndBrowse() {
        let app = launch()
        hit("search", in: app)
        XCTAssertTrue(app.searchFields.firstMatch.waitForExistence(timeout: 6))
        hit("browse-tags", in: app)
        XCTAssertTrue(element("directory-tag-201", in: app).waitForExistence(timeout: 8))
        capture("标签目录")
        app.buttons["组别"].firstMatch.tap()
        hit("directory-tag-401", in: app)
        XCTAssertTrue(app.navigationBars["星图社"].firstMatch.waitForExistence(timeout: 5))
        hit("book-sample-1", in: app)
        hit("detail-tags", in: app)
        XCTAssertTrue(element("detail-tag-401", in: app).waitForExistence(timeout: 5))
    }

    @MainActor func testDeferredNumberLookup() {
        let app = launch(arguments: ["-TestDelayedNumberLookup"])
        hit("search", in: app)
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 6))
        field.tap()
        field.typeText("1\n")
        let title = element("detail-title", in: app)
        XCTAssertTrue(element("read-book", in: app).wait(for: \.isHittable, toEqual: true, timeout: 8))
        require(title, key: "label", equals: "潮汐来信")
        XCTAssertFalse(element("reader-page", in: app).exists)
        app.terminate()

        let second = launch(arguments: ["-TestDelayedNumberLookup"])
        hit("search", in: second)
        let search = second.searchFields.firstMatch
        XCTAssertTrue(search.wait(for: \.isHittable, toEqual: true, timeout: 6))
        search.tap()
        search.typeText("2\n")
        let loading = second.activityIndicators.firstMatch
        XCTAssertTrue(loading.waitForExistence(timeout: 3))
        search.tap()
        let clear = search.buttons["清除文本"].firstMatch
        XCTAssertTrue(clear.wait(for: \.isHittable, toEqual: true, timeout: 3))
        clear.tap()
        XCTAssertTrue(loading.waitForNonExistence(timeout: 3))
        // Clearing a native search field can dismiss editing on iPad.
        search.tap()
        search.typeText("3\n")
        let opened = element("detail-title", in: second)
        require(opened, key: "label", equals: "林间回响")
        // Stay until the superseded response would have arrived.
        let stale = second.staticTexts.matching(NSPredicate(format: "identifier == %@ AND label == %@", "detail-title", "赤色轨道")).firstMatch
        XCTAssertFalse(stale.waitForExistence(timeout: 9.5))
        XCTAssertEqual(opened.label, "林间回响")
        XCTAssertTrue(element("read-book", in: second).isHittable)
        XCTAssertFalse(element("reader-page", in: second).exists)
    }

    @MainActor func testSearchLinkAndHistory() {
        let app = launch()
        hit("search", in: app)
        let field = app.searchFields.firstMatch
        func enter(_ term: String) {
            XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 5))
            field.tap()
            field.typeText(term + "\n")
        }
        func clear() {
            field.tap()
            let clear = field.buttons["清除文本"].firstMatch
            XCTAssertTrue(clear.wait(for: \.isHittable, toEqual: true, timeout: 5))
            clear.tap()
            XCTAssertTrue(element("browse-tags", in: app).wait(for: \.isHittable, toEqual: true, timeout: 5))
        }
        let title = "潮汐来信"
        let result = element("book-sample-0", in: app)
        enter(title)
        XCTAssertTrue(result.wait(for: \.isHittable, toEqual: true, timeout: 8))
        XCTAssertFalse(element("book-sample-1", in: app).exists)
        XCTAssertFalse(element("detail-title", in: app).exists)
        clear()
        let phrase = app.buttons[title].firstMatch
        XCTAssertTrue(phrase.wait(for: \.isHittable, toEqual: true, timeout: 5))
        phrase.tap()
        XCTAssertTrue(result.wait(for: \.isHittable, toEqual: true, timeout: 8))
        require(field, key: "value", equals: title)
        clear()

        let link = "/g/1/3/"
        enter(link)
        for attempt in 1...2 {
            let page = element("reader-page", in: app)
            require(page, key: "value", equals: "3 / 4")
            XCTAssertTrue(element("reader-image-3", in: app).waitForExistence(timeout: 7))
            XCTAssertFalse(element("reader-confirm", in: app).exists)
            hit("reader-close", in: app)
            XCTAssertTrue(field.wait(for: \.isHittable, toEqual: true, timeout: 6))
            XCTAssertFalse(element("detail-title", in: app).exists)
            let entry = app.buttons.matching(NSPredicate(format: "label == %@", link))
            XCTAssertTrue(entry.firstMatch.wait(for: \.isHittable, toEqual: true, timeout: 5))
            XCTAssertEqual(entry.count, 1)
            if attempt == 1 { entry.firstMatch.tap() }
        }
    }

    @MainActor func testSearchAndReading() {
        let app = launch()
        hit("search", in: app)
        XCTAssertTrue(element("browse-tags", in: app).waitForExistence(timeout: 5))
        capture("搜索")
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap()
        field.typeText("1\n")
        XCTAssertTrue(element("read-book", in: app).waitForExistence(timeout: 8))
        capture("搜索 · 详情")
        hit("detail-tag-100", in: app)
        XCTAssertTrue(app.navigationBars["潮汐社"].waitForExistence(timeout: 6))
        XCTAssertTrue(element("book-sample-6", in: app).waitForExistence(timeout: 6))
        back("潮汐社", in: app)
        hit("read-book", in: app)
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
        hit("reader-close", in: app)
    }
}

extension NHShelfUITests {
    /// Same end-to-end probe can be run against 1.4.0 as well. Wall time includes
    /// the automation transport, animations and accessibility snapshot latency.
    @MainActor func testLocalTiming() {
        let clock = ContinuousClock()
        func elapsed(_ start: ContinuousClock.Instant) -> Int {
            let d = start.duration(to: clock.now).components
            return Int(d.seconds * 1000 + d.attoseconds / 1_000_000_000_000_000)
        }
        for trial in 1...5 {
            var t = clock.now
            let app = launch()
            let first = element("book-sample-1", in: app)
            XCTAssertTrue(first.waitForExistence(timeout: 12) && first.isHittable)
            let start = elapsed(t)
            t = clock.now
            openTab("书架", in: app)
            XCTAssertTrue(element("shelf-sections", in: app).waitForExistence(timeout: 6))
            XCTAssertTrue(element("book-sample-0", in: app).waitForExistence(timeout: 6))
            let shelf = elapsed(t)
            openTab("发现", in: app)
            hit("book-sample-1", in: app)
            XCTAssertTrue(element("preview-strip-1", in: app).waitForExistence(timeout: 6))
            t = clock.now
            hit("read-book", in: app)
            XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
            let image = elapsed(t)
            t = clock.now
            app.swipeLeft()
            XCTAssertTrue(element("reader-image-2", in: app).waitForExistence(timeout: 8))
            app.swipeRight()
            require(element("reader-page", in: app), key: "value", equals: "1 / 7")
            XCTAssertTrue(element("reader-image-1", in: app).isHittable)
            print("NH_TIMING round=\(trial) launchMS=\(start) shelfMS=\(shelf) imageMS=\(image) turnBackMS=\(elapsed(t))")
            app.terminate()
        }
    }

    @MainActor func testContinueTrailingSpace() {
        let app = launch(arguments:["-TestHundred"])
        let body = element("continue-sample-1",in:app)
        let book = element("resume-sample-1",in:app)
        XCTAssertTrue(book.wait(for:\.isHittable,toEqual:true,timeout:8))
        let origin = body.frame
        for y in [origin.minY+16,origin.maxY-16] {
            let point = CGPoint(x:book.frame.midX,y:y)
            XCTAssertFalse(book.frame.contains(point))
            let center = book.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.5))
            center.withOffset(CGVector(dx:0,dy:point.y-book.frame.midY)).tap()
            XCTAssertTrue(element("preview-strip-1",in:app).waitForExistence(timeout:6))
            XCTAssertFalse(element("reader-close",in:app).exists)
            app.navigationBars.firstMatch.buttons.firstMatch.tap()
            XCTAssertTrue(book.wait(for:\.isHittable,toEqual:true,timeout:6))
            require(book,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
            XCTAssertEqual(body.frame.minX,origin.minX,accuracy:4)
        }
        let emptyCorner = book.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.5))
            .withOffset(CGVector(dx:0,dy:origin.minY+16-book.frame.midY))
        emptyCorner.press(forDuration:1)
        let pin = app.buttons["固定到继续阅读"].firstMatch
        XCTAssertTrue(pin.waitForExistence(timeout:5))
        XCTAssertFalse(element("reader-close",in:app).exists || element("detail-more",in:app).exists)
        pin.tap()
        XCTAssertTrue(book.wait(for:\.isHittable,toEqual:true,timeout:6))
        require(book,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
    }

    @MainActor func testContinuePressAndMargins() {
        let app = launch(arguments:["-TestHundred"])
        let first = element("resume-sample-1",in:app)
        XCTAssertTrue(first.wait(for:\.isHittable,toEqual:true,timeout:8))
        let start = first.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.5))
        start.press(forDuration:0.08,thenDragTo:start.withOffset(CGVector(dx:-min(286,first.frame.midX-38),dy:4)),
                    withVelocity:.slow,thenHoldForDuration:0.18)
        let plain = element("continue-sample-0",in:app)
        let icon = element("resume-sample-0",in:app)
        let close = element("reader-close",in:app)
        let more = element("detail-more",in:app)
        XCTAssertTrue(plain.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(icon.isHittable)
        XCTAssertFalse(close.exists || more.exists)
        let origin = plain.frame
        for point in [CGVector(dx:0.16,dy:0.51), CGVector(dx:0.76,dy:0.038),
                      CGVector(dx:0.74,dy:0.912)] {
            plain.coordinate(withNormalizedOffset:point).tap()
            XCTAssertTrue(element("preview-strip-1",in:app).waitForExistence(timeout:5))
            XCTAssertTrue(more.exists)
            XCTAssertFalse(close.exists)
            app.navigationBars.firstMatch.buttons.firstMatch.tap()
            XCTAssertTrue(plain.wait(for:\.isHittable,toEqual:true,timeout:6))
            XCTAssertEqual(plain.frame.minX,origin.minX,accuracy:4)
            XCTAssertEqual(plain.frame.minY,origin.minY,accuracy:4)
        }
        icon.tap()
        require(element("reader-page",in:app),key:"value",equals:"2 / 4")
        hit("reader-close",in:app)
        XCTAssertTrue(icon.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertFalse(more.exists)
        icon.press(forDuration:1)
        let pin = app.buttons["固定到继续阅读"].firstMatch
        let available = pin.waitForExistence(timeout:5)
        XCTAssertTrue(available,"A long press on the book must allow pinning without entering the reader")
        XCTAssertFalse(close.exists || more.exists)
        guard available else { return }
        pin.tap()
        XCTAssertTrue(icon.wait(for:\.isHittable,toEqual:true,timeout:6))
        plain.press(forDuration:1)
        let unpin = app.buttons["取消固定"].firstMatch
        XCTAssertTrue(unpin.waitForExistence(timeout:5))
        unpin.tap()
        XCTAssertFalse(close.exists || more.exists)
        icon.tap()
        require(element("reader-page",in:app),key:"value",equals:"2 / 4")
    }

    @MainActor func testLargestTypeLongJumpAndSearch() {
        let args = ["-TestVeryLongPreview","-UIPreferredContentSizeCategoryName",
                    "UICTContentSizeCategoryAccessibilityXXXL"]
        let app = launch(arguments:args)
        let direct = element("resume-sample-1", in: app)
        XCTAssertTrue(direct.wait(for: \.isHittable, toEqual: true, timeout: 10))
        let numberLabel = 4_999.formatted(.number.locale(Locale(identifier: "zh_CN")))
        let name = "赤色轨道 · " + String(repeating: "从晨雾弥漫的起点，沿着穿过光环的小行星轨道，寻找回家的方向。", count: 4)
        XCTAssertEqual(direct.label, "继续阅读《\(name)》，第 \(numberLabel) 页")
        XCTAssertLessThanOrEqual(element("continue-sample-1",in:app).frame.maxX,direct.frame.minX+1)
        capture("续读 · 最大字号四位数")
        hit("resume-sample-1",in:app)
        let page = element("reader-page",in:app)
        require(page,key:"value",equals:"4999 / 5000")
        hit("reader-page",in:app)
        let number = app.textFields["页码"].firstMatch
        let total = element("jump-total",in:app)
        let slider = app.sliders["选择页码"].firstMatch
        let confirm = element("jump-confirm",in:app)
        XCTAssertTrue(number.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(total.waitForExistence(timeout:3))
        XCTAssertEqual(number.value as? String,"4999")
        XCTAssertEqual(total.label.filter(\.isNumber),"5000")
        XCTAssertTrue(slider.isHittable && confirm.isHittable)
        let row = number.frame.union(total.frame)
        XCTAssertTrue(app.frame.contains(row))
        XCTAssertFalse(number.frame.intersects(total.frame))
        XCTAssertLessThanOrEqual(row.maxY,slider.frame.minY+1)
        XCTAssertLessThanOrEqual(confirm.frame.maxY,row.minY+2)
        capture("跳页 · 大字四位数")
        // Measure the four digits at the requested type size. The field can
        // still return the full value to accessibility while hiding a digit.
        let traits = UITraitCollection(preferredContentSizeCategory:.accessibilityExtraExtraExtraLarge)
        let preferred = UIFont.preferredFont(forTextStyle:.largeTitle,compatibleWith:traits)
        let font = UIFont.systemFont(ofSize:preferred.pointSize,weight:.bold)
        let digits = ("4999" as NSString).size(withAttributes:[.font:font]).width
        print("PAGES AX field=\(number.frame) total=\(total.frame) digits=\(digits)")
        XCTAssertGreaterThanOrEqual(number.frame.width+1,digits)
        let footnote = UIFont.preferredFont(forTextStyle:.footnote,compatibleWith:traits)
        let minimum = ("/ 5000" as NSString).size(withAttributes:[.font:footnote]).width
        XCTAssertGreaterThanOrEqual(total.frame.width+1,minimum)
        XCTAssertEqual(total.label,"共 5000 页")
        number.coordinate(withNormalizedOffset:CGVector(dx:0.75,dy:0.5)).tap()
        number.typeText("5000")
        require(number,key:"value",equals:"5000")
        confirm.tap()
        require(page,key:"value",equals:"5000 / 5000")
        XCTAssertFalse(element("reader-next",in:app).exists)
        hit("reader-return",in:app)
        require(page,key:"value",equals:"4999 / 5000")
        hit("reader-close",in:app)
        for section in ["书架","下载"] {
            let instance = section == "书架" ? app : launch(arguments:args)
            openTab(section,in:instance)
            let search = instance.searchFields.firstMatch
            XCTAssertTrue(search.wait(for:\.isHittable,toEqual:true,timeout:6))
            XCTAssertTrue(instance.frame.contains(search.frame))
            XCTAssertGreaterThanOrEqual(search.frame.height,44)
            let prompt = search.placeholderValue ?? ""
            XCTAssertFalse(prompt.isEmpty)
            // A search field can expose an entire hint while only part of
            // it is visible. Include space for the icon and both margins.
            let body = UIFont.preferredFont(forTextStyle:.body,compatibleWith:traits)
            let ink = (prompt as NSString).size(withAttributes:[.font:body]).width
            print("NH_HINT AX",section,search.frame,prompt,ink)
            XCTAssertGreaterThanOrEqual(search.frame.width,ink+72,section+" 提示超出可见宽度")
            capture(section+" · 大字搜索")
            search.tap()
            search.typeText("4999")
            require(search,key:"value",equals:"4999")
            instance.terminate()
        }
    }

    @MainActor func testMaximumTypeNumberJump() {
        let app = launch(arguments:["-TestHundred","-UIPreferredContentSizeCategoryName",
                                    "UICTContentSizeCategoryAccessibilityXXXL"])
        hit("resume-sample-1",in:app)
        let page = element("reader-page",in:app)
        require(page,key:"value",equals:"68 / 100")
        hit("reader-page",in:app)
        let field = app.textFields["页码"].firstMatch
        let slider = app.sliders["选择页码"].firstMatch
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:5))
        let total = element("jump-total",in:app)
        require(total,key:"label",equals:"共 100 页")
        XCTAssertTrue(app.frame.contains(total.frame))
        XCTAssertFalse(field.frame.intersects(total.frame))
        XCTAssertLessThanOrEqual(total.frame.maxY,slider.frame.minY+1)
        capture("跳页 · 最大辅助字号")
        XCTAssertTrue(slider.wait(for:\.isHittable,toEqual:true,timeout:5))
        XCTAssertLessThanOrEqual(field.frame.maxY,slider.frame.minY+1)
        XCTAssertTrue(app.frame.contains(field.frame.union(slider.frame)))
        let action = element("jump-confirm",in:app)
        XCTAssertTrue(action.isHittable)
        XCTAssertLessThanOrEqual(action.frame.maxY,field.frame.minY+2)
        field.coordinate(withNormalizedOffset:CGVector(dx:0.84,dy:0.5)).tap()
        field.typeText("1")
        require(field,key:"value",equals:"1")
        field.typeText("3")
        require(field,key:"value",equals:"13")
        // Move the insertion point one digit to the left. A reader shortcut
        // stealing this event would turn the page or leave the caret at end.
        field.typeKey(.leftArrow,modifierFlags:[])
        require(field,key:"value",equals:"13")
        XCTAssertTrue(action.isHittable)
        field.typeText("2")
        require(field,key:"value",equals:"123")
        XCTAssertFalse(action.isEnabled)
        // Continue from the caret movement on the same hardware keyboard.
        field.typeKey(.rightArrow,modifierFlags:[])
        require(field,key:"value",equals:"123")
        XCTAssertFalse(action.isEnabled)
        field.typeKey("a",modifierFlags:.command)
        field.typeText("100")
        require(field,key:"value",equals:"100")
        XCTAssertTrue(action.isEnabled)
        field.typeKey("a",modifierFlags:.command)
        field.typeText("13")
        require(field,key:"value",equals:"13")
        XCTAssertTrue(action.isEnabled)
        field.typeKey("a",modifierFlags:.command)
        field.typeText("100")
        require(field,key:"value",equals:"100")
        XCTAssertTrue(action.isHittable)
        hit("jump-confirm",in:app)
        require(page,key:"value",equals:"100 / 100")
        XCTAssertFalse(element("reader-next",in:app).exists)
        hit("reader-return",in:app)
        require(page,key:"value",equals:"68 / 100")
        app.typeKey(.rightArrow,modifierFlags:[])
        require(page,key:"value",equals:"69 / 100")
    }

    @MainActor func testTouchTargetsAndLargestTypeActions() {
        func checkTarget(_ control: XCUIElement, _ app: XCUIApplication, _ key: String) {
            XCTAssertTrue(control.wait(for: \.isHittable, toEqual: true, timeout: 6), key)
            let frame = control.frame
            XCTAssertGreaterThanOrEqual(frame.width, 44, key)
            XCTAssertGreaterThanOrEqual(frame.height, 44, key)
            XCTAssertTrue(app.frame.contains(frame), key)
        }
        let app = launch(arguments: ["-TestHundred"])
        let all = element("continue-all", in: app)
        checkTarget(all, app, "查看全部")
        let item = element("continue-sample-1", in: app)
        XCTAssertLessThanOrEqual(all.frame.maxY, item.frame.minY + 1)
        hit("resume-sample-1", in: app)
        let skip = element("reader-skip-guide", in: app)
        checkTarget(skip, app, "跳过")
        XCTAssertLessThanOrEqual(element("reader-guide", in: app).frame.maxX, skip.frame.minX + 1)
        skip.tap()
        XCTAssertTrue(skip.waitForNonExistence(timeout: 2))
        hit("reader-close", in: app)
        openTab("下载", in: app)
        let discover = app.buttons["去发现"].firstMatch
        checkTarget(discover, app, "去发现")
        discover.tap()
        XCTAssertTrue(all.wait(for: \.isHittable, toEqual: true, timeout: 5))
        app.terminate()

        let large = launch(dark: true, arguments: ["-UIPreferredContentSizeCategoryName",
                                                  "UICTContentSizeCategoryAccessibilityXXXL"])
        checkTarget(element("continue-all", in: large), large, "大字查看全部")
        require(element("continue-sample-0", in: large), key: "value", equals: "无字")
        capture("续读 · 最大辅助字号")
        openTab("探索", in: large)
        let read = element("explore-read", in: large)
        checkTarget(read, large, "大字阅读")
        let next = large.buttons["下一本"].firstMatch
        checkTarget(next, large, "大字下一本")
        let before = read.frame
        XCTAssertLessThanOrEqual(before.maxX, next.frame.minX)
        capture("探索 · 最大辅助字号")
        let poster = element("explore-cover", in: large)
        let less = element("explore-skip", in: large)
        let later = element("explore-later", in: large)
        let like = element("explore-like", in: large)
        let wide = large.frame.width >= 800 && large.frame.height >= 1_100
        func feedback(_ state: String) {
            let frames = [less.frame, later.frame, like.frame]
            print("EXPLORE AX \(state) frames=\(frames) read=\(read.frame)")
            for (index, control) in [less, later, like].enumerated() {
                checkTarget(control, large, "\(state) \(index)")
                XCTAssertLessThanOrEqual(control.frame.maxY, before.minY, state)
                for other in frames.prefix(index) {
                    XCTAssertFalse(control.frame.intersects(other), state)
                }
            }
            XCTAssertEqual(read.frame, before)
        }
        if !wide, like.frame.maxY > before.minY || !like.isHittable {
            poster.swipeUp()
        }
        feedback("待选")
        later.tap()
        require(later, key: "label", equals: "已加入")
        feedback("已加入")
        like.tap()
        require(like, key: "label", equals: "撤销多看")
        feedback("多看后")
        capture("探索 · 大字反馈")
        like.tap()
        require(like, key: "label", equals: "多看这类")
        later.tap()
        require(later, key: "label", equals: "待读")
        next.tap()
        require(element("explore-position", in: large), key: "label", equals: "2 / 6")
        XCTAssertEqual(read.frame, before)
        read.tap()
        XCTAssertTrue(element("reader-close", in: large).waitForExistence(timeout: 8))
    }

    @MainActor func testContinueHasIndependentButtons() {
        let app = launch()
        let card = element("continue-sample-0", in: app)
        XCTAssertTrue(card.waitForExistence(timeout: 8))
        let resume = element("resume-sample-0", in: app)
        XCTAssertTrue(resume.exists)
        XCTAssertEqual(app.buttons.matching(identifier:"continue-sample-0").count,1)
        XCTAssertEqual(app.buttons.matching(identifier:"resume-sample-0").count,1)
        XCTAssertLessThanOrEqual(card.frame.maxX, resume.frame.minX + 1)
        XCTAssertGreaterThanOrEqual(resume.frame.width, 44)
        XCTAssertGreaterThanOrEqual(resume.frame.height, 44)
        XCTAssertEqual(card.label, "查看《潮汐来信》详情")
        XCTAssertEqual(resume.label, "继续阅读《潮汐来信》，第 2 页")
        card.doubleTap()
        XCTAssertTrue(element("preview-strip-1", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-close", in: app).exists)
        // This is also the quick check in the release notes. It uses the
        // existing four-page book, with no special page-count fixture.
        let last = element("preview-strip-4", in: app)
        XCTAssertTrue(last.wait(for: \.isHittable, toEqual: true, timeout: 5))
        last.tap()
        require(element("reader-page", in: app), key: "value", equals: "4 / 4")
        XCTAssertTrue(element("reader-image-4", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("reader-confirm", in: app).isHittable)
        XCTAssertFalse(element("reader-next", in: app).exists)
        capture("续读 · 演示试读末页")
        hit("reader-close", in: app)
        XCTAssertTrue(last.wait(for: \.isHittable, toEqual: true, timeout: 5))
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(resume.waitForExistence(timeout: 6))
        XCTAssertEqual(resume.label, "继续阅读《潮汐来信》，第 2 页")
        resume.doubleTap()
        let jump = element("reader-page", in:app)
        require(jump, key: "value", equals: "2 / 4")
        XCTAssertGreaterThanOrEqual(jump.frame.width,44)
        XCTAssertGreaterThanOrEqual(jump.frame.height,44)
        hit("reader-close", in: app)
        XCTAssertTrue(card.waitForExistence(timeout: 6))
        XCTAssertFalse(element("detail-more", in: app).exists)
    }
}

extension NHShelfUITests {
    @MainActor func testHundredPagePreviewAndResume() {
        let args = ["-TestHundred"]
        let app = launch(arguments: args)
        let label = element("reader-page", in: app)
        let main = element("continue-sample-1", in: app)
        let direct = element("resume-sample-1", in: app)
        XCTAssertTrue(main.waitForExistence(timeout: 10))
        XCTAssertEqual(direct.label, "继续阅读《赤色轨道》，第 68 页")
        capture("续读 · 双入口")
        main.tap()
        XCTAssertTrue(element("preview-strip-1", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(label.exists)
        hit("preview-expand", in: app)
        let fifth = element("preview-page-5", in: app)
        for _ in 0..<3 where !fifth.isHittable { app.swipeUp(velocity: .slow) }
        XCTAssertTrue(fifth.isHittable)
        fifth.tap()
        require(label, key: "value", equals: "5 / 100")
        XCTAssertTrue(element("reader-confirm", in: app).waitForExistence(timeout: 5))
        app.swipeLeft()
        require(label, key: "value", equals: "6 / 100")
        hit("reader-close", in: app)
        let last = element("preview-page-100", in: app)
        for _ in 0..<20 where !last.isHittable { app.swipeUp(velocity: .fast) }
        XCTAssertTrue(last.isHittable)
        last.tap()
        require(label, key: "value", equals: "100 / 100")
        XCTAssertTrue(element("reader-image-100", in: app).waitForExistence(timeout: 6))
        capture("预览 · 第100页")
        hit("reader-close", in: app)
        XCTAssertTrue(last.waitForExistence(timeout: 5))
        XCTAssertNotEqual(last.value as? String, "上次阅读")
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(direct.waitForExistence(timeout: 6))
        XCTAssertEqual(direct.label, "继续阅读《赤色轨道》，第 68 页")
        direct.tap()
        require(label, key: "value", equals: "68 / 100")
        XCTAssertTrue(element("reader-image-68", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-confirm", in: app).exists)
        capture("续读 · 第68页")
        hit("reader-close", in: app)
        hit("continue-sample-1", in: app)
        let thumb = element("preview-strip-5", in: app)
        if !thumb.isHittable { element("preview-strip-2", in: app).swipeLeft(velocity: .slow) }
        hit("preview-strip-5", in: app)
        require(label, key: "value", equals: "5 / 100")
        XCTAssertTrue(element("reader-image-5", in: app).waitForExistence(timeout: 6))
        hit("reader-confirm", in: app)
        XCTAssertTrue(element("reader-confirm", in: app).waitForNonExistence(timeout: 6))
        app.swipeLeft()
        require(label, key: "value", equals: "6 / 100")
        XCTAssertTrue(element("reader-image-6", in: app).waitForExistence(timeout: 6))
        hit("reader-close", in: app)
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        require(direct, key: "label", equals: "继续阅读《赤色轨道》，第 6 页")
        app.terminate()
        let reopened = launch(reset: false, arguments: args)
        hit("resume-sample-1", in: reopened)
        require(element("reader-page", in: reopened), key: "value", equals: "6 / 100")
        XCTAssertTrue(element("reader-image-6", in: reopened).waitForExistence(timeout: 6))
    }
}

extension NHShelfUITests {
    // A normalized slider drag can land within a few percent of its target.
    // Use the numeric control when the assertion requires a specific page.
    @MainActor private func jumpToLastOfHundred(_ app: XCUIApplication) {
        jumpToNumber(100, in:app, result:"100 / 100")
    }

    @MainActor private func jumpToNumber(_ n: Int, in app: XCUIApplication, result: String) {
        hit("reader-page", in: app)
        let field = app.textFields["页码"].firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 6))
        // First focus selects the old number. Typing must replace it
        // without requiring a hardware keyboard or an extra selection.
        field.coordinate(withNormalizedOffset:CGVector(dx:0.84,dy:0.5)).tap()
        field.typeText(String(n))
        require(field, key: "value", equals: String(n))
        hit("jump-confirm", in: app)
        require(element("reader-page", in: app), key: "value", equals: result)
    }

    @MainActor func testSpreadPreviewCommit() {
        commitFifth(arguments: ["-TestHundred","-TestSpread"])
    }

    @MainActor func testStripPreviewCommit() {
        commitFifth(arguments: ["-TestHundred","-TestStrip"])
    }

    @MainActor func testOfflinePreviewCommit() {
        commitFifth(arguments: ["-TestHundred"],offline:true)
    }

    @MainActor private func commitFifth(arguments: [String],offline: Bool = false) {
        var app = launch(arguments:arguments)
        if offline {
            hit("continue-sample-1",in:app)
            hit("download-sample-1",in:app)
            XCTAssertTrue(element("download-sample-1",in:app).wait(for:\.label,toEqual:"已下载",timeout:45))
            app.terminate()
            app = launch(reset:false,arguments:arguments)
        }
        let pair = arguments.contains("-TestSpread")
        let first = pair ? "4–5 / 100" : "5 / 100"
        let next = pair ? "6–7 / 100" : "6 / 100"
        let resume = pair ? "68–69 / 100" : "68 / 100"
        let label = element("reader-page",in:app)
        let direct = element("resume-sample-1",in:app)
        let fifth = element("preview-strip-5",in:app)
        func previewFifth() {
            hit("continue-sample-1",in:app)
            if offline { require(element("download-sample-1",in:app),key:"label",equals:"已下载") }
            XCTAssertTrue(element("preview-strip-2",in:app).waitForExistence(timeout:7))
            if !fifth.isHittable { element("preview-strip-2",in:app).swipeLeft(velocity:.slow) }
            hit("preview-strip-5",in:app)
            require(label,key:"value",equals:first)
            XCTAssertTrue(element("reader-image-5",in:app).waitForExistence(timeout:8))
            XCTAssertTrue(element("reader-confirm",in:app).exists)
        }
        previewFifth()
        jumpToLastOfHundred(app)
        XCTAssertTrue(element("reader-image-100",in:app).waitForExistence(timeout:8))
        XCTAssertFalse(element("reader-next",in:app).exists)
        hit("reader-close",in:app)
        // Even an explicit jump confirmed inside private reading must not
        // turn this temporary visit into a new persistent resume position.
        hit("detail-more",in:app)
        hit("detail-private",in:app)
        require(label,key:"value",equals:resume)
        jumpToNumber(5,in:app,result:first)
        XCTAssertTrue(element("reader-image-5",in:app).waitForExistence(timeout:8))
        hit("reader-confirm",in:app)
        app.typeKey(pair ? .leftArrow : .rightArrow,modifierFlags:[])
        require(label,key:"value",equals:next)
        hit("reader-close",in:app)
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        require(direct,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        direct.tap()
        require(label,key:"value",equals:resume)
        hit("reader-close",in:app)
        previewFifth()
        hit("reader-confirm",in:app)
        XCTAssertTrue(element("reader-confirm",in:app).waitForNonExistence(timeout:6))
        app.typeKey(pair ? .leftArrow : .rightArrow,modifierFlags:[])
        require(label,key:"value",equals:next)
        XCTAssertTrue(element("reader-image-6",in:app).waitForExistence(timeout:8))
        hit("reader-close",in:app)
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        require(direct,key:"label",equals:"继续阅读《赤色轨道》，第 6 页")
        app.terminate()
        let reopened = launch(reset:false,arguments:arguments)
        hit("resume-sample-1",in:reopened)
        require(element("reader-page",in:reopened),key:"value",equals:next)
        XCTAssertTrue(element("reader-image-6",in:reopened).waitForExistence(timeout:8))
        if pair { XCTAssertTrue(element("reader-image-7",in:reopened).isHittable) }
    }

    @MainActor func testHundredPageSpreadPrivacyAndStrip() {
        for mode in ["-TestSpread", "-TestStrip"] {
            let args = ["-TestHundred",mode]
            let app = launch(arguments: args)
            let label = element("reader-page", in: app)
            let resume = mode == "-TestSpread" ? "68–69 / 100" : "68 / 100"
            hit("continue-sample-1", in: app)
            hit("detail-preview", in: app)
            let chosen = element("page-68", in: app)
            XCTAssertTrue(chosen.waitForExistence(timeout: 8))
            hit("page-68", in: app)
            require(label, key: "value", equals: resume)
            XCTAssertTrue(element("reader-confirm", in: app).exists)
            jumpToLastOfHundred(app)
            XCTAssertTrue(element("reader-image-100", in: app).waitForExistence(timeout: 8))
            XCTAssertFalse(element("reader-next", in: app).exists)
            hit("reader-close", in: app)
            hit("detail-more", in: app)
            hit("detail-private", in: app)
            require(label, key: "value", equals: resume)
            app.typeKey(mode == "-TestSpread" ? .leftArrow : .rightArrow, modifierFlags: [])
            require(label, key: "value", equals: mode == "-TestSpread" ? "70–71 / 100" : "69 / 100")
            hit("reader-close", in: app)
            app.navigationBars.firstMatch.buttons.firstMatch.tap()
            hit("resume-sample-1", in: app)
            require(label, key: "value", equals: resume)
            XCTAssertTrue(element("reader-image-68", in: app).waitForExistence(timeout: 8))
            XCTAssertFalse(element("reader-confirm", in: app).exists)
            if mode == "-TestSpread" {
                XCTAssertTrue(element("reader-image-69", in: app).isHittable)
                XCTAssertLessThan(element("reader-image-69", in: app).frame.minX, element("reader-image-68", in: app).frame.minX)
            } else {
                let image = element("reader-image-68", in: app)
                let origin = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5,dy: 0.56))
                let before = image.frame.minY
                origin.press(forDuration: 0.12, thenDragTo: origin.withOffset(CGVector(dx: 0,dy: -108)), withVelocity: .slow, thenHoldForDuration: 0.6)
                let scrolled = image.frame.minY
                XCTAssertLessThan(scrolled, before - 40)
                hit("reader-close", in: app)
                XCTAssertTrue(element("resume-sample-1", in: app).waitForExistence(timeout: 6))
                app.terminate()
                let reopened = launch(reset: false, arguments: args)
                hit("resume-sample-1", in: reopened)
                let restored = element("reader-image-68", in: reopened)
                XCTAssertTrue(restored.waitForExistence(timeout: 8))
                XCTAssertEqual(restored.frame.minY, scrolled, accuracy: 12)
            }
            app.terminate()
        }
    }

    @MainActor func testHundredPageOfflineResume() {
        let args = ["-TestHundred"]
        let app = launch(arguments: args)
        hit("continue-sample-1", in: app)
        hit("download-sample-1", in: app)
        let ready = element("download-sample-1", in: app)
        XCTAssertTrue(ready.wait(for: \.label, toEqual: "已下载", timeout: 45))
        app.terminate()
        let again = launch(reset: false, arguments: args)
        hit("continue-sample-1", in: again)
        require(element("download-sample-1", in: again), key: "label", equals: "已下载")
        hit("preview-strip-2", in: again)
        jumpToLastOfHundred(again)
        XCTAssertTrue(element("reader-image-100", in: again).waitForExistence(timeout: 10))
        XCTAssertTrue(element("reader-confirm", in: again).exists)
        hit("reader-close", in: again)
        again.navigationBars.firstMatch.buttons.firstMatch.tap()
        hit("resume-sample-1", in: again)
        require(element("reader-page", in: again), key: "value", equals: "68 / 100")
        XCTAssertTrue(element("reader-image-68", in: again).waitForExistence(timeout: 8))
    }

    @MainActor func testLargeTypeJumpAndProvisionalPage() throws {
        let app = launch(arguments:["-TestHundred","-UIPreferredContentSizeCategoryName",
                                    "UICTContentSizeCategoryAccessibilityXXXL"])
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        let main = element("continue-sample-1",in:app)
        let resume = element("resume-sample-1",in:app)
        XCTAssertTrue(main.wait(for: \.isHittable,toEqual:true,timeout:10))
        XCTAssertTrue(resume.isHittable)
        XCTAssertLessThanOrEqual(main.frame.maxX,resume.frame.minX+1)
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        capture("续读 · 最大字号百页")
        try app.performAccessibilityAudit(for: .textClipped)
        resume.tap()
        let label = element("reader-page",in:app)
        require(label,key:"value",equals:"68 / 100")
        hit("reader-pages", in:app)
        hit("page-69", in:app)
        require(label,key:"value",equals:"69 / 100")
        let back = element("reader-return",in:app)
        let confirm = element("reader-confirm",in:app)
        func visible(_ key:String) {
            let button = element(key,in:app)
            XCTAssertTrue(button.wait(for: \.isHittable,toEqual:true,timeout:5),key)
            XCTAssertGreaterThanOrEqual(button.frame.height,44,key)
            if key == "reader-confirm" || key == "reader-return" {
                // At the largest accessibility size these short labels
                // fit in a single row on both supported devices.
                let category = UITraitCollection(preferredContentSizeCategory:.accessibilityExtraExtraExtraLarge)
                let line = UIFont.preferredFont(forTextStyle:.subheadline,compatibleWith:category).lineHeight
                XCTAssertLessThanOrEqual(button.frame.height,ceil(line)+28,key)
            }
            XCTAssertTrue(app.frame.insetBy(dx:-1,dy:-1).contains(button.frame),key)
        }
        for key in ["reader-close","reader-page","reader-return","reader-confirm"] { visible(key) }
        XCTAssertFalse(back.frame.insetBy(dx:1,dy:1).intersects(confirm.frame))
        capture("阅读 · 最大字号跳返")
        device.orientation = .landscapeLeft
        for key in ["reader-close","reader-page","reader-return","reader-confirm"] { visible(key) }
        XCTAssertFalse(back.frame.insetBy(dx:1,dy:1).intersects(confirm.frame))
        back.tap()
        device.orientation = .portrait
        require(label,key:"value",equals:"68 / 100")
        hit("reader-close",in:app)
        XCTAssertTrue(main.wait(for:\.isHittable,toEqual:true,timeout:5))
        main.tap()
        let thumb = element("preview-strip-1",in:app)
        for _ in 0..<5 where !thumb.isHittable { app.swipeUp(velocity:.slow) }
        XCTAssertTrue(thumb.isHittable)
        thumb.tap()
        require(label,key:"value",equals:"1 / 100")
        for key in ["reader-close","reader-page","reader-confirm"] { visible(key) }
        XCTAssertFalse(element("reader-next",in:app).exists)
        capture("预览 · 最大字号")
        hit("reader-close",in:app)
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(resume.waitForExistence(timeout:6))
        XCTAssertEqual(resume.label,"继续阅读《赤色轨道》，第 68 页")
    }

    @MainActor func testContinueLargeTextAndHide() {
        let app = launch(arguments: ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityL"])
        let card = element("continue-sample-0", in: app)
        let direct = element("resume-sample-0", in: app)
        XCTAssertTrue(card.waitForExistence(timeout: 9))
        XCTAssertTrue(card.isHittable && direct.isHittable)
        XCTAssertLessThanOrEqual(card.frame.maxX, direct.frame.minX + 1)
        capture("续读 · 大字号")
        card.press(forDuration: 1)
        XCTAssertTrue(app.buttons["从继续阅读隐藏"].firstMatch.waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-close", in: app).exists)
        app.buttons["从继续阅读隐藏"].firstMatch.tap()
        XCTAssertTrue(card.waitForNonExistence(timeout: 6))
        hit("continue-all", in: app)
        let book = element("book-sample-0", in: app)
        XCTAssertTrue(book.waitForExistence(timeout: 6))
        book.press(forDuration: 1)
        app.buttons["恢复到继续阅读"].firstMatch.tap()
        openTab("发现", in: app)
        XCTAssertTrue(direct.waitForExistence(timeout: 6))
        direct.tap()
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
    }
}

extension NHShelfUITests {
    @MainActor func testExploreHistoryAndSeen() {
        let app = launch()
        openTab("探索", in: app)
        let cover = element("explore-cover", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 8))
        let reason = element("explore-reason", in: app)
        XCTAssertTrue(reason.waitForExistence(timeout: 5))
        reason.tap()
        XCTAssertTrue(app.alerts["为什么推荐"].firstMatch.waitForExistence(timeout: 5))
        app.alerts.firstMatch.buttons["好"].firstMatch.tap()
        cover.swipeLeft()
        XCTAssertTrue(element("heart-sample-10", in: app).waitForExistence(timeout: 6))
        hit("explore-more", in: app)
        hit("explore-history", in: app)
        XCTAssertTrue(element("visit-sample-10", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("visit-sample-11", in: app).isHittable)
        capture("探索 · 历史")
        hit("visit-sample-11", in: app)
        require(element("explore-position", in: app), key: "label", equals: "1 / 6")
        XCTAssertTrue(element("heart-sample-11", in: app).isHittable)
        hit("explore-more", in: app)
        hit("explore-seen", in: app)
        hit("action-undo", in: app)
        XCTAssertTrue(element("action-undo", in: app).waitForNonExistence(timeout: 6))
        openTab("书架", in: app)
        app.segmentedControls["shelf-sections"].buttons["收藏"].firstMatch.tap()
        require(element("shelf-count", in: app), key: "label", equals: "2 本")
        // A reused toolbar must route to the visible card, including after
        // a swipe, a history jump, feedback, undo and a round trip via Shelf.
        openTab("探索", in: app)
        XCTAssertTrue(cover.waitForExistence(timeout: 6))
        let selected = app.buttons.matching(NSPredicate(format:"identifier BEGINSWITH %@", "heart-sample-")).firstMatch
        XCTAssertTrue(selected.waitForExistence(timeout: 5))
        let previous = selected.identifier
        cover.swipeRight()
        require(element("explore-position", in: app), key: "label", equals: "1 / 6")
        XCTAssertTrue(element("heart-sample-11",in:app).waitForExistence(timeout:5))
        XCTAssertNotEqual(previous,"heart-sample-11")
        cover.swipeLeft()
        XCTAssertTrue(element("heart-sample-10",in:app).waitForExistence(timeout:5))
        hit("explore-more",in:app)
        hit("explore-details",in:app)
        XCTAssertTrue(element("download-sample-10",in:app).waitForExistence(timeout:6))
        XCTAssertFalse(element("download-sample-11",in:app).exists)
    }

    @MainActor func testLargeShelfRestoration() {
        let args = ["-TestLargeShelf"]
        let app = launch(arguments: args)
        let picker = app.segmentedControls["shelf-sections"].firstMatch
        XCTAssertTrue(picker.waitForExistence(timeout: 15))
        let book = element("book-site-300", in: app)
        XCTAssertTrue(book.waitForExistence(timeout: 10))
        XCTAssertTrue(book.wait(for: \.isHittable, toEqual: true, timeout: 6))
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.45, dy: 0.50))
        start.press(forDuration: 0.12, thenDragTo: start.withOffset(CGVector(dx: 0, dy: 56)),
                    withVelocity: .slow, thenHoldForDuration: 0.65)
        XCTAssertTrue(book.isHittable)
        let frame = book.frame
        capture("书架 · 第300本")
        picker.buttons["待读"].firstMatch.tap()
        require(element("shelf-count", in: app), key: "label", equals: "50 本")
        hit("shelf-sort", in: app)
        app.buttons["标题"].firstMatch.tap()
        require(element("shelf-sort", in: app), key: "label", equals: "标题")
        picker.buttons["历史"].firstMatch.tap()
        picker.buttons["收藏"].firstMatch.tap()
        XCTAssertTrue(book.wait(for: \.isHittable, toEqual: true, timeout: 8))
        capture("书架 · 切栏返回")
        let after = book.frame
        print("Shelf 5020 #300 \(frame.origin) after switching \(after.origin)")
        XCTAssertEqual(frame.minY, after.minY, accuracy: 3)
        XCTAssertEqual(frame.minX, after.minX, accuracy: 1)
        app.terminate()
        let reopened = launch(reset: false, arguments: args)
        let again = element("book-site-300", in: reopened)
        XCTAssertTrue(again.wait(for: \.isHittable, toEqual: true, timeout: 15))
        capture("书架 · 大书库重启")
        print("Shelf 5020 #300 restart \(again.frame.origin)")
        XCTAssertEqual(again.frame.minY, frame.minY, accuracy: 4)
        XCTAssertEqual(again.frame.minX, frame.minX, accuracy: 1)
        reopened.segmentedControls["shelf-sections"].buttons["待读"].firstMatch.tap()
        require(element("shelf-sort", in: reopened), key: "label", equals: "标题")
    }
}

extension NHShelfUITests {
    @MainActor func testManualVersionSwitchAndSplit() {
        let app = launch()
        hit("continue-sample-0", in: app)
        hit("detail-more", in: app)
        hit("manage-versions", in: app)
        hit("version-link", in: app)
        hit("link-sample-1", in: app)
        let confirm = app.buttons["确认关联"].firstMatch
        XCTAssertTrue(confirm.waitForExistence(timeout: 6))
        confirm.tap()
        XCTAssertTrue(element("version-open-sample-1", in: app).waitForExistence(timeout: 6))
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(element("detail-versions", in: app).waitForExistence(timeout: 6))
        hit("read-book", in: app)
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
        hit("reader-actions", in: app)
        hit("reader-versions", in: app)
        capture("阅读 · 切换版本")
        hit("version-open-sample-1", in: app)
        require(element("reader-page", in: app), key: "value", equals: "1 / 7")
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
        hit("reader-close", in: app)
        hit("detail-versions", in: app)
        hit("version-options-sample-1", in: app)
        app.buttons["拆分版本"].firstMatch.tap()
        app.buttons["拆分"].firstMatch.tap()
        XCTAssertTrue(element("version-open-sample-1", in: app).waitForNonExistence(timeout: 6))
        XCTAssertTrue(element("action-undo", in: app).isHittable)
        hit("action-undo", in: app)
        XCTAssertTrue(element("version-open-sample-1", in: app).waitForExistence(timeout: 6))
        app.buttons["完成"].firstMatch.tap()
        hit("read-book", in: app)
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
    }
}

extension NHShelfUITests {
    @MainActor func testFollowCombinationAndLists() {
        let app = launch()
        XCTAssertFalse(app.buttons["关注"].firstMatch.exists)
        hit("continue-sample-0", in: app)
        hit("detail-more", in: app)
        hit("detail-follow", in: app)
        hit("follow-tag-100", in: app)
        hit("follow-tag-301", in: app)
        hit("follow-save", in: app)
        XCTAssertTrue(element("read-book", in: app).waitForExistence(timeout: 6))
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        let feed = app.buttons["关注"].firstMatch
        XCTAssertTrue(feed.waitForExistence(timeout: 6))
        feed.tap()
        XCTAssertTrue(element("book-sample-0", in: app).waitForExistence(timeout: 8))
        XCTAssertFalse(element("book-sample-6", in: app).exists)
        capture("发现 · 组合关注")
        hit("follow-edit", in: app)
        let remove = app.buttons["取消关注"].firstMatch
        XCTAssertTrue(remove.waitForExistence(timeout: 5))
        remove.tap()
        XCTAssertTrue(feed.waitForNonExistence(timeout: 6))
        openTab("书架", in: app)
        app.segmentedControls["shelf-sections"].buttons["收藏"].firstMatch.tap()
        hit("select-books", in: app)
        hit("select-sample-3", in: app)
        hit("select-sample-5", in: app)
        hit("batch-lists", in: app)
        let field = app.textFields["list-name"].firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 6))
        field.tap()
        field.typeText("Weekend")
        hit("list-create", in: app)
        hit("layout-options", in: app)
        hit("shelf-lists", in: app)
        let list = app.buttons["Weekend"].firstMatch
        XCTAssertTrue(list.waitForExistence(timeout: 6))
        capture("书架 · 书单")
        list.tap()
        XCTAssertTrue(element("list-book-sample-5", in: app).waitForExistence(timeout: 6))
        XCTAssertTrue(element("list-book-sample-3", in: app).exists)
        hit("list-select", in: app)
        hit("list-book-sample-3", in: app)
        hit("list-batch", in: app)
        app.buttons["移出书单"].firstMatch.tap()
        XCTAssertTrue(element("list-book-sample-3", in: app).waitForNonExistence(timeout: 6))
        XCTAssertTrue(element("list-book-sample-5", in: app).isHittable)
        back("Weekend", in: app)
        back("书单", in: app)
        require(element("shelf-count", in: app), key: "label", equals: "2 本")
    }
}

extension NHShelfUITests {
    @MainActor func testMountedMetadataAndRecovery() {
        let app = launch(arguments: ["-MountTestBooks"])
        let first = app.buttons["第一卷"].firstMatch
        XCTAssertTrue(first.waitForExistence(timeout: 12))
        first.tap()
        hit("detail-more", in: app)
        hit("detail-folder-cover", in: app)
        hit("detail-more", in: app)
        hit("detail-file-labels", in: app)
        let title = app.textFields["edit-file-title"].firstMatch
        XCTAssertTrue(title.waitForExistence(timeout: 6))
        let artist = app.textFields["edit-artist"].firstMatch
        artist.tap()
        artist.typeText("Example")
        require(artist, key: "value", equals: "Example")
        hit("edit-file-clear", in: app)
        title.tap()
        title.typeText("First volume")
        require(title, key: "value", equals: "First volume")
        hit("edit-file-save", in: app)
        XCTAssertTrue(app.staticTexts["First volume"].firstMatch.waitForExistence(timeout: 6))
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(app.buttons["First volume"].firstMatch.waitForExistence(timeout: 6))
        hit("local-folders", in: app)
        hit("folder-more-海风书库", in: app)
        hit("rescan-海风书库", in: app)
        hit("mounted-海风书库", in: app)
        XCTAssertTrue(app.buttons["First volume"].firstMatch.waitForExistence(timeout: 6))
        app.buttons["First volume"].firstMatch.tap()
        hit("read-book", in: app)
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 7))
        hit("reader-close", in: app)
        hit("detail-more", in: app)
        hit("detail-file-labels", in: app)
        app.buttons["恢复原始名称和作者"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["第一卷"].firstMatch.waitForExistence(timeout: 6))
    }
}

extension NHShelfUITests {
    @MainActor func testLetteringEditsAndPanelZoom() {
        let app = launch(arguments: ["-TestPanels"])
        let page = element("reader-image-1", in: app)
        XCTAssertTrue(page.waitForExistence(timeout: 16))
        hit("reader-skip-guide", in: app)
        let caption = element("caption-0", in: app)
        XCTAssertTrue(caption.waitForExistence(timeout: 22))
        capture("阅读 · 气泡嵌字")
        XCTAssertEqual(caption.label, "阅读这本书")
        hit("reader-translation",in:app)
        let supplement = element("translate-supplement",in:app)
        require(supplement,key:"label",equals:"补识本页漏字")
        supplement.tap()
        XCTAssertTrue(supplement.waitForExistence(timeout:16))
        require(supplement,key:"label",equals:"返回首次识别")
        XCTAssertTrue(element("translate-bubble-0",in:app).exists)
        supplement.tap()
        require(supplement,key:"label",equals:"补识本页漏字")
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(caption.wait(for:\.isHittable,toEqual:true,timeout:8))
        XCTAssertEqual(caption.label,"阅读这本书")
        caption.press(forDuration: 0.62)
        XCTAssertFalse(element("bubble-source", in: app).exists)
        XCTAssertTrue(caption.isHittable)
        caption.tap()
        XCTAssertTrue(element("bubble-source", in: app).waitForExistence(timeout: 6))
        capture("阅读 · 校正原文")
        require(element("bubble-translation", in: app), key: "label", equals: "阅读这本书")
        hit("bubble-translate", in: app)
        XCTAssertTrue(element("bubble-source", in: app).waitForNonExistence(timeout: 8))
        hit("reader-original", in: app)
        XCTAssertTrue(caption.waitForNonExistence(timeout: 6))
        capture("阅读 · 气泡原图")
        hit("reader-original", in: app)
        XCTAssertTrue(caption.waitForExistence(timeout: 6))
        hit("reader-settings", in: app)
        hit("reader-aids", in: app)
        toggle("reader-trim", in: app)
        toggle("reader-panels", in: app)
        capture("阅读 · 画面辅助")
        back("画面与阅读辅助", in: app)
        app.buttons["完成"].firstMatch.tap()
        XCTAssertTrue(element("reader-settings", in: app).waitForExistence(timeout: 6))
        XCTAssertEqual(caption.frame.midX, app.frame.midX, accuracy: app.frame.width * 0.045)
        let width = page.frame.width
        page.coordinate(withNormalizedOffset: CGVector(dx: 0.26,dy: 0.29)).doubleTap()
        require(element("reader-page", in: app), key: "value", equals: "1 / 3")
        XCTAssertGreaterThan(page.frame.width, width * 1.45)
        let x = page.frame.minX
        app.typeKey(.rightArrow, modifierFlags: [])
        require(element("reader-page", in: app), key: "value", equals: "1 / 3")
        XCTAssertLessThan(page.frame.minX, x - width * 0.20)
        capture("阅读 · 第二格")
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.48,dy: 0.46)).doubleTap()
        require(element("reader-page", in: app), key: "value", equals: "1 / 3")
        XCTAssertEqual(page.frame.width, width, accuracy: 3)
        hit("reader-translation", in: app)
        XCTAssertTrue(element("translate-select",in:app).waitForExistence(timeout:6))
        XCTAssertFalse(supplement.exists,"保留已做的单段校正")
        hit("translate-select", in: app)
        let region = element("bubble-region", in: app)
        XCTAssertTrue(region.waitForExistence(timeout: 8))
        // Form exposes its padded row to accessibility. Start the actual
        // drag on the 2:3 image, including on a short tablet sheet.
        let distance = min(region.frame.width,(region.frame.height - 30) * 2/3) * 0.38 / region.frame.width
        region.coordinate(withNormalizedOffset: CGVector(dx: 0.5-distance,dy: 0.53)).press(forDuration: 0.15,
            thenDragTo: region.coordinate(withNormalizedOffset: CGVector(dx: 0.5+distance,dy: 0.76)))
        capture("阅读 · 手动选区")
        XCTAssertTrue(element("bubble-recognize", in: app).isEnabled)
        hit("bubble-recognize", in: app)
        require(element("bubble-source", in: app), key: "value", equals: "閱讀這本書")
        capture("阅读 · 框选重识")
        app.buttons["关闭"].firstMatch.tap()
        app.buttons["完成"].firstMatch.tap()
        hit("reader-close", in: app)
        app.buttons["月下读书"].firstMatch.tap()
        hit("read-book", in: app)
        XCTAssertTrue(page.waitForExistence(timeout: 6))
        XCTAssertFalse(element("reader-guide", in: app).exists)
    }
}

extension NHShelfUITests {
    @MainActor func testPartialDownloadAndCheck() {
        let app = launch()
        hit("resume-sample-0", in: app)
        require(element("reader-page", in: app), key: "value", equals: "2 / 4")
        hit("reader-actions", in: app)
        let save = app.buttons["从当前页离线保存到结尾"].firstMatch
        XCTAssertTrue(save.waitForExistence(timeout: 6))
        save.tap()
        hit("reader-close", in: app)
        openTab("下载", in: app)
        let saved = element("local-sample-0", in: app)
        XCTAssertTrue(saved.waitForExistence(timeout: 12))
        XCTAssertTrue(saved.label.contains("第 2–4 页"))
        capture("下载 · 部分离线")
        app.terminate()
        let next = launch(reset: false)
        hit("local-sample-0", in: next)
        require(element("reader-page", in: next), key: "value", equals: "2 / 4")
        XCTAssertTrue(element("reader-image-2", in: next).waitForExistence(timeout: 8))
        hit("reader-close", in: next)
        hit("local-menu-sample-0", in: next)
        XCTAssertFalse(next.buttons["导出 CBZ"].firstMatch.exists)
        next.buttons["补全整本"].firstMatch.tap()
        let complete = element("local-sample-0", in: next)
        let goal = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label CONTAINS %@", "完整离线"), object: complete)
        XCTAssertEqual(XCTWaiter.wait(for: [goal], timeout: 10),.completed)
        hit("local-menu-sample-0", in: next)
        next.buttons["检查离线页面"].firstMatch.tap()
        XCTAssertTrue(next.staticTexts["全部 4 页已通过校验"].firstMatch.waitForExistence(timeout: 8))
        capture("下载 · 检查页面")
        next.buttons["好"].firstMatch.tap()
        hit("local-menu-sample-0", in: next)
        XCTAssertTrue(next.buttons["导出 CBZ"].firstMatch.waitForExistence(timeout: 5))
    }
}

extension NHShelfUITests {
    @MainActor func testGlobalPrivacyAndResume() {
        let app = launch()
        XCTAssertTrue(element("resume-sample-0", in: app).waitForExistence(timeout: 9))
        hit("discover-tags", in: app)
        XCTAssertTrue(element("directory-tag-201", in: app).waitForExistence(timeout: 9))
        openTab("我的", in: app)
        let account = element("preferences-account", in: app)
        XCTAssertTrue(account.waitForExistence(timeout: 6))
        account.press(forDuration: 0.92)
        app.buttons["开启隐私模式"].firstMatch.tap()
        XCTAssertTrue(element("exit-private", in: app).waitForExistence(timeout: 6))
        openTab("发现", in: app)
        XCTAssertTrue(element("book-sample-1", in: app).waitForExistence(timeout: 8))
        XCTAssertFalse(element("continue-sample-0", in: app).exists)
        XCTAssertFalse(element("resume-sample-0", in: app).exists)
        XCTAssertFalse(element("directory-tag-201", in: app).exists)
        capture("隐私 · 隐藏续读")
        openTab("书架", in: app)
        hit("shelf-sort", in: app)
        XCTAssertTrue(app.buttons["标题"].firstMatch.waitForExistence(timeout: 6))
        XCTAssertFalse(app.buttons["进度"].firstMatch.exists)
        app.buttons["标题"].firstMatch.tap()
        hit("layout-options", in: app)
        hit("shelf-lists", in: app)
        XCTAssertTrue(app.staticTexts["智能书单"].firstMatch.waitForExistence(timeout: 6))
        XCTAssertTrue(app.staticTexts["完整离线"].firstMatch.exists || app.buttons["完整离线"].firstMatch.exists)
        for title in ["已读八成","收藏未读","多次读完","近 7 天导入"] {
            XCTAssertFalse(app.staticTexts[title].firstMatch.exists || app.buttons[title].firstMatch.exists)
        }
        capture("隐私 · 书单")
        openTab("我的", in: app)
        hit("preferences-privacy", in: app)
        require(app.switches["global-private"].firstMatch, key: "value", equals: "1")
        toggle("exit-private-next", in: app)
        toggle("hide-hint-titles", in: app)
        capture("隐私 · 记录与偏好")
        hit("privacy-lock", in: app)
        XCTAssertTrue(element("enable-device-lock", in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(app.switches["cover-switcher"].firstMatch.isEnabled)
        back("应用锁与后台遮盖", in: app)
        back("隐私与记录", in: app)
        app.terminate()
        let reopened = launch(reset: false)
        openTab("发现", in: reopened)
        hit("resume-sample-0", in: reopened)
        require(element("reader-page", in: reopened), key: "value", equals: "2 / 4")
        hit("reader-close", in: reopened)
    }

    @MainActor private func cancelAuthentication(_ app: XCUIApplication) {
        let title = element("lock-title", in: app)
        if !title.waitForExistence(timeout: 2.5) {
            // The real system password sheet is hosted by a system process.
            // Only cancel it. The fixture has no passcode or biometric keys.
            let cancelLabels = NSPredicate(format: "label IN %@", ["关闭","取消","Close","Cancel"])
            let system = XCUIApplication(bundleIdentifier: "com.apple.springboard")
            let cancel = system.buttons.matching(cancelLabels).firstMatch
            // The passcode sheet moves up as its keyboard appears on iPad.
            // Only tap a named cancel control once its position has settled.
            let deadline = Date().addingTimeInterval(8)
            var previous = CGRect.null
            var stationarySince = Date()
            while Date() < deadline && !title.exists {
                if cancel.exists && cancel.isHittable {
                    let frame = cancel.frame
                    if frame != previous {
                        previous = frame
                        stationarySince = Date()
                    } else if !frame.isEmpty && Date().timeIntervalSince(stationarySince) >= 0.6 {
                        cancel.tap()
                        break
                    }
                } else {
                    previous = .null
                }
                RunLoop.current.run(until: Date().addingTimeInterval(0.15))
            }
        }
        XCTAssertTrue(title.waitForExistence(timeout: 6))
    }

    @MainActor func testLockedAtLargestSize() throws {
        let app = launch(dark: true, arguments: ["-TestLocked","-OpenTestCBZ","-UIPreferredContentSizeCategoryName",
                                                "UICTContentSizeCategoryAccessibilityXXXL"])
        cancelAuthentication(app)
        let unlock = element("unlock-library", in: app)
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        for side in [UIDeviceOrientation.portrait,.landscapeLeft,.portrait] {
            if device.orientation != side { device.orientation = side }
            XCTAssertTrue(unlock.wait(for: \.isEnabled, toEqual: true, timeout: 5))
            if side.isLandscape { capture("隐私 · 横屏最大字号") }
            XCTAssertTrue(unlock.wait(for: \.isHittable, toEqual: true, timeout: 3))
            XCTAssertTrue(app.frame.contains(unlock.frame), "Access to unlock \(unlock.frame) within \(app.frame)")
            XCTAssertGreaterThanOrEqual(unlock.frame.height,44)
            let title = element("lock-title",in:app)
            let problem = element("lock-issue",in:app)
            XCTAssertEqual(title.label,"NHshelf 已锁定")
            XCTAssertTrue(problem.label.contains("设备密码"))
            XCTAssertTrue(app.frame.contains(title.frame.union(problem.frame)))
            XCTAssertLessThanOrEqual(problem.frame.maxY,unlock.frame.minY+1)
            try app.performAccessibilityAudit(for: .textClipped)
            XCTAssertFalse(app.staticTexts["海边来信"].firstMatch.exists)
            XCTAssertFalse(element("reader-image-1", in: app).exists)
            XCTAssertFalse(element("continue-sample-0", in: app).exists)
        }
        unlock.tap()
        _ = element("lock-title", in: app).waitForNonExistence(timeout: 3)
        cancelAuthentication(app)
        XCTAssertFalse(element("reader-page", in: app).exists)
    }

    @MainActor func testLockedColdLaunch() {
        let app = launch(arguments: ["-TestLocked","-OpenTestCBZ"])
        cancelAuthentication(app)
        let unlock = element("unlock-library", in: app)
        XCTAssertTrue(unlock.waitForExistence(timeout: 6) && unlock.isEnabled)
        for name in ["continue-sample-0","reader-page","book-sample-1","preferences-account"] {
            XCTAssertFalse(element(name, in: app).exists)
        }
        XCTAssertFalse(app.staticTexts["海边来信"].firstMatch.exists)
        capture("隐私 · 启动锁屏")
        unlock.tap()
        _ = element("lock-title", in: app).waitForNonExistence(timeout: 3)
        cancelAuthentication(app)
        XCTAssertFalse(element("reader-page", in: app).exists)
        app.terminate()
        let reopened = launch(reset: false)
        cancelAuthentication(reopened)
        XCTAssertFalse(element("resume-sample-0", in: reopened).exists)
    }
}


extension NHShelfUITests {
    @MainActor func testBackupVerificationAndPreview() {
        let app = launch(arguments: ["-OpenTestCBZ"])
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 12))
        hit("reader-close", in: app)
        openTab("我的", in: app)
        hit("preferences-account", in: app)
        hit("portable-library", in: app)
        XCTAssertFalse(element("backup-verified", in: app).exists)
        hit("backup-verify-local", in: app)
        XCTAssertTrue(element("backup-verified", in: app).waitForExistence(timeout: 10))
        capture("备份 · 只读校验")
        hit("backup-preview-local", in: app)
        let button = element("confirm-restore",in: app)
        XCTAssertTrue(button.waitForExistence(timeout: 10))
        XCTAssertTrue(app.navigationBars["恢复预览"].firstMatch.waitForExistence(timeout: 6))
        XCTAssertTrue(button.isHittable)
        require(element("restore-owner",in:app),key:"value",equals:"演示书库")
        capture("备份 · 恢复预览")
        let warning = element("restore-affected-records",in:app)
        for _ in 0..<3 where !warning.isHittable { app.swipeUp(velocity:.slow) }
        XCTAssertTrue(warning.isHittable)
        XCTAssertTrue(warning.label.contains("书签") && warning.label.contains("本机副本保留"))
        XCTAssertTrue(button.isHittable)
        // Closing this first preview must not activate the replacement.
        hit("restore-dismiss",in:app)
        XCTAssertTrue(button.waitForNonExistence(timeout: 6))
        hit("backup-verify-local",in:app)
        XCTAssertTrue(element("backup-verified",in:app).waitForExistence(timeout: 10))
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format:"label CONTAINS '已校验 1 / 1'")).firstMatch.exists)
        hit("backup-preview-local",in:app)
        XCTAssertTrue(button.waitForExistence(timeout: 10))
        button.tap()
        XCTAssertTrue(app.buttons["确认替换"].firstMatch.waitForExistence(timeout: 5))
        app.buttons["确认替换"].firstMatch.tap()
        XCTAssertTrue(button.waitForNonExistence(timeout: 10))
        openTab("书架", in: app)
        app.buttons["本机"].firstMatch.tap()
        XCTAssertTrue(app.buttons["海边来信"].firstMatch.waitForExistence(timeout: 8))
        app.buttons["海边来信"].firstMatch.tap()
        hit("read-book", in: app)
        XCTAssertTrue(element("reader-image-1", in: app).waitForExistence(timeout: 8))
    }
}


extension NHShelfUITests {
    @MainActor func testSyncSetup() {
        let app = launch()
        openTab("我的",in: app)
        hit("preferences-account",in: app)
        hit("preferences-sync",in: app)
        let picker = app.segmentedControls["sync-mode"].firstMatch
        XCTAssertTrue(picker.waitForExistence(timeout: 6))
        XCTAssertTrue(picker.buttons["创建"].firstMatch.isSelected)
        XCTAssertTrue(element("sync-choose",in: app).isEnabled)
        toggle("sync-history",in: app)
        capture("接续 · 开启说明")
        picker.buttons["加入"].firstMatch.tap()
        XCTAssertTrue(element("sync-join-code",in: app).waitForExistence(timeout: 6))
        XCTAssertFalse(element("sync-choose",in: app).isEnabled)
        capture("接续 · 加入书库")
        back("设备间同步",in: app)
        XCTAssertTrue(element("portable-library",in: app).exists)
    }
}


extension NHShelfUITests {
    @MainActor func testAdaptiveDetailAndKeyboardSearch() {
        let app = launch()
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        XCTAssertTrue(element("resume-sample-0",in:app).waitForExistence(timeout:9))
        let tablet = app.frame.width > 680
        if tablet {
            let hide = app.buttons["ToggleSidebar"].firstMatch
            if hide.isHittable { hide.tap() }
        }
        app.typeKey("f",modifierFlags: .command)
        XCTAssertTrue(element("browse-tags",in:app).waitForExistence(timeout:6))
        let field = app.searchFields.firstMatch
        field.tap()
        field.typeText("3")
        require(field,key:"value",equals:"3")
        field.typeKey(.leftArrow,modifierFlags: [])
        field.typeText("1")
        require(field,key:"value",equals:"13")
        XCTAssertFalse(element("read-book",in:app).exists)
        if app.buttons["取消"].firstMatch.exists { app.buttons["取消"].firstMatch.tap() }
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(element("continue-sample-0",in:app).waitForExistence(timeout:8))
        device.orientation = .landscapeLeft
        if tablet {
            let hide = app.buttons["ToggleSidebar"].firstMatch
            if hide.isHittable { hide.tap() }
            XCTAssertTrue(app.buttons["ToggleSideBar"].firstMatch.wait(for: \.isHittable,toEqual:true,timeout:6))
        }
        let card = element("continue-sample-0",in:app)
        XCTAssertTrue(card.wait(for: \.isHittable,toEqual:true,timeout:8))
        XCTAssertGreaterThan(app.frame.width,app.frame.height)
        hit("continue-sample-0",in:app)
        let read = element("read-book",in:app)
        XCTAssertTrue(read.waitForExistence(timeout:8))
        if tablet {
            let close = element("close-detail",in:app)
            XCTAssertTrue(close.waitForExistence(timeout:6))
            XCTAssertTrue(element("resume-sample-0",in:app).isHittable)
            let second = element("book-sample-1",in:app)
            XCTAssertTrue(second.waitForExistence(timeout:5))
            let origin = second.frame
            second.tap()
            require(read,key:"label",equals:"阅读")
            XCTAssertEqual(second.frame.minY,origin.minY,accuracy:3)
            XCTAssertEqual(second.frame.minX,origin.minX,accuracy:3)
            capture("横屏 · 详情布局")
            XCTAssertTrue(close.wait(for: \.isHittable,toEqual:true,timeout:6))
            XCTAssertTrue(element("search",in:app).wait(for: \.isHittable,toEqual:true,timeout:6))
            for inner in [close,element("search",in:app)] {
                for tab in ["发现","探索","书架","下载","我的"] {
                    let barButton = app.buttons[tab].firstMatch
                    XCTAssertFalse(inner.frame.intersects(barButton.frame), "Must not overlap the tab strip.")
                }
            }
            let sidebar = app.buttons["ToggleSideBar"].firstMatch
            XCTAssertTrue(sidebar.isHittable)
            sidebar.tap()
            require(read,key:"label",equals:"阅读")
            capture("宽屏 · 原生侧栏")
            let collapse = app.buttons["ToggleSidebar"].firstMatch
            XCTAssertTrue(collapse.wait(for: \.isHittable,toEqual:true,timeout:8))
            collapse.tap()
            XCTAssertTrue(second.wait(for: \.isHittable,toEqual:true,timeout:8))
            require(read,key:"label",equals:"阅读")
            device.orientation = .portrait
            require(read,key:"label",equals:"阅读")
            XCTAssertFalse(element("resume-sample-0",in:app).isHittable)
            device.orientation = .landscapeLeft
            XCTAssertTrue(second.waitForExistence(timeout:6))
            hit("continue-sample-0",in:app)
            require(read,key:"label",equals:"继续阅读")
        } else {
            XCTAssertFalse(element("close-detail",in:app).exists)
            XCTAssertFalse(element("resume-sample-0",in:app).isHittable)
            capture("横屏 · 详情布局")
            checkShortDetail(app)
        }
        read.tap()
        let number = element("reader-page",in:app)
        require(number,key:"value",equals:"2–3 / 4")
        capture("横屏 · 阅读安全区")
        device.orientation = .portrait
        require(number,key:"value",equals:"2 / 4")
        hit("reader-close",in:app)
        if tablet {
            hit("close-detail",in:app)
            XCTAssertTrue(element("close-detail",in:app).waitForNonExistence(timeout:6))
            XCTAssertTrue(element("resume-sample-0",in:app).wait(for: \.isHittable,toEqual:true,timeout:6))
        }
    }

    @MainActor func testSettingsSearchAndRecent() {
        let app = launch()
        openTab("我的",in: app)
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout:6))
        do {
            let origin = field.frame
            field.tap()
            field.typeText("面容")
            XCTAssertTrue(element("settings-result-privacy", in:app).waitForExistence(timeout:6))
            let close = app.buttons["关闭"].firstMatch
            XCTAssertTrue(close.wait(for: \.isHittable, toEqual: true, timeout: 6))
            XCTAssertTrue(field.buttons["清除文本"].firstMatch.isHittable)
            XCTAssertLessThanOrEqual(field.frame.maxX, close.frame.minX)
            XCTAssertEqual(close.frame.maxX, origin.maxX, accuracy: 1)
            XCTAssertEqual(close.frame.midY, field.frame.midY, accuracy: 1)
            XCTAssertGreaterThanOrEqual(close.frame.width,44)
            XCTAssertGreaterThanOrEqual(close.frame.height,44)
            close.tap()
            XCTAssertTrue(element("preferences-account", in:app).wait(for: \.isHittable, toEqual: true, timeout: 6))
            XCTAssertFalse(element("settings-result-privacy", in:app).exists)
            XCTAssertFalse(field.buttons["清除文本"].firstMatch.exists)
            XCTAssertEqual(field.frame, origin)
        }
        field.tap()
        field.typeText("面容")
        hit("settings-result-privacy", in:app)
        XCTAssertTrue(element("privacy-lock",in:app).waitForExistence(timeout:6))
        back("隐私与记录",in:app)
        let clear = field.buttons["清除文本"].firstMatch
        XCTAssertTrue(clear.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertEqual(field.value as? String, "面容")
        clear.tap()
        XCTAssertTrue(clear.waitForNonExistence(timeout: 3), "返回后首次点清除必须生效")
        XCTAssertNotEqual(field.value as? String, "面容")
        let recent = element("settings-recent-privacy",in:app)
        // A second tap in a focused, cleared field opens the system edit
        // menu on top of the "recent" heading.
        if !recent.waitForExistence(timeout: 1.5) { field.tap() }
        XCTAssertTrue(recent.waitForExistence(timeout:6))
        XCTAssertTrue(recent.isHittable)
        capture("我的 · 最近设置")
        field.typeText("预载")
        hit("settings-result-reading",in:app)
        XCTAssertTrue(element("reader-prefetch",in:app).waitForExistence(timeout:6))
        back("阅读与手势", in:app)
        for word in ["目录","挂载文件夹"] {
            XCTAssertTrue(clear.wait(for: \.isHittable, toEqual: true, timeout: 6))
            clear.tap()
            XCTAssertTrue(clear.waitForNonExistence(timeout: 3))
            if !recent.waitForExistence(timeout: 1.5) { field.tap() }
            XCTAssertTrue(recent.waitForExistence(timeout:6))
            field.typeText(word)
            let folder = element("settings-result-folders", in:app)
            XCTAssertTrue(folder.wait(for: \.isHittable, toEqual: true, timeout:6), word)
        }
        app.terminate()
        let large = launch(dark: true, arguments: ["-UIPreferredContentSizeCategoryName",
                                                  "UICTContentSizeCategoryAccessibilityXXXL"])
        openTab("我的", in: large)
        let search = large.searchFields.firstMatch
        let account = element("preferences-account", in: large)
        XCTAssertTrue(search.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertTrue(account.isHittable)
        XCTAssertLessThanOrEqual(search.frame.maxY, account.frame.minY + 1)
        XCTAssertEqual(search.placeholderValue, "搜索设置")
        XCTAssertGreaterThanOrEqual(search.frame.height, 88)
        let traits = UITraitCollection(preferredContentSizeCategory: .accessibilityExtraExtraExtraLarge)
        let body = UIFont.preferredFont(forTextStyle: .body, compatibleWith: traits)
        let width = ("搜索设置" as NSString).size(withAttributes: [.font: body]).width
        XCTAssertGreaterThanOrEqual(search.frame.width, width + 72)
        XCTAssertFalse(large.navigationBars.staticTexts["我的"].firstMatch.exists)
        capture("我的 · 最大辅助字号", grouped: true, clearHeader: true)
        let original = search.frame
        search.tap()
        search.typeText("锁")
        let close = large.buttons["关闭"].firstMatch
        XCTAssertTrue(close.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertTrue(element("settings-result-privacy", in: large).isHittable)
        XCTAssertGreaterThanOrEqual(close.frame.width, 44)
        XCTAssertGreaterThanOrEqual(close.frame.height, 44)
        XCTAssertLessThanOrEqual(search.frame.maxX, close.frame.minX)
        XCTAssertGreaterThanOrEqual(search.frame.width, body.pointSize + 88)
        XCTAssertEqual(close.frame.midY, search.frame.midY, accuracy: 2)
        XCTAssertEqual(close.frame.height, search.frame.height, accuracy: 2)
        XCTAssertTrue(large.frame.contains(close.frame))
        capture("我的 · 大字关闭")
        close.tap()
        XCTAssertTrue(account.wait(for: \.isHittable, toEqual: true, timeout: 6))
        XCTAssertEqual(search.frame, original)
        XCTAssertFalse(search.buttons["清除文本"].firstMatch.exists)
        let privacy = element("preferences-privacy", in: large)
        for _ in 0..<6 {
            if privacy.isHittable { break }
            large.swipeUp()
        }
        XCTAssertTrue(privacy.isHittable)
        XCTAssertGreaterThanOrEqual(privacy.frame.height, 44)
        capture("我的 · 大字末行", grouped: true, clearHeader: true)
        privacy.tap()
        XCTAssertTrue(element("privacy-lock", in: large).waitForExistence(timeout: 6))
    }

    @MainActor func testTabReturnAndShortcut() {
        let app = launch(arguments: ["-TestLargeShelf"])
        let first = element("book-site-1",in:app)
        let book = element("book-site-300",in:app)
        XCTAssertTrue(book.wait(for: \.isHittable, toEqual: true, timeout: 12))
        XCTAssertFalse(first.isHittable)
        openTab("书架",in:app)
        XCTAssertTrue(first.wait(for: \.isHittable, toEqual: true, timeout: 6))
        let tab = app.tabBars.buttons["书架"].firstMatch
        let button = tab.exists ? tab : app.buttons["书架"].firstMatch
        button.press(forDuration:0.95)
        XCTAssertTrue(app.buttons["我的书单"].firstMatch.waitForExistence(timeout:6))
        capture("导航 · 书架快捷菜单")
        app.buttons["我的书单"].firstMatch.tap()
        XCTAssertTrue(app.navigationBars["书单"].firstMatch.waitForExistence(timeout:6))
    }
}


extension NHShelfUITests {
    @MainActor func testWideShelfSelection() {
        let app = launch(arguments: ["-TestLargeShelf","-TestWideShelf"])
        let device = XCUIDevice.shared
        defer { device.orientation = .portrait }
        let first = element("book-sample-0",in:app)
        let second = element("book-sample-1",in:app)
        XCTAssertTrue(first.wait(for: \.isHittable,toEqual:true,timeout:12))
        let pad = app.frame.width > 680
        device.orientation = .landscapeLeft
        if pad, app.buttons["ToggleSidebar"].firstMatch.isHittable { app.buttons["ToggleSidebar"].firstMatch.tap() }
        XCTAssertTrue(first.wait(for: \.isHittable,toEqual:true,timeout:10))
        let before = first.frame
        first.tap()
        let read = element("read-book",in:app)
        XCTAssertTrue(read.waitForExistence(timeout:8))
        let close = element("close-detail",in:app)
        if pad {
            XCTAssertTrue(close.wait(for: \.isHittable,toEqual:true,timeout:10))
            XCTAssertTrue(second.wait(for: \.isHittable,toEqual:true,timeout:10))
            let anchor = second.frame
            require(element("detail-title",in:app),key:"label",equals:"潮汐来信")
            capture("宽屏 · 书架详情")
            second.tap()
            require(element("detail-title",in:app),key:"label",equals:"赤色轨道")
            XCTAssertEqual(second.frame.minY,anchor.minY,accuracy:3)
            XCTAssertEqual(second.frame.minX,anchor.minX,accuracy:3)
            XCTAssertTrue(element("layout-options",in:app).isHittable)
            XCTAssertTrue(element("select-books",in:app).isHittable)
            close.tap()
        } else {
            XCTAssertFalse(close.exists)
            app.navigationBars.firstMatch.buttons.firstMatch.tap()
        }
        XCTAssertTrue(first.wait(for: \.isHittable,toEqual:true,timeout:10))
        XCTAssertEqual(first.frame.minY,before.minY,accuracy:4)
        XCTAssertEqual(first.frame.minX,before.minX,accuracy:4)
        device.orientation = .portrait
        XCTAssertTrue(first.wait(for: \.isHittable,toEqual:true,timeout:10))
    }
}

