import Foundation
import CoreGraphics
import NaturalLanguage
import Vision
import Translation
import Observation

struct LanguagePair: Hashable, Sendable {
    var source: String
    var target: String
    var from: Locale.Language { Locale.Language(identifier: source) }
    var to: Locale.Language { Locale.Language(identifier: target) }

    var title: String {
        func display(_ code: String) -> String {
            ReaderLanguage(rawValue: code)?.title ?? Locale(identifier: "zh-Hans").localizedString(forIdentifier: code) ?? code
        }
        return display(source) + " → " + display(target)
    }
}

enum TranslationResult: Sendable, Equatable {
    case ready([PageCaption])
    case noText, sameLanguage, unidentified, unsupported, failed
    case needsLanguages(LanguagePair)

    var label: String {
        switch self {
        case .ready(let captions): "译文对照 · \(captions.count) 处"
        case .noText: "未识别到文字"
        case .sameLanguage: "原文与译文语言相同"
        case .unidentified: "请选择原文语言"
        case .unsupported: "系统暂不支持这组语言"
        case .failed: "翻译未完成"
        case .needsLanguages: "准备翻译语言"
        }
    }
}

enum PageOCR {
    typealias DetailImage = @Sendable () async throws -> CGImage

    @concurrent private static func observations(_ image: CGImage, source: ReaderLanguage?,
                                                 correction: Bool) async throws -> [TextBlock] {
        try Task.checkCancellation()
        var request = RecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.minimumTextHeightFraction = 0.005
        request.usesLanguageCorrection = correction
        let preferred = source.map { Locale.Language(identifier: $0.rawValue) }
        let match = preferred.flatMap { language in
            request.supportedRecognitionLanguages.first { $0.languageCode == language.languageCode &&
                (language.languageCode != "zh" || $0.script == language.script) }
        }
        if let match { request.recognitionLanguages = [match] }
        request.automaticallyDetectsLanguage = match == nil
        let result = try await request.perform(on: image)
        try Task.checkCancellation()
        return result.prefix(240).compactMap { line in
            let candidates = line.topCandidates(4)
            guard let best = candidates.first, best.confidence >= 0.28 else { return nil }
            let box = line.boundingBox.verticallyFlipped().cgRect
            let width = box.width * CGFloat(image.width), height = box.height * CGFloat(image.height)
            let upright = line.textDirection == .topToBottom || (height > width * 1.6 && best.string.count > 1)
            // Favor full-width Japanese script over an equally likely OCR
            // fragment containing only symbols. Never invent missing characters.
            let native = candidates.filter { candidate in
                candidate.confidence >= best.confidence - 0.04 &&
                    candidate.string.unicodeScalars.contains { (0x3041...0x30ff).contains($0.value) }
            }
            let chosen = (source == .japanese && !best.string.contains(where: \.isLetter) ? native.first : nil) ?? best
            let text = chosen.string.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !text.isEmpty && text.count <= 800 && width > 1 && height > 1 else { return nil }
            let uncertain = candidates.dropFirst().contains { $0.confidence >= chosen.confidence-0.05 && $0.string != text }
            let pixelsPerCharacter = (upright ? height : width) / CGFloat(max(1, text.count))
            return TextBlock(text: text, box: box, vertical: upright, confidence: chosen.confidence,
                             retry: chosen.confidence < 0.45 || (chosen.confidence < 0.65 &&
                                (uncertain || pixelsPerCharacter < 20 || text.contains("�"))))
        }
    }

