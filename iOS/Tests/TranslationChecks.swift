import Foundation
import CoreGraphics
import CoreText
import Translation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    static func translationLayout() async throws {
        let row = TextBlock(text: "Hello", box: CGRect(x: 0.2, y: 0.15, width: 0.23, height: 0.05))
        let next = TextBlock(text: "world", box: CGRect(x: 0.19, y: 0.215, width: 0.25, height: 0.05))
        let separate = TextBlock(text: "Book", box: CGRect(x: 0.61, y: 0.16, width: 0.17, height: 0.06))
        let right = TextBlock(text: "海に", box: CGRect(x: 0.8, y: 0.65, width: 0.04, height: 0.2), vertical: true)
        let left = TextBlock(text: "行こう", box: CGRect(x: 0.75, y: 0.66, width: 0.04, height: 0.2), vertical: true)
        let page = CGSize(width: 800, height: 1200)
        let joined = TextBlock.grouping([next, left, row, right, separate], image: page)
        try check(joined.map(\.text) == ["Hello world", "Book", "海に行こう"], "group horizontal and vertical balloons independently")
        try check(joined[0].box.contains(row.box) && joined[0].box.contains(next.box), "union preserves both text lines")
        let clipped = TextBlock(text: "Edge", box: CGRect(x: -0.05, y: 0, width: 0.1, height: 0.2))
        let inBounds = TextBlock.grouping([clipped], image: page)
        try check(inBounds.first?.box.minX == 0, "OCR at a page edge stays inside the bitmap")
        let image = CGRect(x: 22, y: 110, width: 360, height: 540)
        let placed = row.frame(in: image)
        try check(abs(placed.minX - 94) < 0.1 && abs(placed.minY - 191) < 0.1, "normalized image origin including margins")
        let captions = PageCaption.mapped(joined, replies: ["2":"去海边吧", "0":"你好，世界", "1":"Book", "15":"???"])
        try check(captions.map(\.translation) == ["你好，世界", "去海边吧"] && captions[1].original.box == joined[2].box,
                  "out-of-order translation, unchanged and unknown rows")
        // Reject ambiguous translations rather than painting a response
        // from another balloon. The caller retries only rejected indices.
        func response(_ id:String?,_ source:String,_ target:String) -> TranslationSession.Response {
            .init(sourceLanguage:Locale.Language(identifier:"ja"), targetLanguage:Locale.Language(identifier:"zh-Hans"),
                  sourceText:source,targetText:target,clientIdentifier:id)
        }
        let expected = ["外","春","夏","秋","冬","夕方","朝"].map {
            ProtectedText($0, terms: [], target: .simplified)
        }
        let rows = [response("6","朝","早晨"),response("3","冬","冬天"),
                    response("1","春","春天"),response("2","夏","夏季"),response("2","夏","夏天"),
                    response("05","夕方","傍晚"),response("4","冬"," \n"),response("0","外","外面"),
                    response(nil,"夕方","傍晚")]
        try check(PageTranslator.checkedBatch(rows,inputs:expected,range:1..<7) == ["1":"春天","6":"早晨"],
                  "duplicate identifiers, mismatched sources, whitespace and aliases retry separately")
        // Apple Translation on macOS returned two U+FFFD followed by a
        // full-width parenthesis for a two-character Japanese bubble.
        let corrupt = "\u{FFFD}\u{FFFD}）"
        let unsafeRows = [response("1","春","春天"), response("2","夏",corrupt),
                          response("3","秋","秋天\u{FFFD}"), response("4","冬","冬天")]
        try check(PageTranslator.checkedBatch(unsafeRows, inputs: expected, range: 1..<5) == ["1":"春天","4":"冬天"],
                  "a damaged reply requires its own retry without invalidating neighbors")
        func simulate(_ blocks:[TextBlock]) async throws -> [String:String] {
            let prepared = blocks.map { ProtectedText($0.text,terms:[],target:.simplified) }
            return try await PageTranslator.resolved(blocks,inputs:prepared,send:{ batch in
                if batch.first?.clientIdentifier == "24" { throw CheckFailure(description:"injected batch failure") }
                return batch.map { response($0.clientIdentifier,$0.sourceText,"译"+$0.sourceText) }
            },sendOne:{ text in
                if text == "行25" { throw CheckFailure(description:"injected one-line failure") }
                return response(nil,text,"单译"+text)
            })
        }
        let many = (0..<27).map { TextBlock(text:"行"+String($0),box:row.box) }
        let recovered = try await simulate(many)
        try check(recovered.count == 26 && recovered["0"]=="译行0" && recovered["23"]=="译行23" &&
                  recovered["24"]=="单译行24" && recovered["25"] == nil && recovered["26"]=="单译行26",
                  "a later batch error cannot discard intact translations or another recoverable line")
        do {
            _ = try await PageTranslator.resolved(many,inputs:many.map {
                ProtectedText($0.text,terms:[],target:.simplified)
            },send:{ _ in throw CancellationError() },sendOne:{ _ in
                throw CheckFailure(description:"a cancelled page must not send retries")
            })
            throw CheckFailure(description:"batch cancellation was consumed")
        } catch is CancellationError {}
        let prepared = many.map { ProtectedText($0.text,terms:[],target:.simplified) }
        let outage = CheckFailure(description:"service unavailable")
        var batches = 0, singles = 0
        do {
            _ = try await PageTranslator.resolved(many,inputs:prepared,send:{ _ in
                batches += 1
                throw outage
            },sendOne:{ _ in
                singles += 1
                throw outage
            })
            throw CheckFailure(description:"an outage must reach the fallback strategy")
        } catch let failure as CheckFailure {
            try check(failure.description == outage.description && batches == 1 && singles == 2,
                      "bound retries when the entire service fails")
        }
        let term = TranslationTerm(original:"行26",translation:"术语",target:.simplified)
        let local = try await PageTranslator.resolved(many,inputs:many.map {
            ProtectedText($0.text,terms:[term],target:.simplified)
        },send:{ _ in throw outage },sendOne:{ _ in throw outage })
        try check(local == ["26":"术语"],"a local exact term beyond the failed batch survives")
        do {
            _ = try await PageTranslator.resolved(many,inputs:prepared,send:{ _ in throw outage },
                                                   sendOne:{ _ in throw CancellationError() })
            throw CheckFailure(description:"single cancellation was consumed")
        } catch is CancellationError {}
        do {
            _ = try await PageTranslator.resolved(many,inputs:prepared,send:{ _ in
                throw TranslationError.notInstalled
            },sendOne:{ _ in throw outage })
            throw CheckFailure(description:"missing languages should be reported without sending retries")
        } catch TranslationError.notInstalled {}
        let pair = LanguagePair(source:"ja",target:"zh-Hans")
        let success = TranslationResult.ready([PageCaption(original:row,translation:"你好")])
        for first in [TranslationResult.needsLanguages(pair),.unsupported,.failed,success] {
            var calls = 0
            let answer = try await PageTranslator.confirmLanguageNeed {
                calls += 1
                return calls == 1 ? first : success
            }
            let retry = first == .needsLanguages(pair)
            try check(calls == (retry ? 2 : 1) && answer == (retry ? success : first),
                      "only a missing language warrants a second resource check")
        }
        var missing = 0
        let stillMissing = try await PageTranslator.confirmLanguageNeed {
            missing += 1
            return .needsLanguages(pair)
        }
        try check(missing == 2 && stillMissing == .needsLanguages(pair),
                  "do not loop when a language needs explicit preparation")
        // A cold Apple service reported installed, then supported for
        // several immediate queries, then installed again about 0.3s later.
        var firstCheck: ContinuousClock.Instant?
        let cold = try await PageTranslator.confirmLanguageNeed {
            if let firstCheck, firstCheck.duration(to: .now) >= .milliseconds(250) { return success }
            firstCheck = .now
            return .needsLanguages(pair)
        }
        try check(cold == success, "a second immediate query can repeat a transient resource state")
        let task = Task {
            try await PageTranslator.confirmLanguageNeed { .needsLanguages(pair) }
        }
        task.cancel()
        do {
            _ = try await task.value
            throw CheckFailure(description:"a cancelled resource check still returned a prompt")
        } catch is CancellationError {}
        let guarded = PageCaption.mapped(joined, replies: ["0":"  你好  ", "1":corrupt, "2":"海边…"])
        try check(guarded.map(\.translation) == ["你好","海边…"] && guarded[1].original == joined[2],
                  "invalid Unicode in a retried reply must leave the original visible")
        try check(PageTranslator.language([right], explicit: nil, hint: nil) == "ja", "detect Japanese script")
        try check(PageTranslator.language([right], explicit: .english, hint: .korean) == "en", "manual override")
        let same = try await PageTranslator.translate([row], pair: LanguagePair(source: "en", target: "en"))
        try check(same == .sameLanguage, "no translation model needed for matching language")
        let traditional = TextBlock(text: "閱讀這本書", box: row.box)
        let result = try await PageTranslator.translate([traditional], pair: LanguagePair(source: "zh-Hant", target: "zh-Hans"))
        guard case .ready(let converted) = result else { throw CheckFailure(description: "Chinese conversion missing") }
        try check(converted.first?.translation == "阅读这本书" && converted.first?.original == traditional,
                  "Foundation converts scripts while preserving the original")
        var settings = ReaderSettings()
        try check(!settings.translation.enabled && settings.translation.lettering, "opt-in per title")
        settings.translation.enabled = true
        settings.translation.source = .japanese
        settings.translation.target = .english
        try check(try JSONDecoder().decode(ReaderSettings.self, from: JSONEncoder().encode(settings)) == settings,
                  "reader translation preferences survive relaunch")
        // Exercise the production path without requesting downloads. A
        // high-fidelity request may fall back to the standard strategy.
        if #available(macOS 26.4, iOS 26.4, *) {
            let pair = LanguagePair(source: "ja", target: "zh-Hans")
            let block = TextBlock(text: "明日は雨です。", box: CGRect(x: 0.1, y: 0.2, width: 0.5, height: 0.1))
            let standard = await LanguageAvailability(preferredStrategy:.lowLatency).status(from:pair.from,to:pair.to)
            let fidelity = await LanguageAvailability(preferredStrategy:.highFidelity).status(from:pair.from,to:pair.to)
            for high in [false,true] {
                let result = try await PageTranslator.translate([block],pair:pair,quality:high)
                let requested = high ? fidelity : standard
                print("Reader JA-ZH preferQuality=\(high) requested=\(requested) standard=\(standard) actual=\(result.label)")
                if case .installed = requested {
                    guard case .ready(let captions) = result,
                          captions.count == 1, captions[0].original == block,
                          !captions[0].translation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                        throw CheckFailure(description: "installed language pair did not return the test bubble (quality=\(high), label=\(result.label))")
                    }
                } else if case .installed = standard {
                    guard case .ready(let captions) = result, captions.count == 1, captions[0].original == block else {
                        throw CheckFailure(description: "missing fallback to installed standard strategy")
                    }
                } else if case .supported = standard {
                    try check(result == .needsLanguages(pair), "language assets unavailable, request explicit preparation")
                } else {
                    try check(result == .unsupported, "unsupported pair must not prompt for downloads")
                }
            }
        }
    }

    static func ocrFixture(chinese: Bool = false) throws -> CGImage {
        guard let ctx = CGContext(data: nil, width: 1000, height: 500, bitsPerComponent: 8, bytesPerRow: 4000,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { throw CheckFailure(description: "test image context") }
        ctx.setFillColor(red: 1, green: 1, blue: 1, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: 1000, height: 500))
        let font = CTFontCreateWithName((chinese ? "PingFangTC-Semibold" : "Helvetica-Bold") as CFString, 68, nil)
        let title = NSAttributedString(string: chinese ? "閱讀這本書" : "Open the blue book", attributes: [
            NSAttributedString.Key(kCTFontAttributeName as String): font,
            NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(gray: 0, alpha: 1)
        ])
        ctx.textPosition = CGPoint(x: 70, y: 325)
        CTLineDraw(CTLineCreateWithAttributedString(title), ctx)
        guard let image = ctx.makeImage() else { throw CheckFailure(description: "test image creation") }
        return image
    }

    static func recognizePage() async throws {
        let page = try ocrFixture()
        let result = try await PageOCR.recognize(page, source: .english)
        let text = result.map(\.text).joined(separator: " ").lowercased()
        try check(text.contains("blue book"), "Vision did not recognize printed words")
        try check(result.allSatisfy { $0.box.minY < 0.4 && $0.box.maxY > 0.2 && !$0.dark },
                  "OCR lower-left to top-left conversion and light balloon")
        let model = await ReaderTranslations()
        let key = ReaderTranslations.Key(number: 1, source: .english, target: .english)
        let task = Task { await model.request(key, image: page, hint: nil, revision: 0) }
        await model.reset()
        try check(await task.value == nil, "obsolete OCR cannot return after reset")
        let chinese = try ocrFixture(chinese: true)
        let pair = ReaderTranslations.Key(number: 2, source: .traditional, target: .simplified)
        let job = ReaderTranslations.Job(key: pair, revision: await model.revision)
        let counter = TranslationCount()
        async let tile = model.request(job, hint: nil) { await counter.add(); return chinese }
        async let preview = model.request(job, hint: nil) { await counter.add(); return chinese }
        let both = await (tile, preview)
        let calls = await counter.value
        try check(both.0 == both.1 && calls == 1, "canvas and page preview share a translation")
        guard case .ready(let captions) = both.0 else { throw CheckFailure(description: "expected printable Chinese text, got \(String(describing: both.0))") }
        try check(captions.contains { $0.translation.contains("这本书") && $0.original.box.minY < 0.4 },
                  "Vision through local conversion returns Chinese captions at the original position")
    }
}

