#if os(iOS)
import XCTest
import UIKit
import Translation
@testable import NHShelf

extension ReaderSurfaceTests {
    /// The bubbles come from Vision. Chinese strings for this layout test come
    /// only from the handwritten references, never a pretend translation service.
    @MainActor func testJapaneseComicLayout() async throws {
        var report = ["参考译意仅用于嵌字，识别来自本机 Vision。系统翻译结果如可用则另列。"]
        var recognized = [String](), reference = [String]()
        var checked = 0, displayed = 0, complete = 0
        for page in japaneseFixtures(holdout:false) + japaneseFixtures(holdout:true) {
            let image = try page.make()
            let before = try PictureCodec.png(image)
            // Simulator fonts and CoreText rendering can differ from macOS.
            // Preserve the exact test pixels to audit the comparison by hash.
            let raw = XCTAttachment(data: before, uniformTypeIdentifier: "public.png")
            raw.name = "日文输入原稿-\(page.name)"
            raw.lifetime = .keepAlways
            add(raw)
            let started = Date()
            let blocks = try await PageOCR.recognize(image,source:.japanese)
            let ms = Int(-started.timeIntervalSinceNow*1000)
            let sheet = CGRect(x:0,y:0,width:page.width,height:page.height)
            var hits = Array(repeating:[TextBlock](),count:page.regions.count)
            var order = [Int]()
            for block in blocks {
                let box = block.frame(in:sheet)
                let touching = page.regions.indices.filter {
                    let overlap = page.regions[$0].area.intersection(box)
                    return overlap.width*overlap.height > 0.1 * box.width * box.height
                }
                guard touching.count == 1, let index = touching.first else {
                    report.append("\(page.name) 未与单个标注匹配 \(block.text)")
                    continue
                }
                if hits[index].isEmpty { order.append(index) }
                hits[index].append(block)
            }
            if page.regions.isEmpty { XCTAssertTrue(blocks.isEmpty, "unexpected text on \(page.name)") }
            var captions = [PageCaption]()
            for (i,region) in page.regions.enumerated() {
                let reading = hits[i].map(\.text).joined()
                reference.append(region.source)
                recognized.append(reading)
                let correct = reading.filter { !$0.isWhitespace } == region.source
                if correct { complete += 1 }
                let quality = hits[i].map { String(format:"%@ %.2f", $0.role.rawValue, $0.confidence) }.joined(separator:",")
                report.append("\(page.name).\(i+1) \(region.source) ／ \(reading) ／ \(region.meaning) ／ \(quality)")
                if !correct && page.name.hasPrefix("D") {
                    let area = region.area
                    let selection = CGRect(x:area.minX/sheet.width,y:area.minY/sheet.height,
                                           width:area.width/sheet.width,height:area.height/sheet.height)
                    let crop = try await PageOCR.recognizeRegion(image,region:selection,source:.japanese)
                    let rows = crop.map { "\($0.text) \($0.confidence)" }.joined(separator:" ")
                    report.append("\(page.name).\(i+1) 框选重识 \(rows)")
                    let updated = try await PageOCR.recognize(image,source:.japanese,enhanced:true)
                    let retry = updated.filter { $0.box.intersects(selection) }.map { "\($0.text) \($0.confidence)" }
                    report.append("\(page.name).\(i+1) 开启增强 \(retry.joined(separator:" "))")
                }
                // Never paint the same sentence over separate sub-fragments.
                if hits[i].count == 1, let block = hits[i].first {
                    captions.append(PageCaption(original:block,translation:region.meaning))
                }
            }
            let width: CGFloat = UIDevice.current.userInterfaceIdiom == .pad ? 780 : 424
            let size = CGSize(width:width,height:width*sheet.height/sheet.width)
            let container = UIImageView(image:UIImage(cgImage:image))
            container.frame = CGRect(origin:.zero,size:size)
            let layer = ReaderLettering(frame:container.bounds)
            layer.onSelect = { _ in }
            container.addSubview(layer)
            layer.display(captions)
            layer.layoutIfNeeded()
            let labels = layer.subviews.compactMap { $0 as? UILabel }.filter { !$0.isHidden }
            for (i,label) in labels.enumerated() {
                XCTAssertTrue(layer.bounds.contains(label.frame))
                XCTAssertGreaterThanOrEqual(label.font.pointSize,11)
                XCTAssertTrue(layer.point(inside:CGPoint(x:label.frame.midX,y:label.frame.midY),with:nil))
                XCTAssertTrue(labels.prefix(i).allSatisfy { !$0.frame.intersects(label.frame) })
                let needed = label.sizeThatFits(CGSize(width:label.frame.width-2,height:.greatestFiniteMagnitude))
                XCTAssertLessThanOrEqual(needed.height,label.frame.height)
            }
            if page.name == "D1" { XCTAssertGreaterThan(labels.count,0) }
            XCTAssertFalse(layer.point(inside:.zero,with:nil))
            XCTAssertEqual(try PictureCodec.png(image),before)
            checked += page.regions.count
            displayed += labels.count
            report.append("\(page.name) 标注 \(page.regions.count)，Vision \(blocks.count)，顺序 \(order.map { $0 + 1 })，嵌字 \(labels.count)，识别 \(ms) ms")
            let format = UIGraphicsImageRendererFormat()
            format.scale = 2
            let screenshot = UIGraphicsImageRenderer(size:size,format:format).image { output in
                container.layer.render(in:output.cgContext)
            }
            let item = XCTAttachment(image:screenshot,quality:.original)
            item.name = "日文参考嵌字-" + page.name
            item.lifetime = .keepAlways
            add(item)
        }
        XCTAssertEqual(checked,20)
        report.append("标注 \(checked)，原文完全一致 \(complete)，参考嵌字可显示 \(displayed)")
        report.append(contentsOf:await Self.testPair(reference,recognized))
        let output = XCTAttachment(string:report.joined(separator:"\n"))
        output.name = "日文识别与策略"
        output.lifetime = .keepAlways
        add(output)
    }

    @concurrent private static func testPair(_ correct: [String], _ recognized: [String]) async -> [String] {
        let from = Locale.Language(identifier:"ja"), to = Locale.Language(identifier:"zh-Hans")
        var report = [String]()
        for strategy in [TranslationSession.Strategy.lowLatency,.highFidelity] {
            let status = await LanguageAvailability(preferredStrategy:strategy).status(from:from,to:to)
            let name = strategy == .highFidelity ? "highFidelity" : "lowLatency"
            report.append("ja → zh-Hans \(name) \(status)")
            guard case .installed = status else { continue }
            let session = TranslationSession(installedSource:from,target:to,preferredStrategy:strategy)
            for (title,values) in [("正确原文",correct),("OCR",recognized)] {
                let requests = values.enumerated().compactMap { i,text -> TranslationSession.Request? in
                    if text.isEmpty { return nil }
                    return TranslationSession.Request(sourceText:text,clientIdentifier:String(i+1))
                }
                let started = Date()
                do {
                    let replies = try await session.translations(from:requests)
                    for result in replies {
                        report.append("\(title) \(result.clientIdentifier ?? "缺失编号") \(result.targetText)")
                    }
                    report.append("\(title) \(replies.count)/\(requests.count) \(Int(-started.timeIntervalSinceNow*1000)) ms")
                } catch { report.append("\(title) 翻译调用失败") }
            }
        }
        return report
    }
}
#endif