    @concurrent static func recognize(_ image: CGImage, source: ReaderLanguage?, enhanced: Bool = false,
                                      detail: DetailImage? = nil) async throws -> [TextBlock] {
        let first = try await observations(image, source: source, correction: true)
        guard !first.isEmpty || (enhanced && (source == .japanese || source == nil)) else { return [] }
        let page = GrayPage(image)
        let size = CGSize(width:image.width,height:image.height)
        let japanese = source == .japanese || (source == nil && !first.isEmpty &&
            PageTranslator.language(first,explicit:nil,hint:nil) == "ja")
        let unknown = source == nil && first.isEmpty
        let layout = try page?.analyze(first,findGap:enhanced && (japanese || unknown))
        var lines = layout?.lines ?? first
        if enhanced {
            let gaps = layout?.gaps ?? []
            let partial = japanese ? lines.indices.first { i in
                let line = lines[i]
                guard let field = line.enclosure, line.text.count == 1, line.confidence < 0.65,
                      line.role != .graphic, !line.vertical,
                      line.box.width * size.width > line.box.height * size.height * 1.5 else { return false }
                return !lines.indices.contains { $0 != i && lines[$0].box.intersects(field) }
            } : nil
            let weak = lines.indices.filter { lines[$0].retry && lines[$0].text.count >= 2 }
                .min { lines[$0].confidence < lines[$1].confidence }
            // Share a single high-resolution decode. Bound all work to two
            // regions, at most two variants each, on a still-visible page.
            if !gaps.isEmpty || partial != nil || weak != nil {
                try Task.checkCancellation()
                let detailed = (try? await detail?()) ?? image
                try Task.checkCancellation()
                if let i = partial, let field = lines[i].enclosure {
                    let old = lines[i]
                    if let recovered = try await balloon(detailed,field:field,knownJapanese:true),
                       recovered.text.count <= 3, recovered.text.contains(old.text),
                       recovered.confidence >= old.confidence, recovered.vertical == old.vertical,
                       recovered.box.intersection(old.box).width > old.box.width * 0.5 {
                        lines[i] = recovered
                    }
                } else if let index = weak {
                    let original = lines[index]
                    let alternatives = (try? await recognizeRegion(detailed,region:original.box,source:source,
                                                                  dark:original.dark,manual:false)) ?? []
                    try Task.checkCancellation()
                    if let other = alternatives.first(where:{ replacement($0,improves:original) }) {
                        lines[index].text = other.text
                        lines[index].confidence = other.confidence
                        if lines[index].role == .uncertain { lines[index].role = .dialogue }
                    }
                }
                for field in gaps.prefix(partial == nil && weak == nil ? 2 : 1) {
                    if let found = try await balloon(detailed,field:field,knownJapanese:japanese) {
                        lines.append(found)
                    }
                }
            }
        }
        return TextBlock.grouping(lines,image:size,japanese:japanese || (unknown && !lines.isEmpty),
                                  splitAt:page?.centralDivider)
    }

    /// Suppress a printed outline on the first crop. If this hid any text or
    /// yielded no reliable line, retry with the original margins. For a page
    /// with no source hint, require kana evidence from automatic recognition.
    private static func balloon(_ original: CGImage, field: CGRect, knownJapanese: Bool) async throws -> TextBlock? {
        let w = CGFloat(original.width), h = CGFloat(original.height)
        let edge = min(field.width*w,field.height*h)*0.025
        for corrected in [true,false] {
            try Task.checkCancellation()
            let area = corrected ? field.insetBy(dx:edge/w,dy:edge/h) : field
            let local = (try? await recognizeRegion(original,region:area,source:knownJapanese ? .japanese : nil,
                                                     singleCorrection:corrected)) ?? []
            try Task.checkCancellation()
            guard local.count == 1, var candidate = local.first, candidate.confidence >= 0.45,
                  field.contains(CGPoint(x:candidate.box.midX,y:candidate.box.midY)) else { continue }
            let scalars = candidate.text.unicodeScalars
            guard scalars.filter({ (0x3041...0x30ff).contains($0.value) || (0x3400...0x9fff).contains($0.value) }).count >= 2,
                  knownJapanese || scalars.contains(where:{ (0x3041...0x3096).contains($0.value) ||
                                                         (0x30a1...0x30fa).contains($0.value) }) else { continue }
            // A newly recovered field is offered for comparison and editing.
            // Its geometry alone can never justify hiding the artwork.
            candidate.enclosure = field
            candidate.role = .uncertain
            return candidate
        }
        return nil
    }

