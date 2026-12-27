import Foundation
import CoreGraphics

enum ReaderLanguage: String, Codable, CaseIterable, Sendable {
    case simplified = "zh-Hans", traditional = "zh-Hant", japanese = "ja", english = "en", korean = "ko"
    case spanish = "es", french = "fr", german = "de", italian = "it", portuguese = "pt"
    case russian = "ru", vietnamese = "vi", thai = "th", indonesian = "id", arabic = "ar"

    var title: String {
        switch self {
        case .simplified: "简体中文"
        case .traditional: "繁体中文"
        case .japanese: "日语"
        case .english: "英语"
        case .korean: "韩语"
        default: Locale(identifier: "zh-Hans").localizedString(forLanguageCode: rawValue) ?? rawValue
        }
    }

    static func hint(from card: Card) -> Self? {
        guard card.languageMarks.count == 1, let mark = card.languageMarks.first else { return nil }
        if mark.name == "中文" {
            guard let script = mark.script else { return nil }
            return script == .traditional ? .traditional : .simplified
        }
        return Self.allCases.first { LanguageMark.resolve($0.rawValue).name == mark.name }
    }
}

struct ReaderTranslationOptions: Codable, Hashable, Sendable {
    var enabled = false
    var source: ReaderLanguage?
    var target: ReaderLanguage = .simplified
    var lettering = true
    var preferQuality: Bool?
    var skipRetries: Bool?
    var typeSize: Double?
    var fontSize: Double {
        get { min(26, max(11, typeSize ?? 17)) }
        set { typeSize = min(26, max(11, newValue)) }
    }
}

/// Normalized image coordinates with the upper-left corner as the origin.
/// These are independent of the reader's zoom, page order and side margins.
struct TextBlock: Sendable, Equatable {
    var text: String
    var box: CGRect
    var vertical = false
    var dark = false
    var enclosure: CGRect?
    var confidence: Float = 1
    var retry = false
    enum Role: String, Sendable { case dialogue = "对白", narration = "旁白", graphic = "画面文字", uncertain = "待核对" }
    var role = Role.dialogue
    var canLetter: Bool { role != .uncertain && role != .graphic && confidence >= 0.45 }
    var canConfirmLettering: Bool {
        role == .uncertain && !box.isEmpty && enclosure?.contains(box) == true
    }

    // Repeated katakana set directly on the page often represent a sound,
    // even when Vision is certain about the glyphs. Keep these available
    // in the comparison view without joining or painting over the artwork.
    private var unframedEffect: Bool {
        guard enclosure == nil, role != .uncertain, text.count <= 12 else { return false }
        let kana = text.precomposedStringWithCompatibilityMapping
        guard (4...8).contains(kana.count), kana.count.isMultiple(of: 2),
              kana.unicodeScalars.allSatisfy({ (0x30A1...0x30FA).contains($0.value) || $0.value == 0x30FC })
        else { return false }
        let length = kana.count / 2
        return kana.prefix(length) == kana.suffix(length)
    }

    private func ruby(of main: Self) -> Bool {
        guard main.vertical == vertical, main.enclosure == enclosure,
              main.text.unicodeScalars.contains(where: { (0x3400...0x9fff).contains($0.value) }),
              text.unicodeScalars.allSatisfy({ (0x3041...0x30ff).contains($0.value) }) else { return false }
        let thickness = vertical ? main.box.width : main.box.height
        let minor = vertical ? box.width : box.height
        let gap = vertical ? box.minX - main.box.maxX : main.box.minY - box.maxY
        let span = vertical ? box.height : box.width
        let overlap = vertical ? min(box.maxY,main.box.maxY)-max(box.minY,main.box.minY)
                               : min(box.maxX,main.box.maxX)-max(box.minX,main.box.minX)
        return minor <= thickness * 0.57 && gap >= -0.24 * thickness && gap < thickness * 0.48 && overlap >= 0.8 * span
    }

