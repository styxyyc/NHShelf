import CoreGraphics
import Foundation

/// A small brightness map in original, top-left page coordinates. Built off the
/// UI thread only when a visible page actually needs analysis.
struct GrayPage: Sendable {
    let width, height: Int
    let bytes: [UInt8]

    init?(_ image: CGImage, limit: Int = 344) {
        let ratio = min(1, CGFloat(limit) / CGFloat(max(image.width,image.height)))
        width = max(1, Int(CGFloat(image.width) * ratio))
        height = max(1, Int(CGFloat(image.height) * ratio))
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width,
                                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
              let data = context.data else { return nil }
        let destination = CGRect(x: 0, y: 0, width: width, height: height)
        context.setFillColor(gray: 1, alpha: 1)
        context.fill(destination)
        context.interpolationQuality = .medium
        context.draw(image, in: destination)
        bytes = Array(UnsafeBufferPointer(start: data.assumingMemoryBound(to: UInt8.self), count: width*height))
    }

    func normalized(x: Int, y: Int, w: Int, h: Int) -> CGRect {
        CGRect(x: CGFloat(x) / CGFloat(width), y: CGFloat(y) / CGFloat(height),
               width: CGFloat(w) / CGFloat(width), height: CGFloat(h) / CGFloat(height))
    }

    var centralDivider: CGFloat? {
        guard Double(width) > 1.23 * Double(height), width > 40 else { return nil }
        let center = width / 2
        for delta in 0...max(1, width / 28) {
            for x in [center - delta, center + delta] {
                var dark = 0, light = 0
                for y in 0..<height {
                    let v = bytes[y * width + x]
                    if v < 82 { dark += 1 }
                    if v > 194 { light += 1 }
                }
                if max(dark,light) > height * 9 / 10 && abs(delta) < width / 50 {
                    return CGFloat(x) / CGFloat(width)
                }
            }
        }
        return nil
    }

    /// Identify the connected light or dark field surrounding a line. A
    /// balloon border or a panel rule splits the flood. Do not expand an
    /// overlay into a large outer page field or a textured drawing.
    func constrain(_ lines: [TextBlock]) throws -> [TextBlock] {
        try analyze(lines,findGap:false).lines
    }

    struct Analysis {
        var lines: [TextBlock]
        var gaps: [CGRect] = []
        var gap: CGRect? { gaps.first }
    }