    static func replacement(_ candidate: TextBlock, improves current: TextBlock) -> Bool {
        guard candidate.confidence > current.confidence + 0.08, candidate.vertical == current.vertical,
              candidate.text != current.text, current.text.count >= 2 else { return false }
        let common = Set(candidate.text).intersection(Set(current.text))
        // A Set cannot distinguish two small っ or the order of ?! and !?.
        // Precomposed ぎ and ぱ also carry marks, not just the spacing ゛゜.
        let preserved = "ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶー!?、。,.…゛゜"
        var rest = candidate.text.precomposedStringWithCompatibilityMapping[...]
        for kana in current.text.precomposedStringWithCompatibilityMapping {
            let marked = String(kana).decomposedStringWithCanonicalMapping.unicodeScalars
                .contains { $0.value == 0x3099 || $0.value == 0x309A }
            guard marked || preserved.contains(kana) else { continue }
            guard let match = rest.firstIndex(of: kana) else { return false }
            rest = rest[rest.index(after: match)...]
        }
        guard common.count * 2 >= Set(current.text).count,
              abs(current.text.count-candidate.text.count) <= max(2,current.text.count/4) else { return false }
        let overlap = current.box.intersection(candidate.box)
        return overlap.width * overlap.height > 0.54 * current.box.width * current.box.height
    }

    @concurrent static func recognizeRegion(_ original: CGImage, region: CGRect, source: ReaderLanguage?,
                                            dark: Bool? = nil, manual: Bool = true,
                                            singleCorrection: Bool? = nil) async throws -> [TextBlock] {
        let unit = CGRect(x: 0,y: 0,width: 1,height: 1)
        let rect = region.standardized.intersection(unit)
        guard !rect.isEmpty && !rect.isNull else { return [] }
        let w = CGFloat(original.width), h = CGFloat(original.height)
        let page = CGRect(x: 0,y: 0,width: w,height: h)
        let pad = manual ? 0 : min(rect.width*w,rect.height*h) * 0.14
        let area = CGRect(x: rect.minX*w,y: rect.minY*h,width: rect.width*w,height: rect.height*h)
            .insetBy(dx: -pad,dy: -pad).integral.intersection(page)
        guard area.width >= 6 && area.height >= 6, let crop = original.cropping(to: area),
              let probe = GrayPage(crop, limit: 144), let lo = probe.bytes.min(), let hi = probe.bytes.max(),
              Int(hi)-Int(lo) > 35 else { return [] }
        let invert = dark ?? (probe.bytes.filter { $0 < 102 }.count > probe.bytes.count / 2)
        let scale = min(2.5, 1450 / max(area.width,area.height))
        let outer: CGFloat = 24
        let inside = CGRect(x: outer, y: outer, width: (area.width*scale).rounded(), height: (area.height*scale).rounded())
        guard inside.width > 2 && inside.height > 2 else { return [] }
        let width = Int(inside.width + outer*2), height = Int(inside.height + outer*2)
        var best = [TextBlock]()
        for corrected in singleCorrection.map({ [$0] }) ?? [false,true] {
            try Task.checkCancellation()
            guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width,
                                          space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
                  let bytes = context.data?.assumingMemoryBound(to: UInt8.self) else { break }
            let bounds = CGRect(x: 0,y: 0,width: width,height: height)
            context.setFillColor(gray: invert ? 0 : 1, alpha: 1)
            context.fill(bounds)
            context.interpolationQuality = .high
            context.draw(crop, in: inside)
            let table: [UInt8] = (0...255).map { value in
                let light = invert ? 255 - value : value
                return UInt8(clamping: corrected ? light : (light-128)*3/2 + 128)
            }
            if invert || !corrected {
                for i in 0..<(width*height) { bytes[i] = table[Int(bytes[i])] }
            }
            guard let bitmap = context.makeImage() else { break }
            let all = try await observations(bitmap, source: source, correction: corrected)
            let lines = all.compactMap { item -> TextBlock? in
                let b = item.frame(in: bounds).intersection(inside)
                guard !b.isNull, !b.isEmpty, item.text.contains(where: \.isLetter) else { return nil }
                var line = item
                line.dark = invert
                line.box = CGRect(x: (area.minX+(b.minX-inside.minX)*area.width/inside.width)/w,
                                  y: (area.minY+(b.minY-inside.minY)*area.height/inside.height)/h,
                                  width: b.width/inside.width*area.width/w, height: b.height/inside.height*area.height/h)
                line.role = line.confidence < 0.45 ? .uncertain : .dialogue
                return line
            }
            func score(_ rows: [TextBlock]) -> Float { rows.reduce(0) { $0 + Float(min(100,$1.text.count)) * $1.confidence } }
            if score(lines) > score(best) { best = lines }
            if best.count == 1 && best[0].confidence >= 0.9 { break }
        }
        if !manual { return best }
        let constrained = try GrayPage(original)?.constrain(best) ?? best
        return TextBlock.grouping(constrained, image: page.size, japanese: source == .japanese)
    }
}