    /// A single upright glyph is often reported as horizontal. Rejoin only
    /// when it extends one unambiguous, similarly sized vertical column in
    /// the same enclosed field. A small ruby or another speaker stays apart.
    private static func restoreColumns(_ lines: inout [Self], image: CGSize) {
        var removed = Set<Int>()
        let sheet = CGRect(origin:.zero,size:image)
        for (i,mark) in lines.enumerated() where mark.text.count == 1 && mark.enclosure != nil && mark.role != .graphic {
            let rect = mark.frame(in:sheet)
            guard rect.height > rect.width * 0.58, rect.height < rect.width * 1.55 else { continue }
            var matches = [Int]()
            for (j,column) in lines.enumerated() where column.vertical && column.text.count > 1 &&
                      column.enclosure == mark.enclosure && column.role != .graphic && column.dark == mark.dark {
                let main = column.frame(in:sheet)
                let thickness = min(main.width,rect.width)
                let overlap = min(main.maxX,rect.maxX) - max(main.minX,rect.minX)
                let gap = max(main.minY-rect.maxY,rect.minY-main.maxY)
                guard thickness >= max(main.width,rect.width)*0.70, overlap > thickness*0.76,
                      gap > -thickness*0.12, gap < thickness*0.82 else { continue }
                matches.append(j)
            }
            guard matches.count == 1, let j = matches.first, lines[j].text.count < 800 else { continue }
            let column = lines[j]
            lines[j].text = mark.box.minY < column.box.minY ? mark.text + column.text : column.text + mark.text
            lines[j].box = column.box.union(mark.box)
            lines[j].confidence = min(mark.confidence,column.confidence)
            if mark.role == .uncertain { lines[j].role = .uncertain }
            removed.insert(i)
        }
        for i in removed.sorted(by:>) { lines.remove(at:i) }
    }

    static func grouping(_ observations: [Self], image: CGSize, japanese: Bool = false, splitAt: CGFloat? = nil) -> [Self] {
        guard image.width > 0, image.height > 0 else { return [] }
        let page = CGRect(x: 0, y: 0, width: 1, height: 1)
        var lines = observations.prefix(240).compactMap { line -> Self? in
            var cleaned = line
            cleaned.box = line.box.intersection(page)
            cleaned.text = line.text.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !cleaned.box.isNull, !cleaned.box.isEmpty,
                  !cleaned.text.isEmpty, cleaned.text.count <= 800 else { return nil }
            if japanese && cleaned.unframedEffect { cleaned.role = .graphic }
            return cleaned
        }
        if japanese {
            let all = lines
            lines.removeAll { small in all.contains { small.ruby(of: $0) } }
            restoreColumns(&lines,image:image)
        }
        // Adjacent vertical Japanese columns read right-to-left. Keep spatially
        // distinct balloons separate even when they share a baseline.
        lines.sort { lhs, rhs in
            if lhs.vertical != rhs.vertical { return !lhs.vertical }
            if lhs.vertical { return lhs.box.maxX > rhs.box.maxX }
            return lhs.box.minY < rhs.box.minY
        }
        var groups: [(full: Self, last: CGRect, lines: Int)] = []
        for line in lines {
            let rect = line.box
            var best: Int?
            var minimum = CGFloat.infinity
            for index in groups.indices {
                let item = groups[index]
                guard item.full.role != .graphic, line.role != .graphic,
                      item.full.vertical == line.vertical, item.lines < 8, item.full.enclosure == line.enclosure,
                      item.full.dark == line.dark,
                      line.text.count + item.full.text.count < 800 else { continue }
                let prev = item.last
                let thickness = line.vertical ? rect.width : rect.height
                let prior = line.vertical ? prev.width : prev.height
                let gap = line.vertical ? prev.minX - rect.maxX : rect.minY - prev.maxY
                let overlap = line.vertical ? min(rect.maxY, prev.maxY) - max(rect.minY, prev.minY)
                                            : min(rect.maxX, prev.maxX) - max(rect.minX, prev.minX)
                let span = line.vertical ? min(rect.height, prev.height) : min(rect.width, prev.width)
                if let splitAt, (rect.midX < splitAt) != (prev.midX < splitAt) { continue }
                let sameBalloon = line.enclosure != nil
                guard min(thickness, prior) >= max(thickness, prior) * 0.54,
                      gap > -0.24 * thickness, gap < (sameBalloon ? 1.24 : 0.8) * thickness,
                      overlap >= (sameBalloon ? 0.3 : 0.53) * span, gap < minimum else { continue }
                let union = item.full.box.union(rect)
                let area = union.width * union.height
                guard area < 0.15, !groups.enumerated().contains(where: { i, other in
                    i != index && union.intersects(other.full.box)
                }) else { continue }
                best = index
                minimum = gap
            }
            if let best {
                let join = line.vertical || (line.text.first?.isASCII == false && groups[best].full.text.last?.isASCII == false)
                groups[best].full.text += (join ? "" : " ") + line.text
                groups[best].full.box = groups[best].full.box.union(rect)
                groups[best].full.confidence = min(groups[best].full.confidence, line.confidence)
                if line.role == .uncertain { groups[best].full.role = .uncertain }
                groups[best].last = rect
                groups[best].lines += 1
            } else { groups.append((line, rect, 1)) }
        }
        let order = groups.map(\.full).filter { $0.text.contains(where: \.isLetter) }
        func rows(_ items: [Self]) -> [Self] {
            // Form a row against a fixed leading edge rather than using a
            // non-transitive "close enough" comparator inside a sort.
            var remaining = items.sorted { $0.box.minY < $1.box.minY }
            var result = [Self]()
            while let first = remaining.first {
                var band = [Self]()
                remaining.removeAll { item in
                    let dy = item.box.minY - first.box.minY
                    let near = min(0.05, min(first.box.height, item.box.height) * 0.45)
                    if dy <= near { band.append(item); return true }
                    return false
                }
                let rtl = japanese || band.allSatisfy(\.vertical)
                band.sort { rtl ? $0.box.midX > $1.box.midX : $0.box.midX < $1.box.midX }
                result.append(contentsOf: band)
            }
            return result
        }
        if let splitAt {
            let left = rows(order.filter { $0.box.midX < splitAt })
            let right = rows(order.filter { $0.box.midX >= splitAt })
            return japanese ? right + left : left + right
        }
        return rows(order)
    }