private actor TranslationCount {
    private(set) var value = 0
    func add() { value += 1 }
}

extension Checks {
    @MainActor static func difficultText() async throws {
        let size = CGSize(width: 800, height: 1200)
        let box = CGRect(x: 0.53, y: 0.08, width: 0.34, height: 0.48)
        let right = TextBlock(text: "新しい", box: CGRect(x: 0.72,y: 0.14,width: 0.06,height: 0.19), vertical: true, enclosure: box)
        let ruby = TextBlock(text: "あたら", box: CGRect(x: 0.784,y: 0.14,width: 0.026,height: 0.07), vertical: true, enclosure: box)
        let second = TextBlock(text: "本だよ", box: CGRect(x: 0.646,y: 0.14,width: 0.06,height: 0.2), vertical: true, enclosure: box)
        let left = TextBlock(text: "待って！", box: CGRect(x: 0.30,y: 0.13,width: 0.06,height: 0.2), vertical: true,
                             enclosure: CGRect(x: 0.24,y: 0.06,width: 0.21,height: 0.37))
        let small = TextBlock(text: "っ", box: CGRect(x: 0.54,y: 0.7,width: 0.04,height: 0.03))
        func accepts(_ before: String, _ after: String) -> Bool {
            let first = TextBlock(text: before,box: box,confidence: 0.3)
            let retry = TextBlock(text: after,box: box,confidence: 0.9)
            return PageOCR.replacement(retry,improves: first)
        }
        for (before,after) in [("かぎはここ","かきはここ"),("ぱんを買う","はんを買う"),
                               ("すごいっ！","すごい！"),("ちょっと待って","ちょっと待て"),
                               ("コーヒーです","コーヒです"),("ちょっと？！","ちょっと！？")] {
            try check(!accepts(before,after),"do not drop or transpose marked kana, long vowels or punctuation in \(before)")
        }
        try check(accepts("会いたいな","会いたいね"),"an improved, aligned reading of a different plain kana remains possible")
        try check(accepts("はんを買う","ぱんを買う"),"a candidate can restore a lost mark")
        // Distinct sound lettering printed over artwork must not become part
        // of a speaker's sentence, even if geometry and confidence would allow it.
        let nearby = TextBlock(text: "窓を開けた", box: CGRect(x:0.1,y:0.12,width:0.2,height:0.04),role:.narration)
        let unframed = CGRect(x:0.1,y:0.17,width:0.2,height:0.04)
        for sound in ["ゴロゴロ","カタカタ","トントン","キーンキーン","ｺﾂｺﾂ"] {
            let effect = TextBlock(text:sound, box:unframed, confidence:1, role:.narration)
            let rows = TextBlock.grouping([nearby,effect],image:size,japanese:true)
            try check(rows.count == 2 && rows.first?.canLetter == true && rows.last?.text == sound &&
                      rows.last?.role == .graphic && rows.last?.canLetter == false,
                      "repeated unframed sound stays inspectable outside adjacent dialogue")
            var framed = effect
            framed.enclosure = CGRect(x:0.08,y:0.16,width:0.27,height:0.08)
            framed.role = .dialogue
            try check(TextBlock.grouping([framed],image:size,japanese:true).first?.canLetter == true,
                      "do not demote a complete dialogue inside a balloon")
        }
        let drawing = TextBlock(text:"背景",box:unframed,role:.graphic)
        try check(TextBlock.grouping([nearby,drawing],image:size,japanese:true).count == 2,
                  "do not let a drawing inherit a neighboring caption's eligibility")
        for word in ["コーヒー","タクシー","大丈夫","はいはい","ゴロゴロしている","テストです"] {
            let title = TextBlock(text:word,box:unframed,role:.narration)
            try check(TextBlock.grouping([title],image:size,japanese:true).first?.canLetter == true,
                      "ordinary titles and dialogue keep their layout")
        }
        let results = TextBlock.grouping([left,ruby,small,second,right], image: size, japanese: true)
        try check(results.map(\.text) == ["新しい本だよ","待って！","っ"], "ruby removed but independent small kana retained")
        let first = TextBlock(text: "你好", box: CGRect(x: 0.1,y: 0.1,width: 0.21,height: 0.044),
                              enclosure: CGRect(x: 0.07,y: 0.084,width: 0.3,height: 0.066))
        let next = TextBlock(text: "再见", box: CGRect(x: 0.102,y: 0.16,width: 0.23,height: 0.044),
                             enclosure: CGRect(x: 0.07,y: 0.154,width: 0.3,height: 0.068))
        try check(TextBlock.grouping([first,next], image: size).count == 2, "neighboring speakers must stay separate")
        let field = CGRect(x:0.60,y:0.20,width:0.27,height:0.54)
        let head = TextBlock(text:"ゆ",box:CGRect(x:0.74,y:0.27,width:0.05,height:0.05),
                             enclosure:field,confidence:0.3,role:.uncertain)
        let tail = TextBlock(text:"っくり",box:CGRect(x:0.74,y:0.34,width:0.05,height:0.15),
                             vertical:true,enclosure:field)
        let other = TextBlock(text:"帰ろう",box:CGRect(x:0.67,y:0.27,width:0.05,height:0.16),
                              vertical:true,enclosure:field)
        let square = CGSize(width:1000,height:1000)
        let restored = TextBlock.grouping([other,head,tail],image:square,japanese:true)
        try check(restored.map(\.text) == ["ゆっくり帰ろう"] && restored.first?.canLetter == false,
                  "a detached first glyph belongs to its own vertical column, retaining low confidence")
        var separate = head
        separate.enclosure = CGRect(x:0.73,y:0.26,width:0.07,height:0.07)
        try check(TextBlock.grouping([other,separate,tail],image:square,japanese:true).map(\.text) == ["ゆ","帰ろう","っくり"],
                  "never rejoin a different enclosed speaker")
        separate = head
        separate.box.size.width *= 0.4
        separate.box.size.height *= 0.4
        try check(TextBlock.grouping([other,separate,tail],image:square,japanese:true).map(\.text) == ["ゆ","帰ろう","っくり"],
                  "small kana away from the column must remain independent")
        let original = try ocrFixture()
        let manual = try await PageOCR.recognizeRegion(original, region: CGRect(x: 0,y: 0.08,width: 0.94,height: 0.38), source: .english)
        try check(manual.contains { $0.text.lowercased().contains("book") && $0.box.minY > 0.1 && $0.box.maxY < 0.5 },
                  "manual crop OCR returned to full image coordinates")
        let empty = try await PageOCR.recognizeRegion(original, region: CGRect(x: 0,y: 0.60,width: 1,height: 0.38), source: .english)
        try check(empty.isEmpty, "blank manual crop cannot create dialogue")
        let sheets = japaneseFixtures(holdout:false)
        let handwriting = try sheets[5].make()
        let additional = recoveryFixtures()
        let multiple = try additional[1].make()
        let existing = TextBlock(text:"ここにあるよ",box:CGRect(x:0.14,y:0.73,width:0.35,height:0.07),
                                 confidence:0.3,retry:true)
        let holes = try GrayPage(multiple)?.analyze([existing],findGap:true).gaps ?? []
        try check(holes.count == 2 && !holes[0].intersects(holes[1]) &&
            !holes.contains { $0.contains(CGPoint(x:0.2,y:0.45)) || $0.intersects(existing.box) },
            "two missing speakers coexist with uncertain text, excluding an empty speech field")
        guard let map = GrayPage(handwriting),
              let gap = try map.analyze([],findGap:true).gap else {
            throw CheckFailure(description:"a flat, unrecognized balloon with handwriting should get one local attempt")
        }
        try check(gap.contains(CGPoint(x:0.4,y:0.32)) && gap.width < 0.55 && gap.height < 0.30,
                  "handwritten speech isolated from outer frame")
        try check(try map.analyze([TextBlock(text:"手書き", box:gap)],findGap:true).gap == nil,
                  "no duplicate processing of a detected balloon")
        for candidate in [sheets[6],JapanesePanel(name:"empty",regions:[
            JapaneseRegion(area:CGRect(x:134,y:88,width:340,height:270),columns:[" "],meaning:"")])] {
            let emptyPage = try candidate.make()
            try check(try GrayPage(emptyPage)?.analyze([],findGap:true).gap == nil,
                      "avoid blank speech fields and empty halftone pages")
            let rows = try await PageOCR.recognize(emptyPage,source:.japanese,enhanced:true)
            try check(rows.isEmpty,"retry must not invent speech on the blank page")
        }
    }
}