enum PageTranslator {
    static func language(_ blocks: [TextBlock], explicit: ReaderLanguage?, hint: ReaderLanguage?) -> String? {
        if let explicit { return explicit.rawValue }
        let text = blocks.map(\.text).joined(separator: "\n")
        if text.range(of: #"[\u3041-\u309F\u30A1-\u30FA]"#, options: .regularExpression) != nil { return "ja" }
        let recognizer = NLLanguageRecognizer()
        if let hint { recognizer.languageHints = [NLLanguage(rawValue: hint.rawValue): 0.7] }
        recognizer.processString(text)
        let language = recognizer.dominantLanguage
        if let hint, text.count < 9 || language == .undetermined || language == nil { return hint.rawValue }
        guard let language, language != .undetermined else { return nil }
        return language.rawValue
    }

    @concurrent static func translate(_ blocks: [TextBlock], pair: LanguagePair, quality: Bool = false,
                                      terms: [TranslationTerm] = []) async throws -> TranslationResult {
        guard !blocks.isEmpty else { return .noText }
        let protected = blocks.map { ProtectedText($0.text, terms: terms, target: ReaderLanguage(rawValue: pair.target) ?? .simplified) }
        if pair.from.languageCode == pair.to.languageCode {
            guard pair.from.languageCode == "zh", pair.to.script != pair.from.script else { return .sameLanguage }
            let transform = StringTransform("Traditional-Simplified")
            let captions = blocks.enumerated().compactMap { index, block -> PageCaption? in
                let input = protected[index]
                let converted = input.text.applyingTransform(transform, reverse: pair.target == "zh-Hant")
                guard let text = PageCaption.usableText(input.exact ?? converted.flatMap(input.restore)),
                      text != block.text else { return nil }
                return PageCaption(original: block, translation: text)
            }
            return captions.isEmpty ? .sameLanguage : .ready(captions)
        }
        if #available(macOS 26.4, iOS 26.4, *), quality {
            do {
                let result = try await system(blocks, inputs: protected, pair: pair, quality: true)
                if case .ready = result { return result }
            } catch is CancellationError { throw CancellationError() }
            catch { /* model became unavailable, retry via the existing strategy */ }
        }
        try Task.checkCancellation()
        return try await confirmLanguageNeed {
            try await system(blocks, inputs: protected, pair: pair, quality: false)
        }
    }

    // A cold system session can report a missing pair immediately after
    // availability returned installed. Verify once in a fresh session before
    // showing the download action. This path never starts a download.
    static func confirmLanguageNeed(_ attempt: () async throws -> TranslationResult) async throws -> TranslationResult {
        let first = try await attempt()
        guard case .needsLanguages = first else { return first }
        // Consecutive status calls can all say "supported" for a fraction
        // of a second while the installed service starts. Wait only before
        // showing a preparation action, and abandon the wait on page turns.
        try await Task.sleep(for: .milliseconds(450))
        try Task.checkCancellation()
        return try await attempt()
    }

