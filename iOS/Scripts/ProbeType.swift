// Supplement to (not a replacement for) the native Dynamic Type audit.
// Measure real text ink on the demonstration profile, clear of the wave
// icon, value, chevron, dividers and navigation chrome.
#if targetEnvironment(simulator)
private extension ControlPixels {
    func ink(in box: CGRect) throws -> CGRect {
        let region = box.applying(CGAffineTransform(scaleX:scale,y:scale)).integral
        let screen = CGRect(x:0,y:0,width:width,height:height)
        XCTAssertTrue(screen.contains(region))
        guard screen.contains(region) else { throw PixelError.offscreen }
        var x0 = width, y0 = height, x1 = -1, y1 = -1
        for y in Int(region.minY)..<Int(region.maxY) {
            for x in Int(region.minX)..<Int(region.maxX) where brightness(x,y) < 0.32 {
                x0 = min(x0,x)
                x1 = max(x1,x)
                y0 = min(y0,y)
                y1 = max(y1,y)
            }
        }
        guard x1 >= x0, y1 >= y0 else { throw PixelError.blank }
        return CGRect(x:x0,y:y0,width:x1-x0+1,height:y1-y0+1)
            .applying(CGAffineTransform(scaleX:1/scale,y:1/scale))
    }

    enum PixelError: Error { case blank, offscreen }
}

extension NHShelfUITests {
    @MainActor func testSettingsTypeRange() async throws {
        let sizes: [(String,UIContentSizeCategory)] = [
            ("L",.large), ("XXXL",.extraExtraExtraLarge),
            ("AX1",.accessibilityMedium), ("AX5",.accessibilityExtraExtraExtraLarge)
        ]
        var previous: [String:CGSize] = [:]
        for (name,size) in sizes {
            let app = launch(arguments:["-UIPreferredContentSizeCategoryName",size.rawValue])
            openTab("我的",in:app)
            let field = app.searchFields.firstMatch
            XCTAssertTrue(field.wait(for:\.isHittable,toEqual:true,timeout:6))
            let view = app.frame
            let traits = UITraitCollection(preferredContentSizeCategory:size)
            for (key,style) in [("haptics",UIFont.TextStyle.body), ("version",.caption1)] {
                let row = element("preferences-"+key,in:app)
                // Move by a fraction of a screen to retain the target once
                // the form has scrolled up past the account section.
                let lower = view.maxY - (view.width < 680 ? 66 : 20)
                for _ in 0..<8 {
                    if row.exists && row.frame.maxY <= lower && row.frame.minY >= field.frame.maxY - 1 { break }
                    let from = app.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.78))
                    let to = app.coordinate(withNormalizedOffset:CGVector(dx:0.5,dy:0.56))
                    from.press(forDuration:0.08,thenDragTo:to,withVelocity:.slow,thenHoldForDuration:0.25)
                }
                XCTAssertTrue(row.exists)
                if key == "haptics" {
                    XCTAssertTrue(row.isHittable)
                    XCTAssertTrue(row.label.contains("触感反馈"))
                } else {
                    XCTAssertTrue(row.label.hasPrefix("NHshelf "))
                }
                try await Task.sleep(for:.milliseconds(400))
                let rect = row.frame
                XCTAssertGreaterThanOrEqual(rect.minY,field.frame.maxY-1)
                XCTAssertLessThanOrEqual(rect.maxY,lower)
                let font = UIFont.preferredFont(forTextStyle:style,compatibleWith:traits)
                let text = key == "haptics" ? "触感反馈" : row.label
                let expected = (text as NSString).size(withAttributes:[.font:font]).width
                let box: CGRect
                if key == "haptics" {
                    let left = rect.minX + (size.isAccessibilityCategory ? 60 : 49)
                    box = CGRect(x:left, y:rect.minY+3, width:expected+28, height:rect.height-6)
                } else {
                    box = rect.insetBy(dx:8,dy:0)
                }
                XCTAssertTrue(rect.contains(box))
                let shot = XCUIScreen.main.screenshot()
                let pixels = try ControlPixels(shot,in:app)
                let bounds = try pixels.ink(in:box)
                let record = ["size":name,"id":key,"row":String(describing:rect),
                              "sample":String(describing:box),"ink":String(describing:bounds),
                              "expectedWidth":String(describing:expected),
                              "width":String(describing:bounds.width),"height":String(describing:bounds.height)]
                print("NH_INK " + String(decoding:try JSONEncoder().encode(record),as:UTF8.self))
                // A cropped first or last glyph, an inadvertently selected
                // icon, or a fixed-size caption must not count as growth.
                XCTAssertGreaterThan(bounds.minX,box.minX)
                XCTAssertLessThan(bounds.maxX,box.maxX)
                XCTAssertGreaterThan(bounds.minY,box.minY)
                XCTAssertLessThan(bounds.maxY,box.maxY)
                XCTAssertGreaterThan(bounds.width,expected*0.86)
                XCTAssertLessThan(bounds.width,expected*1.10)
                if let before = previous[key] {
                    XCTAssertGreaterThan(bounds.width,before.width)
                    XCTAssertGreaterThan(bounds.height,before.height)
                }
                previous[key] = bounds.size
            }
            app.terminate()
        }
    }
}
#endif
