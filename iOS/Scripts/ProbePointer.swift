// Appended by pointer_study.py only inside its temporary copy.
#if targetEnvironment(simulator)
extension NHShelfUITests {
    private var injectingHoverForStudy: Bool { PROBE_INPUT }

    @MainActor func testPointerPreview() throws {
        let app = launch()
        let simulation = injectingHoverForStudy
        XCTAssertEqual(UIDevice.current.userInterfaceIdiom, .pad)
        print("NH_POINTER stateOnly=\(simulation) systemSupport=\(XCUIDevice.shared.supportsPointerInteraction)")
        if !simulation { XCTAssertTrue(XCUIDevice.shared.supportsPointerInteraction) }
        // The noninteractive preview is deliberately hidden from VoiceOver.
        // Compare the adjacent cover where the popover is actually painted.
        let first = element("book-sample-1", in: app)
        let next = element("book-sample-2", in: app)
        let resume = element("resume-sample-0", in: app)
        let jump = element("reader-page", in: app)
        XCTAssertTrue(first.wait(for: \.isHittable, toEqual: true, timeout: 8))
        XCTAssertTrue(next.isHittable)
        XCTAssertTrue(resume.isHittable)
        let current = resume.label
        let source = first.frame, area = next.frame.insetBy(dx: 15, dy: 36)
        XCTAssertLessThan(source.midX,area.minX)
        func sample() throws -> [UInt8] {
            let image = try XCTUnwrap(XCUIScreen.main.screenshot().image.cgImage)
            let scale = CGFloat(image.width)/app.frame.width
            let part = try XCTUnwrap(image.cropping(to: area.applying(CGAffineTransform(scaleX:scale,y:scale)).integral))
            var bytes = [UInt8](repeating:0,count:128*128)
            try bytes.withUnsafeMutableBytes { raw in
                let target = try XCTUnwrap(CGContext(data:raw.baseAddress,width:128,height:128,bitsPerComponent:8,
                                                     bytesPerRow:128,space:CGColorSpaceCreateDeviceGray(),bitmapInfo:0))
                target.draw(part,in:CGRect(x:0,y:0,width:128,height:128))
            }
            return bytes
        }
        func changed(_ a:[UInt8], _ b:[UInt8]) -> Double {
            Double(zip(a,b).filter{abs(Int($0.0)-Int($0.1)) > 24}.count)/Double(a.count)
        }
        let leave = app.coordinate(withNormalizedOffset:CGVector(dx:0.47,dy:0.09))
        let input = element("pointer-state", in: app)
        if !simulation { leave.hover() }
        Thread.sleep(forTimeInterval: 0.7)
        capture("Pointer-Before")
        let before = try sample()
        if simulation { input.tap() } else { first.hover() }
        Thread.sleep(forTimeInterval: 0.86)
        let during = try sample()
        capture("Pointer-Over")
        XCTAssertFalse(element("read-book", in: app).exists || jump.exists)
        XCTAssertEqual(source,first.frame)
        if simulation { input.tap() } else { leave.hover() }
        Thread.sleep(forTimeInterval: 0.6)
        capture("Pointer-After")
        let after = try sample()
        print("NH_POINTER adjacent cover \(area) appear=\(changed(before,during)) restore=\(changed(before,after))")
        XCTAssertEqual(resume.label,current)
        XCTAssertFalse(element("resume-sample-1", in: app).exists)
        XCTAssertFalse(element("read-book", in: app).exists || jump.exists)
        if !simulation {
            first.click()
            let detail = element("preview-strip-1", in: app).waitForExistence(timeout: 6)
            print("NH_POINTER clickDetail=\(detail)")
            XCTAssertTrue(detail)
        }
        XCTAssertGreaterThan(changed(before, during), 0.16)
        XCTAssertLessThan(changed(before, after), 0.03)
    }
}
#endif