    /// A non-unique identifier is ambiguous even if the first response
    /// looks valid. Leave it out so the caller retries that bubble alone.
    static func checkedBatch(_ rows: [TranslationSession.Response], inputs: [ProtectedText],
                             range: Range<Int>) -> [String:String] {
        let groups = Dictionary(grouping: rows, by: \.clientIdentifier)
        var values = [String:String]()
        for index in range where inputs.indices.contains(index) && inputs[index].exact == nil {
            let key = String(index)
            guard let matching = groups[key], matching.count == 1, let reply = matching.first,
                  reply.sourceText == inputs[index].text,
                  let text = PageCaption.usableText(inputs[index].restore(reply.targetText)) else { continue }
            values[key] = text
        }
        return values
    }

    @concurrent private static func system(_ blocks: [TextBlock], inputs: [ProtectedText],
                                           pair: LanguagePair, quality: Bool) async throws -> TranslationResult {
        let service: LanguageAvailability
        if #available(macOS 26.4, iOS 26.4, *) {
            service = LanguageAvailability(preferredStrategy: quality ? .highFidelity : .lowLatency)
        } else { service = LanguageAvailability() }
        let status = await service.status(from: pair.from, to: pair.to)
        try Task.checkCancellation()
        switch status {
        case .supported: return .needsLanguages(pair)
        case .installed: break
        default: return .unsupported
        }
        let session: TranslationSession
        if #available(macOS 26.4, iOS 26.4, *) {
            session = TranslationSession(installedSource: pair.from, target: pair.to,
                                         preferredStrategy: quality ? .highFidelity : .lowLatency)
        } else {
            session = TranslationSession(installedSource: pair.from, target: pair.to)
        }
        let replies: [String:String]
        do {
            replies = try await resolved(blocks, inputs: inputs,
                                         send: { try await session.translations(from: $0) },
                                         sendOne: { try await session.translate($0) })
        } catch TranslationError.notInstalled { return .needsLanguages(pair) }
        catch TranslationError.unsupportedLanguagePairing { return .unsupported }
        try Task.checkCancellation()
        let captions = PageCaption.mapped(blocks, replies: replies)
        return captions.isEmpty ? .failed : .ready(captions)
    }

    static func resolved(_ blocks: [TextBlock], inputs: [ProtectedText],
                         send: ([TranslationSession.Request]) async throws -> [TranslationSession.Response],
                         sendOne: (String) async throws -> TranslationSession.Response) async throws -> [String:String] {
        guard inputs.count == blocks.count else { return [:] }
        var replies = [String: String]()
        for i in inputs.indices { replies[String(i)] = inputs[i].exact }
        var retryFailure: Error?
        func record(_ error: Error) throws {
            try Task.checkCancellation()
            switch error {
            case is CancellationError, TranslationError.notInstalled, TranslationError.unsupportedLanguagePairing:
                throw error
            default:
                retryFailure = error
            }
        }
        batches: for base in stride(from: 0, to: blocks.count, by: 24) {
            try Task.checkCancellation()
            let range = base..<min(blocks.count, base + 24)
            let batch = range.compactMap { i -> TranslationSession.Request? in
                guard inputs[i].exact == nil else { return nil }
                return .init(sourceText: inputs[i].text, clientIdentifier: String(i))
            }
            guard !batch.isEmpty else { continue }
            var batchFailed = false
            do {
                let result = try await send(batch)
                replies.merge(checkedBatch(result, inputs: inputs, range: range)) { current, _ in current }
            } catch {
                try record(error)
                batchFailed = true
            }
            var consecutiveErrors = 0
            // Unmatched ID, broken marker or omitted line. Retry just that
            // bubble, with its original unmodified input and no context.
            for i in range where replies[String(i)] == nil {
                try Task.checkCancellation()
                do {
                    let plain = try await sendOne(blocks[i].text)
                    consecutiveErrors = 0
                    if plain.sourceText == blocks[i].text, let value = PageCaption.usableText(plain.targetText) {
                        replies[String(i)] = value
                    }
                } catch {
                    try record(error)
                    // If both the batch and consecutive probes fail, stop
                    // calling the service. Keep earlier work and local terms.
                    consecutiveErrors += 1
                    if batchFailed && consecutiveErrors >= 2 { break batches }
                }
            }
        }
        try Task.checkCancellation()
        if replies.isEmpty, let retryFailure { throw retryFailure }
        return replies
    }
}

