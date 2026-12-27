// Injected only in the UI test bundle of an isolated iPad simulator.
// This never touches the multitasking configuration of a shared device.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    @MainActor private func enableWindows() throws {
        continueAfterFailure = false
        guard ProcessInfo.processInfo.environment["SIMULATOR_UDID"]?.uppercased()=="PROBE_WINDOW_UDID",
              UIDevice.current.userInterfaceIdiom == .pad else {
            return XCTFail("本测试只接受脚本刚创建的临时 iPad")
        }
        XCUIDevice.shared.orientation = .landscapeLeft
        let prefs = XCUIApplication(bundleIdentifier:"com.apple.Preferences")
        prefs.launchArguments = ["-AppleLanguages","(en)","-AppleLocale","en_US"]
        prefs.launch()
        func row(_ english:String, _ chinese:String) -> XCUIElement {
            let value = NSPredicate(format:"label ==[c] %@ OR label == %@",english,chinese)
            return prefs.descendants(matching:.any).matching(value).firstMatch
        }
        let multitasking = row("Multitasking & Gestures","多任务与手势")
        capture("Probe-Settings")
        if !multitasking.waitForExistence(timeout:5) || !multitasking.isHittable {
            for _ in 0..<3 where !multitasking.isHittable {
                let start = prefs.coordinate(withNormalizedOffset:CGVector(dx:0.14,dy:0.80))
                start.press(forDuration:0.1,thenDragTo:start.withOffset(CGVector(dx:0,dy:-279)),withVelocity:.slow,thenHoldForDuration:0.15)
            }
        }
        XCTAssertTrue(multitasking.isHittable)
        multitasking.tap()
        let windowed = row("Windowed Apps","窗口化 App")
        let available = windowed.wait(for:\.isHittable,toEqual:true,timeout:6)
        capture("Probe-Multitasking")
        XCTAssertTrue(available)
        if !windowed.isSelected { windowed.tap() }
        capture("Probe-Enabled")
        prefs.terminate()
    }

    // The application exposes a local (0,0) origin. After resizing,
    // the actual system corner moves with the centered window.
    @MainActor private func resizeWindow(_ app:XCUIApplication, _ width: CGFloat, _ height: CGFloat) {
        let window = app.windows.firstMatch
        let frame = window.frame
        let grab = window.coordinate(withNormalizedOffset:CGVector(dx:1,dy:1))
            .withOffset(CGVector(dx:-7,dy:-7))
        let dx = (width-frame.width) / (width > frame.width && frame.minX > 10 ? 2 : 1)
        let dy = (height-frame.height) / (height > frame.height && frame.minY > 10 ? 2 : 1)
        print("NH_WINDOW_RESIZE",frame,"target",width,height,"delta",dx,dy)
        grab.press(forDuration:0.23,thenDragTo:grab.withOffset(CGVector(dx:dx,dy:dy)),
                   withVelocity:.slow,thenHoldForDuration:0.25)
    }

    @MainActor func testResizableWindow() throws {
        try checkWindow(touchOnly:false)
    }

    @MainActor func testTouchWindow() throws {
        try checkWindow(touchOnly:true)
    }

    @MainActor private func checkWindow(touchOnly:Bool) throws {
        try enableWindows()
        let app = launch(arguments:["-TestHundred"])
        XCUIDevice.shared.orientation = .landscapeLeft
        let sidebar = app.buttons["ToggleSidebar"].firstMatch
        if sidebar.isHittable { sidebar.tap() }
        func ready(_ key:String, file:StaticString = #filePath, line:UInt = #line) -> XCUIElement {
            let item = element(key,in:app)
            XCTAssertTrue(item.wait(for:\.isHittable,toEqual:true,timeout:8),key,file:file,line:line)
            return item
        }
        func panel(_ name:String) {
            print("NH_WINDOW "+name+" app="+String(describing:app.frame)+" first="+String(describing:app.windows.firstMatch.frame))
            capture(name)
        }
        func checkReaderHeader(_ exit: XCUIElement) {
            let bookmark = ready("reader-bookmark")
            let actions = ready("reader-actions")
            let controls = exit.frame.union(actions.frame)
            print("NH_WINDOW_HEADER",exit.frame,bookmark.frame,actions.frame)
            // The leading window control group in this fixture extends to
            // x = 70, above the top row of interactive content.
            XCTAssertTrue(exit.isHittable)
            XCTAssertGreaterThanOrEqual(exit.frame.minX - app.windows.firstMatch.frame.minX, 74)
            XCTAssertGreaterThanOrEqual(exit.frame.width, 44)
            XCTAssertGreaterThanOrEqual(exit.frame.height, 44)
            XCTAssertLessThanOrEqual(exit.frame.maxX, bookmark.frame.minX)
            XCTAssertLessThanOrEqual(bookmark.frame.maxX, actions.frame.minX)
            XCTAssertTrue(app.windows.firstMatch.frame.insetBy(dx:-1,dy:-1).contains(controls))
        }
        let keyboard = app.keyboards.firstMatch
        func key(_ labels:[String]) -> XCUIElement {
            let values = NSPredicate(format:"label IN %@ OR identifier IN %@", labels, labels)
            return keyboard.descendants(matching:.any).matching(values).firstMatch
        }
        func press(_ labels:[String]) {
            let button = key(labels)
            guard button.wait(for:\.isHittable,toEqual:true,timeout:5) else {
                capture("Probe-Input")
                return XCTFail("未显示屏幕按键 " + labels.joined(separator:"、"))
            }
            button.tap()
        }
        let card = ready("continue-sample-1")
        if app.frame.width <= 888 {
            resizeWindow(app,1140,774)
            XCTAssertTrue(card.wait(for:\.isHittable,toEqual:true,timeout:6))
        }
        card.tap()
        let read = ready("read-book")
        let close = ready("close-detail")
        let title = element("detail-title",in:app)
        require(title,key:"label",equals:"赤色轨道")
        XCTAssertTrue(card.isHittable)
        panel("Window-Wide")
        let start = app.frame
        XCTAssertGreaterThan(start.width,888)
        resizeWindow(app,522,708)
        panel("Window-Narrow")
        XCTAssertLessThan(app.frame.width,680)
        require(title,key:"label",equals:"赤色轨道")
        XCTAssertTrue(close.isHittable && read.isHittable)
        XCTAssertFalse(card.isHittable)
        read.tap()
        let number = ready("reader-page")
        require(number,key:"value",equals:"68 / 100")
        XCTAssertTrue(ready("reader-image-68").isHittable)
        let exit = ready("reader-close")
        panel("Window-Reader")
        checkReaderHeader(exit)
        resizeWindow(app,start.width-40,start.height-46)
        panel("Window-Spread")
        XCTAssertGreaterThan(app.frame.width,888)
        require(number,key:"value",equals:"68–69 / 100")
        checkReaderHeader(exit)
        XCTAssertTrue(app.windows.firstMatch.frame.insetBy(dx:-1,dy:-1).contains(exit.frame.union(number.frame)))
        if touchOnly { app.windows.firstMatch.swipeLeft() }
        else { app.typeKey(.rightArrow,modifierFlags:[]) }
        require(number,key:"value",equals:"70–71 / 100")
        resizeWindow(app,495,702)
        require(number,key:"value",equals:"70 / 100")
        XCTAssertTrue(ready("reader-image-70").isHittable)
        checkReaderHeader(exit)
        let position = exit.frame
        let center = app.windows.firstMatch.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.5))
        center.tap()
        XCTAssertTrue(exit.waitForNonExistence(timeout:5))
        center.tap()
        checkReaderHeader(ready("reader-close"))
        XCTAssertEqual(exit.frame,position)
        require(number,key:"value",equals:"70 / 100")
        panel("Window-Return")
        exit.tap()
        if !exit.waitForNonExistence(timeout:5) {
            capture("Probe-AfterClose")
            return XCTFail("阅读关闭键没有退出，当前页 " + (number.value as? String ?? "未知"))
        }
        require(title,key:"label",equals:"赤色轨道")
        XCTAssertFalse(card.isHittable)
        XCTAssertTrue(close.isHittable)
        close.tap()
        let resume = ready("resume-sample-1")
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 70 页")
        XCTAssertLessThanOrEqual(card.frame.maxX,resume.frame.minX+1)
        panel("Window-Continue")
        openTab("我的",in:app)
        let account = ready("preferences-account")
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertFalse(app.navigationBars.staticTexts["我的"].firstMatch.exists)
        XCTAssertLessThanOrEqual(field.frame.maxY,account.frame.minY + 1)
        XCTAssertTrue(app.windows.firstMatch.frame.insetBy(dx:-1,dy:-1).contains(field.frame.union(account.frame)))
        panel("Window-Profile")
        print("NH_WINDOW_SETTINGS",field.frame,account.frame)
        XCTAssertGreaterThanOrEqual(field.frame.minX - app.windows.firstMatch.frame.minX, 74)
        XCTAssertEqual(field.frame.maxX,account.frame.maxX,accuracy:1)
        let originalField = field.frame
        field.tap()
        if touchOnly {
            XCTAssertTrue(keyboard.waitForExistence(timeout:6))
            let tip = app.buttons["Continue"].firstMatch
            let explanation = app.staticTexts.matching(
                NSPredicate(format:"label BEGINSWITH %@", "Speed up your typing")).firstMatch
            if explanation.waitForExistence(timeout:3), tip.wait(for:\.isHittable,toEqual:true,timeout:3) {
                tip.tap()
                XCTAssertTrue(tip.waitForNonExistence(timeout:5))
            }
            press(["i","I"])
            press(["d","D"])
        } else { field.typeText("面容") }
        let finishSearch = app.buttons["关闭"].firstMatch
        XCTAssertTrue(finishSearch.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertEqual(app.buttons.matching(NSPredicate(format:"label == %@", "关闭")).count,1)
        XCTAssertTrue(ready("settings-result-privacy").isHittable)
        print("NH_WINDOW_QUERY",field.frame,finishSearch.frame)
        XCTAssertLessThanOrEqual(field.frame.maxX,finishSearch.frame.minX)
        XCTAssertEqual(finishSearch.frame.maxX,originalField.maxX,accuracy:1)
        XCTAssertGreaterThanOrEqual(finishSearch.frame.width,44)
        XCTAssertGreaterThanOrEqual(finishSearch.frame.height,44)
        panel("Window-Query")
        finishSearch.tap()
        if touchOnly { XCTAssertTrue(keyboard.waitForNonExistence(timeout:5)) }
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertFalse(field.buttons["清除文本"].firstMatch.exists)
        XCTAssertEqual(field.frame,originalField)
        let privacy = element("preferences-privacy",in:app)
        if !privacy.isHittable { app.windows.firstMatch.swipeUp() }
        XCTAssertTrue(privacy.wait(for:\.isHittable,toEqual:true,timeout:6))
        privacy.tap()
        _ = ready("privacy-lock")
        back("隐私与记录",in:app)
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
        panel("Window-ProfileEnd")
        openTab("发现",in:app)
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 70 页")
        if touchOnly { ready("search").tap() }
        else { app.typeKey("f",modifierFlags:.command) }
        _ = ready("browse-tags")
        let search = app.searchFields.firstMatch
        if touchOnly {
            XCTAssertTrue(search.wait(for:\.isHittable,toEqual:true,timeout:6))
            if !keyboard.waitForExistence(timeout:2) { search.tap() }
            XCTAssertTrue(keyboard.waitForExistence(timeout:5))
            XCTAssertLessThan(search.frame.maxY,keyboard.frame.minY)
            if !key(["1"]).isHittable { press(["more","123","More","数字","数字和标点符号"]) }
            press(["1"])
            press(["6"])
        } else {
            search.tap()
            search.typeText("6")
            search.typeKey(.leftArrow,modifierFlags:[])
            search.typeText("1")
        }
        require(search,key:"value",equals:"16")
        panel("Window-Search")
        print("NH_WINDOW_PASS")
    }

    // Use a separate install with the largest
    // preferred body size to exercise the smallest floating window.
    @MainActor func testLargeWindow() throws {
        try enableWindows()
        let app = launch(dark:true,arguments:["-TestHundred","-UIPreferredContentSizeCategoryName",
                                              "UICTContentSizeCategoryAccessibilityXXXL"])
        XCUIDevice.shared.orientation = .landscapeLeft
        let sidebar = app.buttons["ToggleSidebar"].firstMatch
        if sidebar.isHittable { sidebar.tap() }
        let window = app.windows.firstMatch
        func ready(_ id:String, file:StaticString = #filePath, line:UInt = #line) -> XCUIElement {
            let target = element(id,in:app)
            XCTAssertTrue(target.wait(for:\.isHittable,toEqual:true,timeout:8),id,file:file,line:line)
            return target
        }
        func inside(_ target:XCUIElement, file:StaticString = #filePath, line:UInt = #line) {
            XCTAssertTrue(target.isHittable,file:file,line:line)
            XCTAssertTrue(window.frame.insetBy(dx:-1,dy:-1).contains(target.frame),file:file,line:line)
            XCTAssertGreaterThanOrEqual(target.frame.width,44,file:file,line:line)
            XCTAssertGreaterThanOrEqual(target.frame.height,44,file:file,line:line)
        }
        let card = ready("continue-sample-1")
        if window.frame.width > 510 { resizeWindow(app,522,708) }
        let resume = ready("resume-sample-1")
        print("NH_WINDOW_LARGE",window.frame,card.frame,resume.frame)
        capture("Window-LargeCard")
        for id in ["discover-tags","discover-rankings","filter","search"] {
            let button = ready(id)
            XCTAssertTrue(window.frame.insetBy(dx:-1,dy:-1).contains(button.frame))
        }
        if window.frame.width < 420 {
            XCTAssertFalse(app.navigationBars.staticTexts["发现"].firstMatch.exists)
        }
        XCTAssertLessThanOrEqual(window.frame.width,510)
        XCTAssertTrue(card.isHittable)
        XCTAssertLessThanOrEqual(card.frame.maxX,resume.frame.minX+1)
        inside(resume)
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        try app.performAccessibilityAudit(for:.textClipped)
        resume.tap()
        // The one-time guide disappears on its own after seven seconds.
        // Check it before collecting the persistent toolbar's geometry.
        let skip = ready("reader-skip-guide")
        let hint = element("reader-guide",in:app)
        capture("Window-LargeHint")
        let hintFrame = hint.frame, skipFrame = skip.frame
        let bottom = element("reader-context",in:app).frame.maxY
        XCTAssertTrue(hint.isHittable && skip.isHittable)
        skip.tap()
        XCTAssertTrue(hint.waitForNonExistence(timeout:3))
        XCTAssertLessThanOrEqual(hintFrame.maxX,skipFrame.minX)
        XCTAssertGreaterThan(bottom,0)
        for frame in [hintFrame,skipFrame] {
            XCTAssertTrue(window.frame.insetBy(dx:-1,dy:-1).contains(frame))
            XCTAssertGreaterThanOrEqual(frame.minY,bottom-1)
            XCTAssertGreaterThanOrEqual(frame.width,44)
            XCTAssertGreaterThanOrEqual(frame.height,44)
        }
        let page = ready("reader-page")
        let exit = ready("reader-close")
        let bookmark = ready("reader-bookmark")
        let actions = ready("reader-actions")
        func top(preview:Bool) throws {
            print("NH_WINDOW_LARGE_HEADER",exit.frame,bookmark.frame,actions.frame,page.frame)
            inside(exit)
            inside(bookmark)
            inside(actions)
            inside(page)
            XCTAssertTrue(exit.frame.minX - window.frame.minX >= 74 ||
                          exit.frame.minY - window.frame.minY >= 74)
            XCTAssertFalse(exit.frame.intersects(bookmark.frame))
            XCTAssertFalse(bookmark.frame.intersects(actions.frame))
            if window.frame.width < 440 {
                let title = element("reader-context",in:app)
                XCTAssertTrue(title.exists)
                XCTAssertTrue(title.label.contains(preview ? "预览" : "赤色轨道"))
                print("NH_WINDOW_LARGE_CAPTION",title.label,title.frame)
                XCTAssertGreaterThanOrEqual(title.frame.minY,exit.frame.maxY-1)
                XCTAssertTrue(window.frame.insetBy(dx:-1,dy:-1).contains(title.frame))
            }
            try app.performAccessibilityAudit(for:.textClipped)
        }
        require(page,key:"value",equals:"68 / 100")
        _ = ready("reader-image-68")
        capture("Window-LargeReader")
        try top(preview:false)
        window.swipeLeft()
        require(page,key:"value",equals:"69 / 100")
        window.swipeRight()
        require(page,key:"value",equals:"68 / 100")
        exit.tap()
        XCTAssertTrue(resume.wait(for:\.isHittable,toEqual:true,timeout:6))
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        card.tap()
        let thumb = element("preview-strip-1",in:app)
        for _ in 0..<7 where !thumb.isHittable { window.swipeUp(velocity:.slow) }
        XCTAssertTrue(thumb.isHittable)
        thumb.tap()
        require(page,key:"value",equals:"1 / 100")
        let confirm = ready("reader-confirm")
        _ = ready("reader-image-1")
        capture("Window-LargePreview")
        try top(preview:true)
        inside(confirm)
        XCTAssertLessThanOrEqual(confirm.frame.maxY,page.frame.minY+1)
        exit.tap()
        // A detail pushed after the window has become narrow uses
        // native stack navigation. The split-column close key is absent.
        let back = app.navigationBars.firstMatch.buttons.firstMatch
        XCTAssertTrue(back.wait(for:\.isHittable,toEqual:true,timeout:6))
        back.tap()
        XCTAssertTrue(resume.wait(for:\.isHittable,toEqual:true,timeout:6))
        require(resume,key:"label",equals:"继续阅读《赤色轨道》，第 68 页")
        // Scrolling through the detail can minimize the system tab
        // strip to its compass at the lower leading corner.
        let profile = app.buttons["我的"].firstMatch
        if !profile.isHittable {
            window.coordinate(withNormalizedOffset:CGVector(dx:0,dy:1))
                .withOffset(CGVector(dx:36,dy:-38)).tap()
        }
        XCTAssertTrue(profile.wait(for:\.isHittable,toEqual:true,timeout:6))
        profile.tap()
        let field = app.searchFields.firstMatch
        let account = ready("preferences-account")
        XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
        let original = field.frame
        print("NH_WINDOW_LARGE_PROFILE",field.frame,account.frame)
        capture("Window-LargeProfile")
        inside(field)
        XCTAssertGreaterThanOrEqual(field.frame.height,88)
        XCTAssertEqual(field.placeholderValue,"搜索设置")
        XCTAssertLessThanOrEqual(field.frame.maxY,account.frame.minY+1)
        XCTAssertEqual(field.frame.maxX,account.frame.maxX,accuracy:1)
        field.tap()
        field.typeText("锁")
        let close = app.buttons["关闭"].firstMatch
        XCTAssertTrue(close.wait(for:\.isHittable,toEqual:true,timeout:6))
        let result = ready("settings-result-privacy")
        let keyboard = app.keyboards.firstMatch
        print("NH_WINDOW_LARGE_QUERY",field.frame,close.frame,result.frame)
        capture("Window-LargeQuery")
        inside(result)
        XCTAssertGreaterThanOrEqual(result.frame.minY,field.frame.maxY)
        XCTAssertGreaterThanOrEqual(field.frame.width,132)
        if keyboard.exists {
            print("NH_WINDOW_LARGE_KEYBOARD",keyboard.frame)
            XCTAssertLessThanOrEqual(result.frame.maxY,keyboard.frame.minY+1)
        }
        inside(close)
        inside(field)
        XCTAssertEqual(field.value as? String,"锁")
        XCTAssertTrue(field.buttons["清除文本"].firstMatch.isHittable)
        XCTAssertLessThanOrEqual(field.frame.maxX,close.frame.minX)
        XCTAssertEqual(close.frame.maxX,original.maxX,accuracy:1)
        XCTAssertEqual(close.frame.midY,field.frame.midY,accuracy:2)
        XCTAssertEqual(close.frame.height,field.frame.height,accuracy:2)
        close.tap()
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertEqual(field.frame,original)
        XCTAssertFalse(field.buttons["清除文本"].firstMatch.exists)
        capture("Window-LargeEnd")
        print("NH_WINDOW_PASS")
    }

    // Use a different application and the system drag session. The source
    // advertises a real local file representation, never a text URL.
    @MainActor func testExternalFileDrop() throws {
        try enableWindows()
        let app = launch()
        XCUIDevice.shared.orientation = .landscapeLeft
        let start = element("continue-sample-0",in:app)
        XCTAssertTrue(start.wait(for:\.isHittable,toEqual:true,timeout:10))
        let canvas = app.windows.firstMatch.frame
        let grip = app.windows.firstMatch.coordinate(withNormalizedOffset:CGVector(dx:1,dy:1))
            .withOffset(CGVector(dx:-7,dy:-7))
        grip.press(forDuration:0.2,thenDragTo:grip.withOffset(CGVector(dx:526-canvas.width,dy:688-canvas.height)),
                   withVelocity:.slow,thenHoldForDuration:0.2)
        print("NH_WINDOW_RECEIVER",app.frame,app.windows.firstMatch.frame)
        capture("Probe-Receiver")
        let source = XCUIApplication(bundleIdentifier:"dev.nhshelf.fixtures.documents")
        source.launch()
        let zip = element("fixture-zip",in:source)
        XCTAssertTrue(zip.waitForExistence(timeout:8))
        capture("Probe-Source")
        print("NH_WINDOW_SENDER",source.frame,source.windows.firstMatch.frame)
        let corner = source.windows.firstMatch.coordinate(withNormalizedOffset:CGVector(dx:0,dy:1))
            .withOffset(CGVector(dx:7,dy:-7))
        corner.press(forDuration:0.2,thenDragTo:corner.withOffset(CGVector(dx:source.frame.width-506,dy:682-source.frame.height)),
                     withVelocity:.slow,thenHoldForDuration:0.3)
        func position(_ owner:XCUIApplication, x:CGFloat) {
            let window = owner.windows.firstMatch
            let bar = window.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0))
                .withOffset(CGVector(dx:0,dy:17))
            let dx = x - window.frame.midX
            guard abs(dx) > 50 else { return }
            bar.press(forDuration:0.24,thenDragTo:bar.withOffset(CGVector(dx:dx,dy:0)),
                      withVelocity:.slow,thenHoldForDuration:0.32)
        }
        _ = zip.wait(for:\.isHittable,toEqual:true,timeout:5)
        position(source,x:904)
        capture("Probe-SenderMoved")
        print("NH_WINDOW_MOVED",source.windows.firstMatch.frame,app.windows.firstMatch.frame)
        if app.windows.firstMatch.frame.height < 380 {
            let dock = XCUIApplication(bundleIdentifier:"com.apple.springboard")
            let icon = dock.icons["NHshelf"].firstMatch
            print("NH_WINDOW_DOCK",icon.exists ? String(describing:icon.frame) : "absent")
            XCTAssertTrue(icon.wait(for:\.isHittable,toEqual:true,timeout:4))
            let handle = icon.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.45))
            let destination = handle.withOffset(CGVector(dx:240-icon.frame.midX,dy:335-icon.frame.midY))
            handle.press(forDuration:0.43,thenDragTo:destination,withVelocity:.slow,thenHoldForDuration:0.46)
        }
        capture("Window-DropStart")
        print("NH_WINDOW_DROP",source.windows.firstMatch.frame,app.windows.firstMatch.frame)
        let receiver = app.windows.firstMatch.frame
        XCTAssertGreaterThan(receiver.height,380)
        XCTAssertGreaterThan(source.windows.firstMatch.frame.height,380)
        let target = app.windows.firstMatch.coordinate(withNormalizedOffset:CGVector(dx:0.25,dy:0.55))
        XCTAssertFalse(source.windows.firstMatch.frame.contains(target.screenPoint))
        XCTAssertTrue(receiver.contains(target.screenPoint))
        XCTAssertTrue(zip.isHittable)
        let from = zip.coordinate(withNormalizedOffset:CGVector(dx:0.55,dy:0.5))
        from.press(forDuration:0.85,thenDragTo:target,withVelocity:.slow,thenHoldForDuration:0.85)
        capture("Probe-Drop")
        app.activate()
        let added = app.buttons["NH-ZIP"].firstMatch
        XCTAssertTrue(added.wait(for:\.isHittable,toEqual:true,timeout:10))
        capture("Window-DropResult")
        added.tap()
        hit("read-book",in:app)
        XCTAssertTrue(element("reader-image-1",in:app).waitForExistence(timeout:8))
        require(element("reader-page",in:app),key:"value",equals:"1 / 2")
        app.windows.firstMatch.swipeLeft()
        require(element("reader-page",in:app),key:"value",equals:"2 / 2")
        XCTAssertTrue(element("reader-image-2",in:app).waitForExistence(timeout:8))
        capture("Window-DropSecond")
        app.windows.firstMatch.swipeRight()
        require(element("reader-page",in:app),key:"value",equals:"1 / 2")
        app.terminate()
        source.terminate()
        let saved = launch(reset:false)
        openTab("书架",in:saved)
        saved.buttons["本机"].firstMatch.tap()
        XCTAssertTrue(saved.buttons["NH-ZIP"].firstMatch.waitForExistence(timeout:8))
        saved.buttons["NH-ZIP"].firstMatch.tap()
        hit("read-book",in:saved)
        XCTAssertTrue(element("reader-image-1",in:saved).waitForExistence(timeout:8))
        require(element("reader-page",in:saved),key:"value",equals:"1 / 2")
        capture("Window-DropRestart")
        print("NH_WINDOW_PASS")
    }
}
#endif