extension Checks {
    @MainActor static func reviseDialogue() async throws {
        let term = TranslationTerm(original: "阿明", translation: "小明", target: .simplified)
        let extended = TranslationTerm(original: "阿明老師", translation: "明老师", target: .simplified)
        let text = ProtectedText("阿明老師和阿明", terms: [term, extended], target: .simplified)
        try check(text.restore(text.text) == "明老师和小明", "longest glossary match per bubble")
        try check(text.restore("随便") == nil && text.restore(text.text + text.text) == nil, "bad markers require plain input")
        try check(!ProtectedText(term.original, terms: [term], target: .japanese).active, "terms match destination only")
        let reader = ReaderTranslations(book: DemoCatalog.book(1))
        reader.configure([term])
        var options = ReaderTranslationOptions(enabled: true, source: .traditional)
        guard let session = reader.session(options, hint: nil) else { throw CheckFailure(description: "no session") }
        let key = session.key(1)
        try check(key.origin != nil && key.terms == [term], "cache key includes page origin and glossary")
        options.skipRetries = false
        try check(reader.session(options, hint: nil)?.key(1) != key, "processing choices isolated")
        options.skipRetries = nil
        let image = try ocrFixture(chinese: true)
        let slow = Task { await reader.request(key, image: image, hint: nil, revision: session.revision) }
        try await Task.sleep(for: .milliseconds(15))
        let one = TextBlock(text: "阿明愛書", box: CGRect(x: 0.2,y: 0.1,width: 0.26,height: 0.08))
        let two = TextBlock(text: "圖書館", box: CGRect(x: 0.2,y: 0.4,width: 0.2,height: 0.05))
        try check(await reader.revise(1, index: nil, block: one, fontSize: 18, options: options) == nil, "manual selection")
        try check(await slow.value == nil, "late OCR cannot displace a correction")
        try check(await reader.revise(1, index: nil, block: two, fontSize: 16, options: options) == nil, "second selection")
        var changed = two
        changed.text = "開門了"
        try check(await reader.revise(1, index: 1, block: changed, fontSize: 19, options: options) == nil, "single correction")
        reader.resize(1, index: 1, fontSize: 3, options: options)
        guard case .ready(let captions) = reader.result(1, options: options) else { throw CheckFailure(description: "lost edits") }
        try check(captions.map(\.translation) == ["小明爱书","开门了"] && captions.map(\.fontSize) == [18,11],
                  "one edited bubble keeps neighbor and readable size")
        try check(reader.recognized(1, options: options) == [one,changed], "corrected text can be inspected")
        var redrawn = changed
        redrawn.text = "關門了"
        try check(await reader.revise(1, index:nil, block:redrawn, fontSize:16, options:options) == nil,
                  "manual selection can correct an existing region")
        try check(reader.recognized(1,options:options) == [one,redrawn],
                  "same box must replace one source, never append a duplicate line to the inspector")
        guard case .ready(let corrected) = reader.result(1,options:options) else {
            throw CheckFailure(description:"missing reselected translation")
        }
        try check(corrected.map(\.translation) == ["小明爱书","关门了"] && corrected.first == captions.first,
                  "reselection must not change another balloon")
        var moved = redrawn
        moved.box.origin.x += 0.02
        moved.text = "明天開門"
        try check(await reader.revise(1,index:nil,block:moved,fontSize:19,options:options,replacing:redrawn) == nil,
                  "selected text remains identifiable after recropping")
        try check(await reader.revise(1,index:1,block:two,fontSize:18,options:options,replacing:redrawn) != nil,
                  "late editor must not replace an already revised source")
        try check(reader.recognized(1,options:options) == [one,moved], "recrop and late reply preserve source positions")
        guard case .ready(let final) = reader.result(1,options:options) else { throw CheckFailure(description:"lost recrop") }
        try check(final.count==2 && final.first==captions.first && final.last?.translation == "明天开门",
                  "manual recrop keeps other translations and font sizes")
        try check(reader.supplementaryMode(1,options:options) == nil,"a retry cannot hide a manual correction")
        // A failed neighbour used to discard every edited page on retry.
        guard let active = reader.session(options,hint:nil) else { throw CheckFailure(description:"missing reader") }
        let failed = ReaderTranslations.Job(key:active.key(2),revision:active.revision)
        let unavailable = await reader.request(failed,hint:nil) { throw CheckFailure(description:"page unavailable") }
        try check(unavailable == .failed && reader.result(2,options:options) == .failed,"reproduce a single failed page")
        reader.retryFailure(2,options:options)
        try check(reader.revision != active.revision && reader.result(2,options:options) == nil &&
                  reader.result(1,options:options) == .ready(final),"retry the failed side only")
        reader.retryFailure(1,options:options)
        try check(reader.result(1,options:options) == .ready(final),"a stale retry cannot discard edits")
        reader.configure([])
        try check(reader.result(1, options: options) == nil && reader.recognized(1, options: options).isEmpty,
                  "changing glossary clears only session state")
        let marked = ReaderTranslations(book: DemoCatalog.book(1))
        let normal = ReaderTranslationOptions(enabled:true,source:.traditional)
        guard let before = marked.session(normal,hint:nil) else { throw CheckFailure(description:"no original") }
        let originalKey = before.key(1)
        let first = try ocrFixture(chinese:true)
        guard case .ready(let rows) = await marked.request(originalKey,image:first,hint:nil,revision:before.revision) else {
            throw CheckFailure(description:"sample did not produce captions")
        }
        let tracked = ReaderTranslations.Job(key:originalKey,revision:before.revision)
        let layout = rows.map { _ in PageCaption.Placement.tight }
        marked.recordPlacements(layout,for:tracked,captions:rows)
        try check(marked.originalCount(1,options:normal) == rows.count && marked.originalCount(2,options:normal) == 0,
                  "report the actual hidden captions only for their own page")
        try check(marked.supplementaryMode(1,options:normal) == false,"offer a single-page retry")
        marked.toggleSupplement(1,options:normal)
        guard let once = marked.session(normal,hint:nil) else { throw CheckFailure(description:"no supplement") }
        try check(once.key(1).enhanced && !once.key(2).enhanced && !before.key(1).enhanced &&
                  marked.result(1,options:normal) == nil,"do not change the spread or previous session")
        marked.recordPlacements(rows.map { _ in .placed },for:tracked,captions:rows)
        try check(await marked.request(originalKey,image:first,hint:nil,revision:before.revision) == nil,
                  "first pass arriving after retry must be dropped")
        _ = await marked.request(once.key(1),image:first,hint:nil,revision:once.revision)
        try check(marked.supplementaryMode(1,options:normal) == true,"switch back after completing the retry")
        marked.toggleSupplement(1,options:normal)
        try check(marked.result(1,options:normal) == .ready(rows) && marked.placements(1,options:normal) == layout,
                  "restore the original cache, late placements ignored")
        marked.toggleSupplement(1,options:normal)
        marked.reset()
        try check(marked.session(normal,hint:nil)?.key(1).enhanced == false && marked.result(1,options:normal) == nil,
                  "closing clears single-page overrides")
    }
}
