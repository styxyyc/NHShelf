// Appended only to a temporary Xcode test source by compare_ui.py.
// Observe the exact Vision results for known test drawings. No account or
// document is read. Geometry and scores match ComicStudy's macOS protocol.
import CryptoKit
import Darwin
import UIKit

private struct JapanesePageProbe: Codable {
    let mode: String
    let trial: Int
    let page: String
    let sha256: String
    let ms: Double
    let processPeakBytes: Int64
    let inputs: [String]
    let outputs: [String]
    let order: [Int]
    let crossed: Int
    let outside: [String]
    let reversed: Int
    let edits: Int
    let characters: Int
    let missed: Int
    let inversions: Int

    static func distance(_ a: String, _ b: String) -> Int {
        let lhs = Array(a), rhs = Array(b)
        var row = Array(0...rhs.count)
        for (i,c) in lhs.enumerated() {
            var next = [i+1]
            for (j,d) in rhs.enumerated() {
                next.append(min(row[j] + (c == d ? 0 : 1), min(row[j+1],next[j])+1))
            }
            row = next
        }
        return row.last!
    }
}

extension NHShelfTests {
    @MainActor func testProfileJapanese() async throws {
        var layouts: [(JapanesePanel,[PageCaption],Bool)] = []
        for trial in 1...PROBE_RUNS {
            let modes = trial.isMultiple(of: 2) ? Array(PROBE_MODES.reversed()) : PROBE_MODES
            for enhanced in modes {
                for page in japaneseFixtures(holdout:false) + japaneseFixtures(holdout:true) {
                    let drawing = try page.make()
                    let png = try PictureCodec.png(drawing)
                    let fingerprint = SHA256.hash(data: png).map { String(format: "%02x", $0) }.joined()
                    let started = CACurrentMediaTime()
                    let blocks = try await PageOCR.recognize(drawing,source:.japanese,enhanced:enhanced)
                    let elapsed = (CACurrentMediaTime()-started)*1000
                    var memory = rusage()
                    getrusage(RUSAGE_SELF, &memory)
                    let sheet = CGRect(x:0,y:0,width:page.width,height:page.height)
                    var collected = Array(repeating:[String](),count:page.regions.count)
                    var seen = [Int](), outside = [String]()
                    var matches = Array(repeating:[TextBlock](),count:page.regions.count)
                    var merged = 0
                    for block in blocks {
                        let area = block.frame(in:sheet)
                        let hits = page.regions.indices.filter { i in
                            let box = area.intersection(page.regions[i].area)
                            return box.width * box.height > 0.10 * area.width * area.height
                        }
                        if hits.count > 1 { merged += 1 }
                        if let index = hits.max(by: { i,j in
                            let a = area.intersection(page.regions[i].area), b = area.intersection(page.regions[j].area)
                            return a.width * a.height < b.width * b.height
                        }) {
                            if !seen.contains(index) { seen.append(index) }
                            collected[index].append(block.text)
                            if hits.count == 1 { matches[index].append(block) }
                        } else { outside.append(block.text) }
                    }
                    if trial == 1 {
                        let captions = page.regions.indices.compactMap { n -> PageCaption? in
                            guard collected[n].count == 1, let block = matches[n].first else { return nil }
                            return PageCaption(original:block,translation:page.regions[n].meaning)
                        }
                        layouts.append((page,captions,enhanced))
                    }
                    let text = collected.map { $0.joined().filter { !$0.isWhitespace } }
                    let inputs = page.regions.map(\.source)
                    var errors = inputs.isEmpty ? 0 : outside.joined().count
                    var reversed = 0, inversions = 0
                    for i in seen.indices { inversions += seen.prefix(i).filter { $0 > seen[i] }.count }
                    for (i,region) in page.regions.enumerated() {
                        let edits = JapanesePageProbe.distance(inputs[i], text[i])
                        errors += edits
                        if region.vertical && region.columns.count > 1 &&
                            JapanesePageProbe.distance(region.columns.reversed().joined(),text[i]) < edits {
                            reversed += 1
                        }
                    }
                    let probe = JapanesePageProbe(mode: enhanced ? "enhanced":"default",trial:trial,page:page.name,
                        sha256:fingerprint, ms:elapsed,processPeakBytes:Int64(memory.ru_maxrss),
                        inputs:inputs,outputs:text,order:seen.map { $0+1 }, crossed:merged, outside:outside,
                        reversed:reversed, edits:errors, characters:inputs.joined().count,
                        missed:text.filter(\.isEmpty).count, inversions:inversions)
                    let record = try JSONEncoder().encode(probe)
                    print("NH_VISION " + String(decoding:record,as:UTF8.self))
                }
            }
        }
        // Render with each revision's real lettering layer only after every
        // timed pass, so the rendered panels don't raise the OCR high water mark.
        for (page,captions,enhanced) in layouts {
            try autoreleasepool {
                let image = try page.make()
                let width: CGFloat = UIDevice.current.userInterfaceIdiom == .pad ? 780 : 424
                let size = CGSize(width:width,height:width*CGFloat(image.height)/CGFloat(image.width))
                let container = UIImageView(image: UIImage(cgImage:image))
                container.frame = CGRect(origin:.zero,size:size)
                let layer = ReaderLettering(frame:container.bounds)
                container.addSubview(layer)
                layer.display(captions)
                layer.layoutIfNeeded()
                let labels = layer.subviews.compactMap { $0 as? UILabel }.filter { !$0.isHidden && !$0.frame.isEmpty }
                var overlaps = 0
                for (index,label) in labels.enumerated() {
                    overlaps += labels.prefix(index).filter { $0.frame.intersects(label.frame) }.count
                }
                let crop = labels.filter { label in
                    let required = label.sizeThatFits(CGSize(width:max(1,label.bounds.width-2),height:.greatestFiniteMagnitude))
                    return required.height > label.bounds.height || !layer.bounds.contains(label.frame)
                }.count
                let mode = enhanced ? "enhanced" : "default"
                let layout: [String:Any] = [
                    "page":page.name, "mode":mode, "placed":labels.count, "eligible":captions.count,
                    "below11":labels.filter { $0.font.pointSize < 11 }.count, "overlap":overlaps, "clipped":crop
                ]
                let record = try JSONSerialization.data(withJSONObject:layout,options:[.sortedKeys])
                print("NH_LETTERING " + String(decoding:record,as:UTF8.self))
                let format = UIGraphicsImageRendererFormat()
                format.scale = 2
                let screenshot = UIGraphicsImageRenderer(size:size,format:format).image { output in
                    container.layer.render(in:output.cgContext)
                }
                let item = XCTAttachment(image:screenshot,quality:.original)
                item.name = "NH-lettering-\(mode)-\(page.name)"
                item.lifetime = .keepAlways
                add(item)
            }
        }
    }
}

