import Foundation
import CoreGraphics
import CoreImage

struct PageAnalysis: Sendable {
    static let unit = CGRect(x: 0, y: 0, width: 1, height: 1)
    var crop = unit
    var isColor = false
    private var leftFirst = [CGRect]()
    private var rightFirst = [CGRect]()
    func panels(order: ReadingOrder) -> [CGRect] { order == .forward ? leftFirst : rightFirst }

    /// Maps the whole source into the canvas from the actual displayed crop.
    /// Captions and panel zoom targets use this same transform.
    static func sourceFrame(window: CGRect, display: CGRect) -> CGRect {
        guard window.width > 0 && window.height > 0 else { return display }
        let w = display.width / window.width, h = display.height / window.height
        return CGRect(x: display.minX - window.minX*w, y: display.minY - window.minY*h, width: w, height: h)
    }

    @concurrent static func inspect(_ image: CGImage, display: PageDisplay) async throws -> PageAnalysis {
        try Task.checkCancellation()
        var analysis = PageAnalysis()
        if display.color != display.mono || [.negative,.automatic].contains(display.mono) {
            analysis.isColor = colorPage(image)
        }
        guard display.trim || display.panels, let gray = GrayPage(image, limit: 480),
              min(gray.width,gray.height) >= 64 else { return analysis }
        try Task.checkCancellation()
        let layout = Gutters(page: gray)
        if display.trim && image.width <= image.height && image.height < image.width*4 {
            analysis.crop = layout.safeWindow
        }
        if display.panels {
            let pair = try layout.split()
            if (2...12).contains(pair.left.count) {
                analysis.leftFirst = pair.left
                analysis.rightFirst = pair.right
            }
        }
        return analysis
    }

    private static func colorPage(_ source: CGImage) -> Bool {
        // Fail conservative. Do not invert a color page if sampling fails.
        let N = 64
        guard let ctx = CGContext(data: nil, width: N, height: N, bitsPerComponent: 8, bytesPerRow: N*4,
                                  space: CGColorSpaceCreateDeviceRGB(),
                                  bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue | CGBitmapInfo.byteOrder32Big.rawValue),
              let bytes = ctx.data?.assumingMemoryBound(to: UInt8.self) else { return true }
        ctx.interpolationQuality = .medium
        ctx.draw(source, in: CGRect(x: 0,y: 0,width: N,height: N))
        var chromatic = 0
        for index in stride(from: 0, to: N*N*4, by: 4) {
            let a = bytes[index], b = bytes[index+1], c = bytes[index+2]
            if max(a,b,c)-min(a,b,c) > 18 { chromatic += 1 }
            if chromatic >= N*N/65 { return true }
        }
        return false
    }

    /// CIContext is thread safe. Avoid retaining large intermediate images after a turn.
    private final class Renderer: @unchecked Sendable {
        let context = CIContext(options: [.cacheIntermediates: false, .workingColorSpace: NSNull()])
    }
    private static let renderer = Renderer()

    func pixelWindow(_ image: CGImage) -> CGRect {
        let full = CGRect(x: 0,y: 0,width: image.width,height: image.height)
        return TextBlock(text: "", box: crop).frame(in: full).integral.intersection(full)
    }

    func exactCrop(_ image: CGImage) -> CGRect {
        let window = pixelWindow(image)
        let w = CGFloat(image.width), h = CGFloat(image.height)
        return CGRect(x: window.minX/w, y: window.minY/h, width: window.width/w, height: window.height/h)
    }

    @concurrent static func render(_ image: CGImage, analysis: PageAnalysis, display: PageDisplay,
                                   dark: Bool) async throws -> CGImage {
        try Task.checkCancellation()
        let cropped: CGImage
        if analysis.crop == unit { cropped = image }
        else if let view = image.cropping(to: analysis.pixelWindow(image)) { cropped = view }
        else { throw ShelfError.invalidImage }
        let effect = display.effect(color: analysis.isColor, dark: dark)
        if effect == .original && !display.dimWhite { return cropped }
        let factor: CGFloat = display.dimWhite ? 0.78 : 1
        var red = CIVector(x: factor, y: 0, z: 0, w: 0)
        var green = CIVector(x: 0, y: factor, z: 0, w: 0)
        var blue = CIVector(x: 0, y: 0, z: factor, w: 0)
        var offset = CIVector(x: 0,y: 0,z: 0,w: 0)
        switch effect {
        case .original, .automatic: break
        case .warm:
            green = CIVector(x: 0, y: factor*0.925, z: 0, w: 0)
            blue = CIVector(x: 0, y: 0, z: factor*0.798, w: 0)
        case .grayscale:
            let luma = CIVector(x: 0.2126*factor,y: 0.7152*factor,z: 0.0722*factor,w: 0)
            red = luma; green = luma; blue = luma
        case .negative:
            let scale = factor * 0.86
            red = CIVector(x: -scale,y: 0,z: 0,w: 0)
            green = CIVector(x: 0,y: -scale,z: 0,w: 0)
            blue = CIVector(x: 0,y: 0,z: -scale,w: 0)
            offset = CIVector(x: scale+0.06, y: scale+0.06, z: scale+0.06, w: 0)
        }
        let page = CIImage(cgImage: cropped)
        let result = page.applyingFilter("CIColorMatrix", parameters: [
            "inputRVector": red,"inputGVector": green,"inputBVector": blue,"inputBiasVector": offset
        ])
        let bitmap = renderer.context.createCGImage(result, from: page.extent)
        try Task.checkCancellation()
        return bitmap ?? cropped
    }
}

