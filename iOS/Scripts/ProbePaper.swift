// The macOS program builds a featureless white input in a temporary
// directory. In a test copy only, inject the other half into the UI tests.
#if os(macOS)
import Foundation
import CoreGraphics
import ImageIO

@main private enum WhitePaper {
    static func main() throws {
        let file = URL(fileURLWithPath:CommandLine.arguments[1])
        precondition(file.lastPathComponent == "TestWhitePaper.png" && !FileManager.default.fileExists(atPath:file.path))
        let ctx = CGContext(data:nil,width:1260,height:1260,bitsPerComponent:8,bytesPerRow:0,
                            space:CGColorSpace(name:CGColorSpace.sRGB)!,
                            bitmapInfo:CGImageAlphaInfo.noneSkipLast.rawValue)!
        ctx.setFillColor(gray:1,alpha:1)
        ctx.fill(CGRect(x:0,y:0,width:1260,height:1260))
        let out = CGImageDestinationCreateWithURL(file as CFURL,"public.png" as CFString,1,nil)!
        CGImageDestinationAddImage(out,ctx.makeImage()!,nil)
        precondition(CGImageDestinationFinalize(out))
    }
}
#elseif targetEnvironment(simulator)
extension NHShelfUITests {
    /// Approximate the available contrast within each control, excluding
    /// edges, shadows and isolated specular highlights. Not a WCAG audit.
    @MainActor func testWhitePageControls() async throws {
        let buttons = ["reader-close","reader-bookmark","reader-actions","reader-pages","reader-settings",
                       "reader-page","reader-confirm","reader-return"]
        for large in [false,true] {
            let name = large ? "AX" : "Default"
            let args = ["-TestHundred"] + (large ? ["-UIPreferredContentSizeCategoryName",
                                                   "UICTContentSizeCategoryAccessibilityXXXL"] : [])
            let app = launch(arguments:args)
            hit("resume-sample-1",in:app)
            require(element("reader-page",in:app),key:"value",equals:"68 / 100")
            hit("reader-pages",in:app)
            hit("page-69",in:app)
            require(element("reader-page",in:app),key:"value",equals:"69 / 100")
            XCTAssertTrue(element("reader-image-69",in:app).waitForExistence(timeout:6))
            var frames = [String:CGRect]()
            for id in buttons {
                let button = element(id,in:app)
                XCTAssertTrue(button.wait(for:\.isHittable,toEqual:true,timeout:6))
                frames[id] = button.frame
            }
            try await Task.sleep(for:.milliseconds(400))
            let shot = XCUIScreen.main.screenshot()
            let attachment = XCTAttachment(screenshot:shot)
            attachment.name = "Paper-" + name
            attachment.lifetime = .keepAlways
            add(attachment)
            let pixels = try ControlPixels(shot, in: app)
            pixels.requireWhiteCenter()
            for id in buttons {
                let box = try XCTUnwrap(frames[id])
                print("NH_PAPER " + (try pixels.sample(box, page: name, key: id)))
            }
            hit("reader-return",in:app)
            require(element("reader-page",in:app),key:"value",equals:"68 / 100")
            app.terminate()
        }
    }
}
#endif
