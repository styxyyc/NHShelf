#if os(iOS)
import XCTest
import SwiftUI
import UIKit
@testable import NHShelf

/// Hosted tests use the real scroll views once the iOS SDK and a runtime exist.
/// All artwork comes from the app bundle and the shelf is always disposable.
final class ReaderSurfaceTests: XCTestCase {
    @MainActor
    func testAutomaticLetteringWithVision() async throws {
        let sandbox = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: sandbox) }
        let paths = Paths(profile: .demo, sandbox: sandbox, samples: SampleArt(directory: sandbox))
        try paths.prepare()
        let original = try PictureCodec.png(Checks.ocrFixture(chinese: true))
        try original.write(to: sandbox.appendingPathComponent("Tide-1.png"))
        let images = ImagePipeline(paths: paths, catalog: DemoCatalog())
        let page = ComicPage(number: 2, width: 1000, height: 500, image: .bundled(12), thumbnail: .bundled(12))
        let tile = ReaderTile(page: page, images: images, pixels: 1600, preloading: true)
        defer { tile.stop() }
        tile.frame = CGRect(x: 0, y: 0, width: 500, height: 640)
        let owner = ReaderTranslations()
        var options = ReaderTranslationOptions(enabled: true, source: .traditional)
        tile.setTranslation(owner.session(options, hint: nil))
        tile.layoutIfNeeded()
        tile.reveal()
        try await Task.sleep(for: .milliseconds(450))
        XCTAssertNil(owner.result(2, options: options), "preloading does not activate OCR")
        tile.setVisibleScale(1)
        let deadline = ContinuousClock.now.advanced(by: .seconds(25))
        while ContinuousClock.now < deadline && tile.subviews.compactMap({ $0 as? ReaderLettering }).isEmpty {
            try await Task.sleep(for: .milliseconds(35))
        }
        tile.layoutIfNeeded()
        let lettering = try XCTUnwrap(tile.subviews.compactMap { $0 as? ReaderLettering }.first)
        XCTAssertEqual(lettering.frame, CGRect(x: 0, y: 195, width: 500, height: 250))
        let picture = try XCTUnwrap(tile.subviews.compactMap { $0 as? UIImageView }.first)
        let text = try XCTUnwrap(picture.accessibilityValue)
        XCTAssertTrue(text.contains("这本书"))
        let rendered = try XCTUnwrap(lettering.subviews.compactMap { $0 as? UILabel }.first)
        XCTAssertEqual(rendered.text, text)
        for _ in 0..<20 where owner.placements(2,options:options) != [.placed] {
            try await Task.sleep(for:.milliseconds(30))
        }
        XCTAssertEqual(owner.placements(2,options:options),[.placed])
        XCTAssertEqual(owner.originalCount(2,options:options),0)
        XCTAssertEqual(owner.originalCount(1,options:options),0)
        XCTAssertEqual(rendered.backgroundColor?.cgColor.alpha, 1)
        XCTAssertEqual(rendered.frame, rendered.frame.integral)
        XCTAssertLessThan(rendered.frame.minY, lettering.bounds.height * 0.4)
        XCTAssertFalse(lettering.isUserInteractionEnabled)
        func capture(_ name: String) {
            let image = UIGraphicsImageRenderer(bounds: lettering.frame).image { output in
                tile.layer.render(in: output.cgContext)
            }
            let attachment = XCTAttachment(image: image)
            attachment.name = name
            attachment.lifetime = .keepAlways
            add(attachment)
        }
        capture("嵌字验证 · 译文")
        options.lettering = false
        tile.setTranslation(owner.session(options, hint: nil))
        XCTAssertNil(lettering.superview)
        XCTAssertNil(picture.accessibilityValue)
        capture("嵌字验证 · 原图")
        let bytes = try await images.original(page.image)
        XCTAssertEqual(original, bytes, "sharing never bakes lettering into an original")
        options.lettering = true
        tile.setTranslation(owner.session(options, hint: nil))
        XCTAssertEqual(picture.accessibilityValue, text)
        tile.setVisibleScale(0)
        XCTAssertNil(picture.accessibilityValue)
        XCTAssertFalse(tile.subviews.contains { $0 is ReaderLettering })
    }

    @MainActor
    func testVisiblePageLifecycle() async throws {
        let sandbox = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:sandbox) }
        let paths = Paths(profile:.demo,sandbox:sandbox)
        try paths.prepare()
        let page = DemoCatalog.book(0).pages[0]
        let images = ImagePipeline(paths:paths,catalog:DemoCatalog())
        var visible = PresentedPages()
        var events = [PagePresentation]()
        let tile = ReaderTile(page:page,images:images,pixels:960,preloading:true)
        defer { tile.stop() }
        tile.frame = CGRect(x:0,y:0,width:320,height:480)
        tile.displayed = { event in visible.apply(event); events.append(event) }
        tile.reveal()
        try await Task.sleep(for:.milliseconds(120))
        XCTAssertFalse(visible.contains(page.number))
        tile.setVisibleScale(1)
        let deadline = ContinuousClock.now.advanced(by:.seconds(8))
        while !visible.contains(page.number), ContinuousClock.now < deadline {
            try await Task.sleep(for:.milliseconds(20))
        }
        XCTAssertTrue(visible.contains(page.number))
        tile.setVisibleScale(2)
        tile.setVisibleScale(0)
        try await Task.sleep(for:.milliseconds(60))
        XCTAssertFalse(visible.contains(page.number))
        tile.setVisibleScale(1)
        try await Task.sleep(for:.milliseconds(60))
        XCTAssertTrue(visible.contains(page.number))
        tile.stop()
        try await Task.sleep(for:.milliseconds(60))
        XCTAssertFalse(visible.contains(page.number))
        XCTAssertEqual(events.map(\.visible),[true,false,true,false])
        XCTAssertNotEqual(events.first?.id,events.last?.id)
        let missing = ComicPage(number:page.number,width:100,height:100,
                                image:.stored(.local(UUID()),1),thumbnail:.stored(.local(UUID()),1))
        let failed = ReaderTile(page:missing,images:images,pixels:960)
        failed.displayed = { visible.apply($0) }
        defer { failed.stop() }
        let retry = try XCTUnwrap(failed.subviews.compactMap { $0 as? UIButton }.first)
        while retry.isHidden, ContinuousClock.now < deadline { try await Task.sleep(for:.milliseconds(20)) }
        XCTAssertFalse(retry.isHidden)
        XCTAssertFalse(visible.contains(page.number),"a failed visit is not readable")
        await images.stop()
    }

    @MainActor
    func testLetteringAndZoom() throws {
        let bounds = CGRect(x: 0, y: 0, width: 400, height: 800)
        let rect = ReaderLettering.imageRect(size: CGSize(width: 800, height: 1200), in: bounds)
        XCTAssertEqual(rect, CGRect(x: 0, y: 100, width: 400, height: 600))
        let source = TextBlock(text: "Read this book", box: CGRect(x: 0.1, y: 0.3, width: 0.35, height: 0.07))
        let layer = ReaderLettering(frame: rect)
        layer.display([PageCaption(original: source, translation: "读一读这本书")])
        layer.layoutIfNeeded()
        let label = try XCTUnwrap(layer.subviews.first as? UILabel)
        XCTAssertEqual(layer.placements,[.placed])
        XCTAssertEqual(label.frame.midX, 110, accuracy: 1)
        XCTAssertEqual(label.frame.midY, 201, accuracy: 1)
        XCTAssertFalse(layer.isUserInteractionEnabled)
        XCTAssertTrue(layer.bounds.contains(label.frame))
        layer.frame = CGRect(x: 0, y: 0, width: 800, height: 1200)
        layer.layoutIfNeeded()
        XCTAssertEqual(label.frame.midX, 220, accuracy: 1)
        XCTAssertEqual(label.frame.midY, 402, accuracy: 1)
        var selection: Int?
        layer.onSelect = { selection = $0 }
        let center = CGPoint(x: label.frame.midX, y: label.frame.midY)
        XCTAssertTrue(layer.hitTest(center, with: nil) === label)
        XCTAssertNil(layer.hitTest(CGPoint(x: 5,y: 8), with: nil))
        XCTAssertTrue(label.accessibilityActivate())
        XCTAssertEqual(selection, 0)
        layer.peek(0, active: true)
        XCTAssertLessThan(label.layer.opacity, 0.05)
        layer.peek(0, active: false)
        XCTAssertEqual(label.layer.opacity, 1)
        let longer = PageCaption(original: source, translation: String(repeating: "无法容纳的长译文", count: 45))
        var uncertain = source
        uncertain.role = .graphic
        uncertain.box.origin.y = 0.65
        layer.display([longer,PageCaption(original: uncertain, translation: "拟声词")])
        layer.layoutIfNeeded()
        XCTAssertTrue(layer.subviews.allSatisfy(\.isHidden))
        XCTAssertEqual(layer.placements,[.tight,.artwork])
        XCTAssertNil(layer.hitTest(center, with: nil))
        uncertain.role = .uncertain
        layer.display([PageCaption(original:uncertain,translation:"需要校对")])
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.review])
        var checked = PageCaption(original:uncertain,translation:"已校对",reviewed:true)
        layer.display([checked])
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.review],"没有可靠气泡边界时仍保留原画")
        uncertain.enclosure = uncertain.box.insetBy(dx:-0.04,dy:-0.02)
        checked = PageCaption(original:uncertain,translation:"已校对",reviewed:true)
        layer.display([checked])
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.placed],"核对后且位置充足时才显示")
        checked = PageCaption(original:uncertain,translation:longer.translation,reviewed:true)
        layer.display([checked])
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.tight],"核对后也不能截断长译文")
        layer.display([PageCaption(original:source,translation:"读"),PageCaption(original:source,translation:"书")])
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.overlap,.overlap])
        layer.display([PageCaption(original:source,translation:"重新排版")])
        layer.frame = CGRect(x:0,y:0,width:75,height:80)
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.tight])
        layer.frame = rect
        layer.layoutIfNeeded()
        XCTAssertEqual(layer.placements,[.placed])
        layer.display([])
        XCTAssertTrue(layer.subviews.isEmpty)
        XCTAssertTrue(layer.placements.isEmpty)
    }

    @MainActor
    func testReaderKeyCommands() throws {
        let view = ReaderCommands.Receiver(frame: .zero)
        var received = [String]()
        view.handler = { received.append($0) }
        let commands = try XCTUnwrap(view.keyCommands)
        let keys = [UIKeyCommand.inputLeftArrow, UIKeyCommand.inputRightArrow, " ", "b", UIKeyCommand.inputEscape, "w"]
        XCTAssertEqual(commands.compactMap(\.input), keys)
        for command in commands {
            XCTAssertEqual(command.modifierFlags, command.input == "w" ? .command : [])
            let isArrow = command.input == UIKeyCommand.inputLeftArrow || command.input == UIKeyCommand.inputRightArrow
            XCTAssertEqual(command.wantsPriorityOverSystemBehavior, isArrow)
            XCTAssertTrue(UIApplication.shared.sendAction(try XCTUnwrap(command.action), to: view, from: command, for: nil))
        }
        XCTAssertEqual(received, keys)
        XCTAssertEqual(view.inputView?.bounds.height, 0)
        view.handler = nil
        XCTAssertNil(view.keyCommands)
        XCTAssertFalse(view.canBecomeFirstResponder)
        for command in commands {
            UIApplication.shared.sendAction(try XCTUnwrap(command.action), to: view, from: command, for: nil)
        }
        XCTAssertEqual(received, keys, "inactive reader ignores commands while a panel owns input")
    }

    @MainActor
    func testLandscapeRegroupingAndPhysicalRTL() throws {
        let sandbox = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: sandbox) }
        let paths = Paths(profile: .demo, sandbox: sandbox)
        let images = ImagePipeline(paths: paths, catalog: DemoCatalog())
        let book = DemoCatalog.book(1)
        let view = PageScroller(frame: CGRect(x: 0, y: 0, width: 1180, height: 820))
        defer { view.discard() }
        func show(_ page: Int, paired: Bool, order: ReadingOrder) {
            let plan = PagePlan(pages: book.pages, paired: paired, order: order)
            view.configure(PagedSurface(book: book, plan: plan, images: images, pixels: 1600,
                                        fitWidth: false, current: .constant(page), tap: { _, _ in }))
            view.layoutIfNeeded()
        }

        show(3, paired: true, order: .forward)
        XCTAssertEqual(view.contentSize.width, 1180 * 4, accuracy: 0.5)
        XCTAssertEqual(view.contentOffset.x, 1180, accuracy: 0.5)
        XCTAssertEqual(view.subviews.compactMap { $0 as? ZoomSurface }.count, 3)
        let active = try XCTUnwrap(view.subviews.compactMap { $0 as? ZoomSurface }.first {
            $0.frame.contains(CGPoint(x: view.bounds.midX, y: view.bounds.midY))
        })
        active.layoutIfNeeded()
        active.setZoomScale(2.35, animated: false)
        XCTAssertTrue(active.zoomed)
        XCTAssertFalse(view.isScrollEnabled, "Pinch zoom must not page the outer scroll view")
        active.setZoomScale(1, animated: false)
        XCTAssertTrue(view.isScrollEnabled)
        show(3, paired: true, order: .backward)
        XCTAssertEqual(view.contentOffset.x, 1180 * 2, accuracy: 0.5)
        view.frame = CGRect(x: 0, y: 0, width: 410, height: 820)
        show(3, paired: false, order: .backward)
        XCTAssertEqual(view.contentOffset.x, 410 * 4, accuracy: 0.5)
        show(7, paired: false, order: .backward)
        XCTAssertEqual(view.contentOffset.x, 0, accuracy: 0.5)
        XCTAssertLessThanOrEqual(view.subviews.compactMap { $0 as? ZoomSurface }.count, 2)
    }

    @MainActor
    func testStripResizeAndVirtualization() {
        let paths = Paths(profile: .demo, sandbox: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString))
        let images = ImagePipeline(paths: paths, catalog: DemoCatalog())
        var book = DemoCatalog.book(0)
        book.pages = (1...1000).map { n in
            ComicPage(number: n, width: 800, height: 1200, image: .bundled(0), thumbnail: .bundled(0))
        }
        book.card.pageCount = book.pages.count
        let view = StripScroller(frame: CGRect(x: 0, y: 0, width: 820, height: 810))
        defer { view.discard() }
        view.configure(StripSurface(book: book, images: images, pixels: 2048, current: .constant(501), tap: { _, _ in }))
        view.layoutIfNeeded()
        XCTAssertEqual(view.contentSize.height, 820 * 1.5 * 1000, accuracy: 0.5)
        XCTAssertEqual(view.contentOffset.y, 820 * 1.5 * 500, accuracy: 0.5)
        view.setContentOffset(CGPoint(x: 0, y: view.contentOffset.y + 140), animated: false)
        let focus = (view.contentOffset.y + 810 * StripAnchor.focus) / 820
        view.frame = CGRect(x: 0, y: 0, width: 410, height: 760)
        view.layoutIfNeeded()
        XCTAssertEqual((view.contentOffset.y + 760 * StripAnchor.focus) / 410, focus, accuracy: 0.002)
        let count = view.canvas.subviews.compactMap { $0 as? ReaderTile }.count
        XCTAssertGreaterThan(count, 0)
        XCTAssertLessThan(count, 12)
    }
}
#endif
