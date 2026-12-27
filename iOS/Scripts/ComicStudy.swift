import Foundation
import CoreGraphics
import CoreText
import Translation
import Darwin
@testable import NHShelf

private func distance(_ a: String, _ b: String) -> Int {
    let lhs = Array(a), rhs = Array(b)
    var row = Array(0...rhs.count)
    for (i, c) in lhs.enumerated() {
        var next = [i + 1]
        for (j, d) in rhs.enumerated() {
            next.append(min(row[j] + (c == d ? 0 : 1), min(row[j+1], next[j]) + 1))
        }
        row = next
    }
    return row.last!
}

@main struct ComicStudy {
    static func main() async throws {
        let args = CommandLine.arguments
        let target = URL(fileURLWithPath: args[1], isDirectory: true)
        let holdout = args.contains("--holdout")
        let cases = japaneseFixtures(holdout: holdout)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        try FileManager.default.createDirectory(at: target, withIntermediateDirectories: true)
        try encoder.encode(cases).write(to: target.appendingPathComponent("labels.json"))
        var misses = 0, errors = 0, chars = 0, ordering = 0, merged = 0, blank = 0, inversions = 0, regions = 0
        var times: [Int] = []
        var inputs = [String](), recognized = [String]()
        for panel in cases {
            let image = try panel.make()
            try PictureCodec.png(image).write(to: target.appendingPathComponent(panel.name + ".png"))
            let start = Date()
            #if CURRENT_READER
            let blocks = try await PageOCR.recognize(image, source: .japanese, enhanced: !args.contains("--first-pass"))
            #else
            let blocks = try await PageOCR.recognize(image, source: .japanese)
            #endif
            let ms = Int(-start.timeIntervalSinceNow * 1000)
            times.append(ms)
            let rect = CGRect(x: 0, y: 0, width: panel.width, height: panel.height)
            var seen = [Int]()
            var collected = Array(repeating: [String](), count: panel.regions.count)
            var outside = [String]()
            for block in blocks {
                let area = block.frame(in: rect)
                let hits = panel.regions.indices.filter { i in
                    let overlap = area.intersection(panel.regions[i].area)
                    return overlap.width * overlap.height > 0.10 * area.width * area.height
                }
                if hits.count > 1 { merged += 1 }
                if let index = hits.max(by: { i,j in
                    let a = area.intersection(panel.regions[i].area), b = area.intersection(panel.regions[j].area)
                    return a.width * a.height < b.width * b.height
                }) {
                    if !seen.contains(index) { seen.append(index) }
                    collected[index].append(block.text)
                } else { outside.append(block.text) }
            }
            for i in seen.indices { inversions += seen.prefix(i).filter { $0 > seen[i] }.count }
            if panel.regions.isEmpty { blank += blocks.count }
            else { errors += outside.joined().count }
            for (i, region) in panel.regions.enumerated() {
                let text = collected[i].joined().filter { !$0.isWhitespace }
                let truth = region.source
                let diff = distance(truth, text)
                if text.isEmpty { misses += 1 }
                regions += 1
                errors += diff
                chars += truth.count
                if region.vertical && region.columns.count >= 2 {
                    let reversed = region.columns.reversed().joined()
                    if distance(reversed, text) < diff { ordering += 1 }
                }
                inputs.append(truth)
                recognized.append(text)
                print("\(panel.name).\(i+1) | \(truth) | \(text) | \(region.meaning) | edits \(diff)")
            }
            print("page \(panel.name) ms=\(ms) order=\(seen.map { $0 + 1 }) outside=\(outside)")
        }
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        print("total regions=\(regions) missed=\(misses) edits=\(errors)/\(chars) CER=\(String(format: "%.2f", Double(errors) * 100 / Double(chars)))% verticalReversed=\(ordering) bubbleInversions=\(inversions) crossed=\(merged) blankFalse=\(blank) firstMS=\(times[0]) medianMS=\(times.sorted()[times.count/2]) peakBytes=\(usage.ru_maxrss)")
        if #available(macOS 26.4, *) { await compare(inputs, recognized) }
    }

    @available(macOS 26.4, *)
    @concurrent private static func compare(_ inputs: [String], _ recognized: [String]) async {
        let ja = Locale.Language(identifier: "ja"), zh = Locale.Language(identifier: "zh-Hans")
        for strategy in [TranslationSession.Strategy.lowLatency, .highFidelity] {
            let status = await LanguageAvailability(preferredStrategy: strategy).status(from: ja, to: zh)
            let name = strategy == .highFidelity ? "highFidelity" : "lowLatency"
            print("system ja → zh-Hans \(name) \(status)")
            guard case .installed = status else { continue }
            let session = TranslationSession(installedSource: ja, target: zh, preferredStrategy: strategy)
            for (source, strings) in [("reference",inputs),("OCR",recognized)] {
                let batch = strings.enumerated().compactMap { (number, text) -> TranslationSession.Request? in
                    guard !text.isEmpty else { return nil }
                    return .init(sourceText: text, clientIdentifier: String(number))
                }
                let start = Date()
                do {
                    var seen = Set<Int>()
                    for reply in try await session.translations(from: batch) {
                        guard let identifier = reply.clientIdentifier, let index = Int(identifier),
                              String(index) == identifier, strings.indices.contains(index),
                              !strings[index].isEmpty, reply.sourceText == strings[index],
                              seen.insert(index).inserted else {
                            print("unmatched direct reply \(source)")
                            continue
                        }
                        // Leave damaged scalars explicit in the text report. This is
                        // raw Translation output, not a caption from the reader.
                        let visible = reply.targetText.replacingOccurrences(of: "\u{FFFD}", with: "<U+FFFD>")
                        print("\(source) \(index) \(visible)")
                    }
                    print("direct replies \(source) \(seen.count)/\(batch.count)")
                    print("translation \(source) ms=\(Int(-start.timeIntervalSinceNow * 1000))")
                } catch { print("Translation unavailable for \(name)") }
            }
        }
    }
}