/// One instance per open book. Results live only in memory and never enter
/// metadata, backups, or the source image cache, including in private mode.
@MainActor @Observable
final class ReaderTranslations {
    struct Key: Hashable, Sendable {
        let number: Int
        let source: ReaderLanguage?
        let target: ReaderLanguage
        var origin: Artwork?
        var hint: ReaderLanguage?
        var quality = false
        var enhanced = false
        var terms = [TranslationTerm]()
    }
    struct Job: Hashable, Sendable {
        let key: Key
        let revision: Int
    }
    struct Session {
        let owner: ReaderTranslations
        let options: ReaderTranslationOptions
        let hint: ReaderLanguage?
        let revision: Int
        let pages: [ComicPage]
        let terms: [TranslationTerm]
        let select: (@MainActor (Int,Int) -> Void)?
        let supplements: [Int]
        func key(_ page: Int) -> Key {
            Key(number: page, source: options.source, target: options.target,
                origin: pages.indices.contains(page - 1) ? pages[page-1].image : nil,
                hint: options.source == nil ? hint : nil, quality: options.preferQuality == true,
                enhanced: options.skipRetries == false || supplements.contains(page), terms: terms)
        }
    }
    private struct TranslationPage: Sendable {
        var result: TranslationResult
        var recognized: [TextBlock] = []
        var placements: [PageCaption.Placement]?
        var customized = false
    }
    private var supplements = [Int]()
    private var results = [Key: TranslationPage]()
    @ObservationIgnored private var order = [Key]()
    @ObservationIgnored private let limit = WorkLimit(1)
    @ObservationIgnored private let jobs = SharedLoads<Job, TranslationPage>()
    @ObservationIgnored private var editID: UUID?
    private(set) var revision = 0
    private let pages: [ComicPage]
    private let bookHint: ReaderLanguage?
    private(set) var terms = [TranslationTerm]()

    init(book: Book? = nil) {
        self.pages = book?.pages ?? []
        bookHint = book.flatMap { ReaderLanguage.hint(from: $0.card) }
    }

    func configure(_ newTerms: [TranslationTerm]) {
        if terms != newTerms {
            terms = newTerms
            reset()
        }
    }
    func session(_ options: ReaderTranslationOptions, hint: ReaderLanguage?,
                 select: (@MainActor (Int,Int) -> Void)? = nil) -> Session? {
        options.enabled ? Session(owner: self, options: options, hint: hint ?? bookHint, revision: revision,
                                  pages: pages, terms: terms, select: select, supplements: supplements) : nil
    }

    func reset() {
        revision &+= 1
        editID = nil
        order.removeAll()
        supplements.removeAll()
        results.removeAll()
    }

    private func key(_ page: Int, _ options: ReaderTranslationOptions) -> Key {
        Session(owner: self, options: options, hint: bookHint, revision: revision,
                pages: pages, terms: terms, select: nil, supplements: supplements).key(page)
    }

    /// Only this book's session can opt a page into a second pass. Preserve
    /// the regular cache key and never replace the user's corrected text.
    func supplementaryMode(_ page: Int, options: ReaderTranslationOptions) -> Bool? {
        guard options.enabled, options.skipRetries != false, pages.indices.contains(page-1),
              let saved = results[key(page,options)], !saved.customized else { return nil }
        if supplements.contains(page) { return true }
        if case .needsLanguages = saved.result { return nil }
        return false
    }