    func frame(in image: CGRect) -> CGRect {
        CGRect(x: image.minX + box.minX * image.width, y: image.minY + box.minY * image.height,
               width: box.width * image.width, height: box.height * image.height).intersection(image)
    }
}

struct PageCaption: Sendable, Equatable {
    /// A hidden caption may contain a perfectly good translation. Keep the
    /// renderer's decision separate from the recognized and translated text.
    enum Placement: Sendable, Equatable {
        case unmeasured, placed, review, artwork, tight, overlap, oversized

        var explanation: String? {
            switch self {
            case .unmeasured, .placed: nil
            case .review: "原文待核对"
            case .artwork: "保留画面文字"
            case .tight: "气泡放不下完整译文"
            case .overlap: "会遮挡相邻文字"
            case .oversized: "会遮挡大面积画面"
            }
        }
    }

    var initialPlacement: Placement {
        if original.role == .graphic { return .artwork }
        return original.canLetter || (reviewed && original.canConfirmLettering) ? .unmeasured : .review
    }

    let original: TextBlock
    let translation: String
    var fontSize: Double?
    // The user can confirm a doubtful reading, never a guessed placement.
    // Keep the original detector confidence and drawing classification.
    var reviewed = false

    /// Reject damaged output at both the retry boundary and final placement.
    /// Punctuation and short interjections are valid; do not infer meaning
    /// from the length of a string or the alphabet it uses.
    static func usableText(_ input: String?) -> String? {
        guard let value = input?.trimmingCharacters(in: .whitespacesAndNewlines),
              !value.isEmpty, !value.unicodeScalars.contains("\u{FFFD}") else { return nil }
        return value
    }

    /// Translation batches may be returned in a different order. Never place
    /// a response by position, and leave unrecognized/unchanged text intact.
    static func mapped(_ blocks: [TextBlock], replies: [String: String]) -> [Self] {
        blocks.enumerated().compactMap { index, block in
            guard let text = usableText(replies[String(index)]), text != block.text else { return nil }
            return Self(original: block, translation: text)
        }
    }
}
