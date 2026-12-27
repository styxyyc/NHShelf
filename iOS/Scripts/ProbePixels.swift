// Appended only to the temporary XCUITest bundle used by accessibility_study.py.
// Describe the luminance range in a screen rectangle, including any background.
// A sample cannot prove the contrast of every glyph or dismiss a native finding.
#if targetEnvironment(simulator)
private struct ControlPixels {
    private let width: Int
    private let height: Int
    private let scale: CGFloat
    private let bytes: [UInt8]
    private static let linear = (0...255).map { i -> Double in
        let s = Double(i) / 255
        return s < 0.04045 ? s/12.92 : pow((s+0.055)/1.055,2.4)
    }

    @MainActor init(_ shot: XCUIScreenshot, in app: XCUIApplication) throws {
        let bitmap = try XCTUnwrap(shot.image.cgImage)
        let w = bitmap.width, h = bitmap.height
        width = w
        height = h
        scale = CGFloat(w) / app.frame.width
        var raw = [UInt8](repeating: 0, count: w*h*4)
        try raw.withUnsafeMutableBytes { pixels in
            let context = try XCTUnwrap(CGContext(
                data: pixels.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w*4,
                space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue))
            context.draw(bitmap, in: CGRect(x:0,y:0,width:w,height:h))
        }
        bytes = raw
    }

    private func brightness(_ x: Int, _ y: Int) -> Double {
        let p = (width*y+x)*4
        let rgb = Self.linear
        return 0.2126*rgb[Int(bytes[p])] + 0.7152*rgb[Int(bytes[p+1])] + 0.0722*rgb[Int(bytes[p+2])]
    }

    func requireWhiteCenter() {
        for y in stride(from:height*45/100,to:height*55/100,by:19) {
            for x in stride(from:width*40/100,to:width*60/100,by:19) {
                XCTAssertGreaterThan(brightness(x,y),0.97,"expected a white page")
            }
        }
    }

    func sample(_ box: CGRect, page: String, key: String, inset: Bool = true) throws -> String {
        let inner = inset ? box.insetBy(dx:box.width*0.15,dy:box.height*0.21) : box
        let area = inner.applying(CGAffineTransform(scaleX:scale,y:scale)).integral
            .intersection(CGRect(x:0,y:0,width:width,height:height))
        var values = [Double]()
        if !area.isEmpty {
            for y in Int(area.minY)..<Int(area.maxY) {
                for x in Int(area.minX)..<Int(area.maxX) { values.append(brightness(x,y)) }
            }
        }
        values.sort()
        let low = try XCTUnwrap(values.dropFirst(values.count/200).first, key)
        let high = try XCTUnwrap(values.dropLast(values.count/200).last, key)
        let row = ["screen":page, "id":key, "rect":String(describing:box),
                   "pixels":String(describing:area), "dark":String(low), "light":String(high),
                   "ratio":String((high+0.05)/(low+0.05))]
        return String(decoding:try JSONEncoder().encode(row),as:UTF8.self)
    }
}
#endif
