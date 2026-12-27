// Appended to the UI test source only for a disposable system-settings run.
// Require both an exact UDID and the real system accessibility state.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    /// Drive the software keyboard by tapping its keys, without injecting
    /// text or sending hardware shortcuts. Runs only on the fresh device
    /// checked by testSystemReduceMotion, before changing any settings.
    @MainActor private func touchOnly() {
        let app = launch()
        defer { app.terminate() }
        let keyboard = app.keyboards.firstMatch
        func key(_ labels: [String]) -> XCUIElement {
            let matches = NSPredicate(format:"label IN %@ OR identifier IN %@", labels, labels)
            return keyboard.descendants(matching:.any).matching(matches).firstMatch
        }
        func press(_ labels: [String]) {
            let item = key(labels)
            guard item.wait(for:\.isHittable,toEqual:true,timeout:4) else {
                capture("Picker-Keys")
                return XCTFail("未显示屏幕按键 " + labels.joined(separator:"、"))
            }
            item.tap()
        }
        hit("search", in:app)
        let lookup = app.searchFields.firstMatch
        XCTAssertTrue(lookup.wait(for:\.isHittable,toEqual:true,timeout:6))
        if !keyboard.waitForExistence(timeout:2) { lookup.tap() }
        XCTAssertTrue(keyboard.waitForExistence(timeout:5))
        XCTAssertLessThan(lookup.frame.maxY,keyboard.frame.minY)
        // The first keyboard on a fresh simulator can be covered by the
        // QuickPath introduction. Only dismiss this exact keyboard tip.
        // On iOS 27 the tip is exposed beside the keyboard, not inside it.
        let tip = app.buttons["Continue"].firstMatch
        let explanation = app.staticTexts.matching(
            NSPredicate(format:"label BEGINSWITH %@", "Speed up your typing")).firstMatch
        if explanation.waitForExistence(timeout:4), tip.wait(for:\.isHittable,toEqual:true,timeout:3) {
            tip.tap()
            XCTAssertTrue(tip.waitForNonExistence(timeout:5))
        }
        let digit = key(["1"])
        if !digit.exists || !digit.isHittable { press(["more","123","More","数字","数字和标点符号"]) }
        press(["1"])
        require(lookup,key:"value",equals:"1")
        capture("Motion-TouchSearch")
        press(["搜索","Search","search","return","换行"])
        let read = element("read-book",in:app)
        XCTAssertTrue(read.wait(for:\.isHittable,toEqual:true,timeout:8))
        XCTAssertTrue(keyboard.waitForNonExistence(timeout:6))
        require(element("detail-title",in:app),key:"label",equals:"潮汐来信")
        read.tap()
        let page = element("reader-page",in:app)
        require(page,key:"value",equals:"2 / 4")
        app.swipeLeft()
        require(page,key:"value",equals:"3 / 4")
        XCTAssertFalse(keyboard.exists)
        capture("Motion-TouchRead")
        app.swipeRight()
        require(page,key:"value",equals:"2 / 4")
        hit("reader-close",in:app)
        XCTAssertTrue(read.wait(for:\.isHittable,toEqual:true,timeout:6))
        openTab("我的",in:app)
        let account = element("preferences-account",in:app)
        let field = app.searchFields.firstMatch
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(field.isHittable)
        let header = field.frame
        let original = account.frame
        field.tap()
        XCTAssertTrue(keyboard.waitForExistence(timeout:6))
        press(["i","I"])
        press(["d","D"])
        let privacy = element("settings-result-privacy",in:app)
        XCTAssertTrue(privacy.wait(for:\.isHittable,toEqual:true,timeout:5))
        XCTAssertLessThanOrEqual(privacy.frame.maxY, keyboard.frame.minY)
        capture("Motion-TouchSettings")
        let close = app.buttons["关闭"].firstMatch
        XCTAssertTrue(close.wait(for:\.isHittable,toEqual:true,timeout:4))
        XCTAssertLessThanOrEqual(field.frame.maxX,close.frame.minX)
        close.tap()
        XCTAssertTrue(keyboard.waitForNonExistence(timeout:5))
        if privacy.exists { capture("Picker-AfterClose") }
        XCTAssertFalse(privacy.exists)
        XCTAssertFalse(field.buttons["清除文本"].firstMatch.exists)
        XCTAssertEqual(field.placeholderValue, "搜索设置")
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:5))
        XCTAssertEqual(field.frame,header)
        XCTAssertEqual(account.frame,original)
        XCTAssertTrue(element("preferences-privacy",in:app).isHittable)
        XCTAssertTrue(element("preferences-version",in:app).exists)
        XCTAssertFalse(app.navigationBars.staticTexts["我的"].firstMatch.exists)
        capture("Motion-TouchReturn",grouped:true,clearHeader:true)
        print("MOTION PASSED touch")
    }

    @MainActor func testSystemReduceMotion() throws {
        continueAfterFailure = false
        guard ProcessInfo.processInfo.environment["SIMULATOR_UDID"]?.uppercased() == "PROBE_MOTION_UDID" else {
            return XCTFail("只允许本轮脚本刚创建的模拟器")
        }
        touchOnly()
        let prefs = XCUIApplication(bundleIdentifier:"com.apple.Preferences")
        prefs.launchArguments = ["-AppleLanguages","(en)","-AppleLocale","en_US"]
        prefs.launch()
        func open(_ label: String, _ alternate: String) {
            let match = NSPredicate(format:"label ==[c] %@ OR label == %@", label, alternate)
            let row = prefs.descendants(matching:.any).matching(match).firstMatch
            if !row.wait(for:\.isHittable,toEqual:true,timeout:4) {
                for _ in 0..<3 where !row.isHittable {
                    let x = (label == "Accessibility" || UIDevice.current.userInterfaceIdiom != .pad) ? 0.19 : 0.65
                    let start = prefs.coordinate(withNormalizedOffset:CGVector(dx:x,dy:0.77))
                    start.press(forDuration:0.1,thenDragTo:start.withOffset(CGVector(dx:0,dy:-248)),
                                withVelocity:.slow,thenHoldForDuration:0.1)
                }
            }
            XCTAssertTrue(row.isHittable, label)
            row.tap()
        }
        func enable(_ name: String, _ alternate: String) {
            let match = NSPredicate(format:"label ==[c] %@ OR label == %@", name,alternate)
            let toggle = prefs.switches.matching(match).firstMatch
            XCTAssertTrue(toggle.wait(for:\.isHittable,toEqual:true,timeout:5),name)
            if toggle.value as? String == "0" {
                // Settings exposes the whole row as a switch. Its label
                // does not toggle it, so hit the trailing native control.
                let inset = min(32, toggle.frame.width/2)
                toggle.coordinate(withNormalizedOffset:CGVector(dx:1,dy:0.5))
                    .withOffset(CGVector(dx:-inset,dy:0)).tap()
            }
            if toggle.value as? String != "1" { capture("Picker-Switch") }
            require(toggle,key:"value",equals:"1")
        }
        open("Accessibility","辅助功能")
        open("Display & Text Size","显示与文字大小")
        enable("Increase Contrast","增强对比度")
        enable("Reduce Transparency","降低透明度")
        let settingsBack = prefs.navigationBars.buttons.matching(
            NSPredicate(format:"label IN %@",["Accessibility","辅助功能","Back","返回"])).firstMatch
        XCTAssertTrue(settingsBack.wait(for:\.isHittable,toEqual:true,timeout:5))
        settingsBack.tap()
        open("Motion","动态效果")
        enable("Reduce Motion","减弱动态效果")
        prefs.terminate()
        let app = launch(arguments:["-TestHundred"])
        XCTAssertTrue(UIAccessibility.isReduceMotionEnabled)
        XCTAssertTrue(UIAccessibility.isDarkerSystemColorsEnabled)
        XCTAssertTrue(UIAccessibility.isReduceTransparencyEnabled)
        print("MOTION PASSED system")
        let card = element("continue-sample-1",in:app)
        let resume = element("resume-sample-1",in:app)
        XCTAssertTrue(card.wait(for:\.isHittable,toEqual:true,timeout:8))
        XCTAssertTrue(resume.isHittable)
        capture("Motion-Continue")
        let start = card.frame
        card.tap()
        hit("preview-strip-1",in:app)
        XCTAssertTrue(element("reader-image-1",in:app).waitForExistence(timeout:8))
        XCTAssertTrue(element("reader-confirm",in:app).isHittable)
        capture("Motion-Preview")
        hit("reader-close",in:app)
        app.navigationBars.firstMatch.buttons.firstMatch.tap()
        XCTAssertTrue(resume.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertEqual(start.minX,card.frame.minX,accuracy:3)
        XCTAssertEqual(start.minY,card.frame.minY,accuracy:3)
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        resume.tap()
        let number = element("reader-page",in:app)
        require(number,key:"value",equals:"68 / 100")
        app.typeKey(.rightArrow,modifierFlags:[])
        require(number,key:"value",equals:"69 / 100")
        XCTAssertTrue(element("reader-image-69",in:app).waitForExistence(timeout:8))
        capture("Motion-Reader")
        hit("reader-close",in:app)
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 69 页")
        print("MOTION PASSED reading")
        app.terminate()

        let deck = launch()
        openTab("探索",in:deck)
        let cover = element("explore-cover",in:deck)
        let action = element("explore-read",in:deck)
        XCTAssertTrue(cover.wait(for:\.isHittable,toEqual:true,timeout:7))
        XCTAssertTrue(action.isHittable)
        let y = action.frame.midY
        for (index,id) in [10,11,10,11].enumerated() {
            if index.isMultiple(of:2) { cover.swipeLeft() } else { cover.swipeRight() }
            XCTAssertTrue(element("heart-sample-\(id)",in:deck).waitForExistence(timeout:6))
            XCTAssertTrue(action.isHittable)
            XCTAssertEqual(y,action.frame.midY,accuracy:3)
        }
        XCTAssertTrue(UIAccessibility.isReduceMotionEnabled)
        XCTAssertTrue(UIAccessibility.isDarkerSystemColorsEnabled)
        XCTAssertTrue(UIAccessibility.isReduceTransparencyEnabled)
        capture("Motion-Explore")
        hit("explore-later",in:deck)
        require(element("explore-later",in:deck),key:"label",equals:"已加入")
        openTab("书架",in:deck)
        deck.buttons["待读"].firstMatch.tap()
        XCTAssertTrue(element("book-sample-11",in:deck).waitForExistence(timeout:5))
        print("MOTION PASSED explore")

        openTab("我的",in:deck)
        let field = deck.searchFields.firstMatch
        let last = element("preferences-privacy",in:deck)
        let version = element("preferences-version",in:deck)
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(last.isHittable && version.exists)
        XCTAssertLessThanOrEqual(last.frame.maxY,version.frame.minY + 1)
        XCTAssertFalse(deck.navigationBars.staticTexts["我的"].firstMatch.exists)
        capture("Motion-Profile",grouped:true,clearHeader:true)
        field.tap()
        field.typeText("面容")
        hit("settings-result-privacy",in:deck)
        XCTAssertTrue(element("privacy-lock",in:deck).waitForExistence(timeout:6))
        back("隐私与记录",in:deck)
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(UIAccessibility.isReduceMotionEnabled)
        print("MOTION PASSED profile")
    }
}
#endif