    func toggleSupplement(_ page: Int, options: ReaderTranslationOptions) {
        guard let active = supplementaryMode(page,options:options) else { return }
        supplements.removeAll { $0 == page }
        if !active {
            supplements.append(page)
            if supplements.count > 24 { supplements.removeFirst() }
        }
        editID = nil
        revision &+= 1
    }

    func clearSupplements() {
        guard !supplements.isEmpty else { return }
        supplements.removeAll()
        revision &+= 1
    }

    func result(_ page: Int, options: ReaderTranslationOptions) -> TranslationResult? {
        results[key(page, options)]?.result
    }

    func cachedCaptions(for job: Job) -> [PageCaption]? {
        guard job.revision == revision, case .ready(let captions) = results[job.key]?.result else { return nil }
        return captions
    }

    func recognized(_ page: Int, options: ReaderTranslationOptions) -> [TextBlock] {
        results[key(page, options)]?.recognized ?? []
    }

    func placements(_ page: Int, options: ReaderTranslationOptions) -> [PageCaption.Placement] {
        guard let stored = results[key(page,options)], case .ready(let lines) = stored.result else { return [] }
        return stored.placements ?? lines.map(\.initialPlacement)
    }

    func originalCount(_ page: Int, options: ReaderTranslationOptions) -> Int {
        guard options.lettering, let stored = results[key(page,options)],
              case .ready(let lines) = stored.result else { return 0 }
        let hidden = (stored.placements ?? lines.map(\.initialPlacement)).filter { $0.explanation != nil }.count
        return hidden + max(0, stored.recognized.count - lines.count)
    }

    /// Geometry can change without another translation, e.g. on rotation.
    /// Never publish a recycled tile's layout into a newer page or edit.
    func recordPlacements(_ values: [PageCaption.Placement], for job: Job, captions: [PageCaption]) {
        guard revision == job.revision, var stored = results[job.key],
              case .ready(let lines) = stored.result, values.count == lines.count,
              lines == captions, stored.placements != values else { return }
        stored.placements = values
        results[job.key] = stored
    }

    func retryFailure(_ page: Int, options: ReaderTranslationOptions) {
        let failed = key(page,options)
        guard case .failed = results[failed]?.result else { return }
        results.removeValue(forKey:failed)
        order.removeAll { $0 == failed }
        revision &+= 1
    }

    func refreshAvailability() {
        guard results.values.contains(where: { if case .needsLanguages = $0.result { true } else { false } }) else { return }
        revision &+= 1
        order.removeAll { key in
            guard case .needsLanguages = results[key]?.result else { return false }
            results.removeValue(forKey: key)
            return true
        }
    }

    func request(_ key: Key, image: CGImage, hint: ReaderLanguage?, revision: Int,
                 detail: PageOCR.DetailImage? = nil) async -> TranslationResult? {
        await request(Job(key: key, revision: revision), hint: hint, detail: detail) { image }
    }

    private func keep(_ output: TranslationPage, for key: Key) {
        order.removeAll { $0 == key }
        order.append(key)
        results[key] = output
        while order.count > 24 { results.removeValue(forKey: order.removeFirst()) }
    }

    /// An explicit long press on a thumbnail may target a page outside the
    /// viewport. Share work with the tile if it becomes visible at any time.
    func request(_ job: Job, hint: ReaderLanguage?, detail: PageOCR.DetailImage? = nil,
                 supply: @escaping @Sendable () async throws -> CGImage) async -> TranslationResult? {
        guard revision == job.revision, !Task.isCancelled else { return nil }
        let key = job.key
        if let cached = results[key] { return cached.result }
        let value: TranslationPage
        do {
            value = try await jobs.get(job) { [limit] in
                try await Task.sleep(for: .milliseconds(300))
                let image = try await supply()
                return try await limit.run {
                    let blocks = try await PageOCR.recognize(image, source: key.source ?? hint,
                                                             enhanced: key.enhanced, detail: detail)
                    try Task.checkCancellation()
                    guard !blocks.isEmpty else { return TranslationPage(result: .noText) }
                    guard let language = PageTranslator.language(blocks, explicit: key.source, hint: hint)
                    else { return TranslationPage(result: .unidentified, recognized: blocks) }
                    let pair = LanguagePair(source: language, target: key.target.rawValue)
                    let result: TranslationResult
                    do { result = try await PageTranslator.translate(blocks, pair: pair, quality: key.quality, terms: key.terms) }
                    catch is CancellationError { throw CancellationError() }
                    catch { result = .failed }
                    return TranslationPage(result: result, recognized: blocks)
                }
            }
        } catch is CancellationError { return nil }
        catch { value = TranslationPage(result: .failed) }
        guard revision == job.revision, !Task.isCancelled else { return nil }
        keep(value, for: key)
        return value.result
    }