/// Split only on continuous, nearly uniform gutters with substantial artwork
/// on both sides. No gutter in an irregular drawing means normal page zoom.
private struct Gutters {
    private let page: GrayPage
    private let dark: Bool
    private let ink: [Bool]
    private var width: Int { page.width }
    private var height: Int { page.height }
    private struct Box {
        var x, y, maxX, maxY: Int
        var w: Int { maxX-x }
        var h: Int { maxY-y }
    }
    init(page: GrayPage) {
        self.page = page
        let w = page.width, h = page.height
        let corners = [0, w-1, w*(h-1), w*h-1]
        let dark = corners.filter { page.bytes[$0] < 20 }.count >= 3
        self.dark = dark
        ink = page.bytes.map { dark ? $0 > 16 : $0 < 239 }
    }

    private func content(_ box: Box) -> Box? {
        var left = box.maxX, top = box.maxY, right = box.x, bottom = box.y, count = 0
        for y in box.y..<box.maxY {
            for x in box.x..<box.maxX where ink[y*width+x] {
                left = min(left,x); right = max(right,x+1)
                top = min(top,y); bottom = max(bottom,y+1)
                count += 1
            }
        }
        guard right-left > width/8 && bottom-top > height/10 && count >= (bottom-top)*(right-left)/35 else { return nil }
        return Box(x: left,y: top,maxX: right,maxY: bottom)
    }

    var safeWindow: CGRect {
        guard let b = content(Box(x: 0, y: 0, maxX: width, maxY: height)),
              b.w > width/2 && b.h > height/2 else { return PageAnalysis.unit }
        // Any single edge mark bounds the crop. Preserve a buffer for fine lines.
        func inset(_ free: Int, _ extent: Int) -> Int {
            min(extent/10, max(0, free - max(4,extent/90)))
        }
        let l = inset(b.x,width), r = inset(width-b.maxX,width)
        let t = inset(b.y,height), d = inset(height-b.maxY,height)
        return page.normalized(x: l,y: t,w: width-l-r,h: height-t-d)
    }

    private func normalized(_ b: Box) -> CGRect {
        page.normalized(x: b.x,y: b.y,w: b.w,h: b.h)
    }

    typealias Both = (left: [CGRect], right: [CGRect])
    func split() throws -> Both {
        guard let main = content(Box(x: 0,y: 0,maxX: width,maxY: height)) else { return ([],[]) }
        return try scan(main, depth: 0)
    }

    private func scan(_ box: Box, depth: Int) throws -> Both {
        try Task.checkCancellation()
        if depth < 6 {
            for vertical in [false,true] {
                let range = vertical ? box.x..<box.maxX : box.y..<box.maxY
                var start: Int?
                let minimum = max(3, (vertical ? width : height)/110)
                var candidates = [(Int,Int)]()
                for pos in range {
                    let gap = vertical
                        ? !(box.y..<box.maxY).contains { ink[$0*width+pos] }
                        : !(box.x..<box.maxX).contains { ink[pos*width+$0] }
                    if gap && start == nil { start = pos }
                    if !gap, let begin = start {
                        if pos-begin >= minimum { candidates.append((begin,pos)) }
                        start = nil
                    }
                }
                for (start,end) in candidates.sorted(by: { $0.1-$0.0 > $1.1-$1.0 }) {
                    var first = box, last = box
                    if vertical { first.maxX = start; last.x = end }
                    else { first.maxY = start; last.y = end }
                    guard let a = content(first), let b = content(last) else { continue }
                    // A narrow title, margin note or isolated bubble is not a panel.
                    func substantial(_ b: Box) -> Bool {
                        guard b.w*b.h >= width*height/27 else { return false }
                        let boundaries = [b.y, b.maxY-1].filter { y in
                            (b.x..<b.maxX).filter { ink[y*width+$0] }.count > b.w/2
                        }.count + [b.x, b.maxX-1].filter { x in
                            (b.y..<b.maxY).filter { ink[$0*width+x] }.count > b.h/2
                        }.count
                        return boundaries >= 2
                    }
                    guard substantial(a) && substantial(b) else { continue }
                    let p = try scan(a,depth: depth+1), q = try scan(b,depth: depth+1)
                    return (p.left + q.left, vertical ? q.right + p.right : p.right + q.right)
                }
            }
        }
        return ([normalized(box)], [normalized(box)])
    }
}