    func analyze(_ lines: [TextBlock], findGap: Bool) throws -> Analysis {
        guard (!lines.isEmpty || findGap), width > 6, height > 6 else { return Analysis(lines:lines) }
        var marks = [Int](repeating: -1, count: bytes.count)
        var components = [CGRect?]()
        var pending = [Int]()
        func label(_ origin: Int) -> Int {
            if marks[origin] >= 0 { return marks[origin] }
            let key = components.count
            let dark = bytes[origin] <= 68
            var left = width, right = 0, top = height, bottom = 0, count = 0
            func push(_ p: Int) {
                if marks[p] < 0 && (dark ? bytes[p] <= 68 : bytes[p] >= 202) {
                    marks[p] = key
                    pending.append(p)
                }
            }
            push(origin)
            while let i = pending.popLast() {
                let x = i % width, y = i / width
                left = min(left,x); right = max(right,x)
                top = min(top,y); bottom = max(bottom,y)
                count += 1
                if x > 0 { push(i-1) }
                if x+1 < width { push(i+1) }
                if y > 0 { push(i-width) }
                if y+1 < height { push(i+width) }
            }
            let w = right - left + 1, h = bottom - top + 1
            let compact = w > 5 && h > 5 && count > w*h/2 && w*h < width*height*44/100
            components.append(compact && left > 0 && top > 0 && right < width-1 && bottom < height-1
                ? normalized(x: left,y: top,w: w,h: h) : nil)
            return key
        }

        let area = CGRect(x: 0,y: 0,width: width,height: height)
        let tagged = try lines.map { line in
            try Task.checkCancellation()
            var result = line
            let r = line.frame(in: area).integral.insetBy(dx: -2,dy: -2).intersection(area)
            guard r.width > 1, r.height > 1 else { return result }
            let x1 = Int(r.minX), x2 = Int(r.maxX)-1, y1 = Int(r.minY), y2 = Int(r.maxY)-1
            var points = [Int]()
            for x in x1...x2 { points.append(y1*width+x); points.append(y2*width+x) }
            for y in y1...y2 { points.append(y*width+x1); points.append(y*width+x2) }
            let dark = points.filter { bytes[$0] < 104 }.count > points.count / 2
            result.dark = dark
            var votes = [Int: Int]()
            for p in points where dark ? bytes[p] <= 68 : bytes[p] >= 202 {
                votes[label(p),default: 0] += 1
            }
            if let best = votes.max(by: { $0.value < $1.value }), best.value >= points.count / 3,
               let rect = components[best.key], rect.contains(CGPoint(x: line.box.midX,y: line.box.midY)),
               rect.width >= line.box.width * 0.95 && rect.height >= line.box.height * 0.95 {
                result.enclosure = rect
            } else if (votes.values.max() ?? 0) < points.count * 2 / 3 {
                result.role = .graphic
            } else {
                result.role = .narration
            }
            if line.confidence < 0.45 { result.role = .uncertain }
            return result
        }
        guard findGap else { return Analysis(lines:tagged) }

        // Look at the same connected fields, on a sparse grid. Only consider
        // enclosed paper with ink in its interior and a blank margin. There
        // must be a gap in the projection between separate glyph-like shapes.
        for y in stride(from:3,to:height-3,by:6) {
            try Task.checkCancellation()
            for x in stride(from:3,to:width-3,by:6) {
                let p = y*width+x
                if marks[p] < 0 && (bytes[p] >= 202 || bytes[p] <= 68) { _ = label(p) }
            }
        }
        var candidates = [(box:CGRect,score:Int)]()
        for (index,bounds) in components.enumerated() {
            guard let box = bounds, box.width*box.height < 0.28,
                  !tagged.contains(where:{ $0.box.intersects(box) }) else { continue }
            try Task.checkCancellation()
            let r = TextBlock(text:"",box:box).frame(in:area)
            let w = Int(r.width.rounded()), h = Int(r.height.rounded())
            guard w >= 16 && h >= 16 else { continue }
            var columns = [Bool](repeating:false,count:w), rows = [Bool](repeating:false,count:h)
            var ink = 0, inside = 0, light = 0
            let borderX = max(2,w/12), borderY = max(2,h/12)
            let x0 = Int(r.minX.rounded()), y0 = Int(r.minY.rounded())
            guard x0 >= 0, y0 >= 0, x0+w <= width, y0+h <= height else { continue }
            for y in borderY..<h-borderY {
                let p = (y0+y)*width+x0
                for x in borderX..<w-borderX where marks[p+x] == index {
                    inside += 1
                    if bytes[p+x] > 128 { light += 1 }
                }
            }
            guard inside > (w-borderX*2)*(h-borderY*2)*6/10 else { continue }
            let paper = light > inside/2
            for y in borderY..<h-borderY {
                let p = (y0+y)*width+x0
                for x in borderX..<w-borderX where (paper ? bytes[p+x] < 100 : bytes[p+x] > 170) {
                    ink += 1
                    columns[x] = true
                    rows[y] = true
                }
            }
            guard ink >= max(12,w*h/125), ink < w*h/4,
                  let l = columns.firstIndex(of:true), let r = columns.lastIndex(of:true),
                  let t = rows.firstIndex(of:true), let b = rows.lastIndex(of:true),
                  l > borderX, r < w-1-borderX, t > borderY, b < h-1-borderY,
                  r-l >= 5, b-t >= 5,
                  (columns[l...r].contains(false) || rows[t...b].contains(false)) else { continue }
            candidates.append((box,ink))
        }
        // Keep a small, nonoverlapping set. Ink islands nested inside a
        // field do not deserve a second translation of the same speech.
        var gaps = [CGRect]()
        for field in candidates.sorted(by:{ $0.score > $1.score }) where !gaps.contains(where:{ $0.intersects(field.box) }) {
            gaps.append(field.box)
            if gaps.count == 2 { break }
        }
        return Analysis(lines:tagged,gaps:gaps)
    }
}