    /// Edit the active session only. Replacing one balloon must not send any
    /// other OCR result through translation, even if the page is still visible.
    func revise(_ page: Int, index: Int?, block: TextBlock, fontSize: Double,
                options: ReaderTranslationOptions, replacing selected: TextBlock? = nil,
                reviewed: Bool = false) async -> String? {
        let token = UUID(), start = revision
        let id = key(page, options)
        editID = token
        let replaced: TextBlock?
        if let index {
            guard case .ready(let old) = results[id]?.result, old.indices.contains(index),
                  selected == nil || selected == old[index].original else { return "该段内容已经更新" }
            replaced = old[index].original
        } else { replaced = selected }
        let original = block.text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !original.isEmpty, original.count <= 800, !block.box.isEmpty,
              let language = PageTranslator.language([block], explicit: options.source, hint: bookHint)
        else { return "请核对原文并选择原文语言" }
        do {
            let result = try await PageTranslator.translate([block], pair: LanguagePair(source: language, target: options.target.rawValue),
                                                            quality: id.quality, terms: id.terms)
            guard editID == token, revision == start, !Task.isCancelled else { return "本次校正已取消" }
            guard case .ready(let rows) = result, var caption = rows.first else { return result.label }
            caption.fontSize = min(26, max(11, fontSize))
            caption.reviewed = reviewed && block.canConfirmLettering
            // OCR may have finished while this single bubble was translating.
            // Merge against the latest page. Editing an untranslated row keeps
            // its original place even if a new crop moved its bounding box.
            var raw = results[id]?.recognized ?? []
            var captions = [PageCaption]()
            if case .ready(let current) = results[id]?.result { captions = current }
            let rawIndex: Int?
            let captionIndex: Int?
            if let replaced {
                guard let previous = raw.firstIndex(of: replaced) else { return "该段内容已经更新" }
                rawIndex = previous
                captionIndex = captions.firstIndex { $0.original == replaced }
                if let index, captionIndex != index { return "该段内容已经更新" }
            } else {
                rawIndex = raw.firstIndex { $0.box == block.box }
                captionIndex = captions.firstIndex { $0.original.box == block.box }
            }
            if let rawIndex { raw[rawIndex] = block } else { raw.append(block) }
            if let captionIndex { captions[captionIndex] = caption } else { captions.append(caption) }
            keep(TranslationPage(result: .ready(captions), recognized: raw, customized: true), for: id)
            revision &+= 1
            return nil
        } catch { return "这段文字暂时无法翻译，已保留原内容" }
    }

    func resize(_ page: Int, index: Int, fontSize: Double, options: ReaderTranslationOptions,
                reviewed: Bool? = nil, original: TextBlock? = nil) {
        let key = key(page,options)
        guard var value = results[key], case .ready(var rows) = value.result, rows.indices.contains(index) else { return }
        guard original == nil || rows[index].original == original else { return }
        if let reviewed { rows[index].reviewed = reviewed && rows[index].original.canConfirmLettering }
        rows[index].fontSize = min(26, max(11, fontSize))
        value.placements = nil
        value.customized = true
        value.result = .ready(rows)
        keep(value, for: key)
        revision &+= 1
    }
}
