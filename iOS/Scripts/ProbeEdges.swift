// Only appended to the XCTest target in the private, disposable snapshot.
// The recording never touches the Mac display or a retained simulator.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    @MainActor func testProfileEdges() async throws {
        let device = XCUIDevice.shared
        let app = launch()
        defer { if device.orientation.isLandscape { device.orientation = .portrait } }
        func mark(_ name: String) {
            print("NH_EDGE \(name) \(Date().timeIntervalSince1970)")
        }
        var initialField: CGRect?
        func picture(_ name: String) async throws {
            try await Task.sleep(for: .milliseconds(440))
            XCTAssertEqual(app.state, .runningForeground)
            if ["Profile","Pop","Portrait","Revisit","Dark","DarkRevisit","Recent","SearchReturn","SearchWide","SearchRestored"].contains(name) {
                let field = app.searchFields.firstMatch
                let tab = app.buttons["我的"].firstMatch
                XCTAssertTrue(field.isHittable, name)
                if name == "Profile" { initialField = field.frame }
                if ["Profile","Pop","Portrait","Revisit","Dark","DarkRevisit"].contains(name) {
                    XCTAssertEqual(initialField,field.frame,name)
                }
                if tab.exists && tab.isHittable {
                    XCTAssertFalse(field.frame.intersects(tab.frame),name)
                }
                #if !LEGACY_EDGES
                if ["Profile","Dark","DarkRevisit"].contains(name) {
                    // Measure the prompt inside the native search field. Stay
                    // clear of its darker magnifier and of the glass border.
                    XCTAssertEqual(field.placeholderValue,"搜索设置")
                    let frame = field.frame
                    let area = CGRect(x:frame.minX + 36,y:frame.midY - 12,width:74,height:24)
                    let pixels = try ControlPixels(XCUIScreen.main.screenshot(), in:app)
                    print("NH_PROMPT " + (try pixels.sample(area,page:name,key:"settings-prompt",inset:false)))
                }
                #endif
                print("ProbeEdges.swift: header",name,field.frame,tab.exists ? String(describing:tab.frame) : "hidden")
            }
            mark(name)
            capture(name)
        }
        let account = element("preferences-account",in:app)
        XCTAssertTrue(element("discover-tags",in:app).waitForExistence(timeout:10))
        try await picture("Discover")
        openTab("我的",in:app)
        XCTAssertTrue(account.waitForExistence(timeout:8))
        try await picture("Profile")
        let swipe = app.coordinate(withNormalizedOffset:CGVector(dx:0.59,dy:0.72))
        let top = app.coordinate(withNormalizedOffset:CGVector(dx:0.59,dy:0.30))
        swipe.press(forDuration:0.06,thenDragTo:top,withVelocity:.slow,thenHoldForDuration:0.1)
        try await picture("Scrolled")
        top.press(forDuration:0.06,thenDragTo:swipe,withVelocity:.fast,thenHoldForDuration:0.18)
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:5))
        try await picture("Returned")
        hit("preferences-account",in:app)
        XCTAssertTrue(app.navigationBars["书库与账号"].firstMatch.waitForExistence(timeout:6))
        try await picture("Account")
        back("书库与账号",in:app)
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        try await picture("Pop")
        #if EXPLORE_NO_PRELOAD
        hit("preferences-network",in:app)
        let label = "预载探索前后各两张封面"
        let option = app.switches[label].firstMatch
        require(option, key:"value", equals:"1")
        toggle(label, in:app)
        require(option, key:"value", equals:"0")
        print("NH_NO_PRELOAD_OK")
        back("网络与存储",in:app)
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        #endif
        for (title,name) in [("书架","Shelf"),("探索","Explore"),("下载","Downloads"),("我的","Revisit")] {
            openTab(title,in:app)
            try await picture(name)
            if name == "Explore" {
                let cover = element("explore-cover",in:app)
                let read = element("explore-read",in:app)
                let page = element("explore-position",in:app)
                XCTAssertTrue(cover.waitForExistence(timeout:6))
                require(page,key:"label",equals:"1 / 6")
                let title = cover.label
                let frame = read.frame
                let area = app.frame
                let box = cover.frame
                let bounds = [frame.minX/area.width,frame.minY/area.height,frame.width/area.width,frame.height/area.height,
                              box.minX/area.width,box.minY/area.height,box.width/area.width,box.height/area.height]
                print("NH_CONTROL",bounds.map { Double($0) })
                let a = cover.coordinate(withNormalizedOffset:CGVector(dx:0.78,dy:0.61))
                let b = cover.coordinate(withNormalizedOffset:CGVector(dx:0.22,dy:0.61))
                let stop = cover.coordinate(withNormalizedOffset:CGVector(dx:0.68,dy:0.61))
                a.press(forDuration:0.05,thenDragTo:b,withVelocity:.slow,thenHoldForDuration:0.2)
                require(page,key:"label",equals:"2 / 6")
                XCTAssertNotEqual(cover.label,title)
                XCTAssertEqual(read.frame,frame)
                try await picture("ExploreLeft")
                b.press(forDuration:0.05,thenDragTo:a,withVelocity:.fast,thenHoldForDuration:0)
                require(page,key:"label",equals:"1 / 6")
                XCTAssertEqual(cover.label,title)
                XCTAssertEqual(read.frame,frame)
                try await picture("ExploreBack")
                a.press(forDuration:0.05,thenDragTo:stop,withVelocity:.slow,thenHoldForDuration:0.4)
                require(page,key:"label",equals:"1 / 6")
                XCTAssertEqual(cover.label,title)
                XCTAssertEqual(read.frame,frame)
                try await picture("ExploreCancel")
            }
        }
        XCTAssertTrue(account.isHittable)
        hit("preferences-appearance",in:app)
        XCTAssertTrue(element("preferences-icons",in:app).waitForExistence(timeout:6))
        try await picture("Appearance")
        let theme = app.buttons["深色"].firstMatch
        XCTAssertTrue(theme.waitForExistence(timeout:6))
        print("NH_SWITCH \(Date().timeIntervalSince1970)")
        theme.tap()
        print("NH_SWITCH \(Date().timeIntervalSince1970)")
        try await picture("Theme")
        back("外观与导航",in:app)
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        try await picture("Dark")
        openTab("发现",in:app)
        XCTAssertTrue(element("discover-tags",in:app).waitForExistence(timeout:6))
        try await picture("DarkDiscover")
        openTab("我的",in:app)
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        try await picture("DarkRevisit")
        device.orientation = .landscapeRight
        if UIDevice.current.userInterfaceIdiom == .pad {
            let show = app.buttons["ToggleSideBar"].firstMatch
            if show.isHittable { show.tap() }
            XCTAssertTrue(app.buttons["ToggleSidebar"].firstMatch.wait(for:\.isHittable,toEqual:true,timeout:6))
        }
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        let search = app.searchFields.firstMatch
        XCTAssertTrue(search.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertLessThanOrEqual(search.frame.maxY,account.frame.minY + 1)
        #if !LEGACY_EDGES
        // 5.1 did not expose the footer identifier or fit all rows. Only
        // require the new layout when testing the current application.
        if UIDevice.current.userInterfaceIdiom == .pad {
            let last = element("preferences-privacy",in:app)
            let footer = element("preferences-version",in:app)
            XCTAssertTrue(last.isHittable)
            XCTAssertGreaterThanOrEqual(last.frame.height,44)
            XCTAssertLessThanOrEqual(last.frame.maxY,footer.frame.minY + 1)
            XCTAssertLessThan(footer.frame.maxY,app.frame.maxY)
            XCTAssertEqual(search.frame.minX,account.frame.minX,accuracy:1)
            XCTAssertEqual(search.frame.maxX,account.frame.maxX,accuracy:1)
            print("ProbeEdges.swift: landscape",app.frame,search.frame,account.frame,last.frame,footer.frame)
        }
        #endif
        let offsets = [search.frame.minY - app.frame.minY,search.frame.minX - account.frame.minX,
                       search.frame.maxX - account.frame.maxX]
        print("NH_EDGE_GEO",offsets.map { Double($0) })
        try await picture("Landscape")
        #if !LEGACY_EDGES
        if UIDevice.current.userInterfaceIdiom == .pad {
            let toggle = app.buttons["ToggleSidebar"].firstMatch
            if toggle.isHittable {
                toggle.tap()
                XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
                let tab = app.buttons["我的"].firstMatch
                let last = element("preferences-privacy",in:app)
                let footer = element("preferences-version",in:app)
                print("ProbeEdges.swift: sidebar",app.frame,search.frame,account.frame,last.frame,footer.frame,
                      tab.exists ? String(describing:tab.frame) : "hidden")
                capture("LandscapeTabs")
                XCTAssertTrue(search.isHittable)
                XCTAssertTrue(last.isHittable)
                XCTAssertLessThanOrEqual(last.frame.maxY,footer.frame.minY + 1)
                XCTAssertLessThan(footer.frame.maxY,app.frame.maxY)
                if tab.exists { XCTAssertFalse(search.frame.intersects(tab.frame)) }
                for key in ["appearance","browsing","recommendations","reading","haptics","statistics","folders","network","privacy"] {
                    let row = element("preferences-"+key,in:app)
                    XCTAssertTrue(row.isHittable,key)
                    XCTAssertGreaterThanOrEqual(row.frame.height,44,key)
                }
                let restore = app.buttons["ToggleSideBar"].firstMatch
                XCTAssertTrue(restore.isHittable)
                restore.tap()
                XCTAssertTrue(toggle.wait(for:\.isHittable,toEqual:true,timeout:6))
            } else { XCTFail("missing sidebar control") }
        }
        #endif
        device.orientation = .portrait
        XCTAssertTrue(account.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertTrue(search.wait(for:\.isHittable,toEqual:true,timeout:6))
        XCTAssertLessThanOrEqual(search.frame.maxY,account.frame.minY + 1)
        try await picture("Portrait")
        let field = app.searchFields.firstMatch
        XCTAssertTrue(field.waitForExistence(timeout:6))
        field.tap()
        XCTAssertTrue(element("settings-recent-appearance",in:app).waitForExistence(timeout:6))
        try await picture("Recent")
        field.typeText("面容")
        XCTAssertTrue(element("settings-result-privacy",in:app).wait(for:\.isHittable,toEqual:true,timeout:6))
        // Leave a stable result list between keyboard and push transitions.
        try await Task.sleep(for: .milliseconds(550))
        hit("settings-result-privacy",in:app)
        XCTAssertTrue(element("privacy-lock",in:app).waitForExistence(timeout:6))
        try await picture("Privacy")
        back("隐私与记录",in:app)
        XCTAssertTrue(field.waitForExistence(timeout:6))
        // This fixture runs only on new disposable devices. A first-use
        // keyboard tip can replace all keys while the field stays focused.
        let tip = app.buttons["Continue"].firstMatch
        if tip.isHittable &&
            app.staticTexts.matching(NSPredicate(format:"label BEGINSWITH %@", "Speed up your typing")).firstMatch.exists {
            tip.tap()
        }
        try await picture("SearchReturn")
        let result = element("settings-result-privacy", in:app)
        require(field,key:"value",equals:"面容")
        XCTAssertTrue(result.isHittable)
        for (orientation, shot) in [(UIDeviceOrientation.landscapeRight, "SearchWide"),
                                    (UIDeviceOrientation.portrait, "SearchRestored")] {
            device.orientation = orientation
            XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
            require(field,key:"value",equals:"面容")
            XCTAssertTrue(result.wait(for:\.isHittable,toEqual:true,timeout:6))
            XCTAssertLessThanOrEqual(field.frame.maxY,result.frame.minY + 1)
            try await picture(shot)
        }
    }
}
#endif
