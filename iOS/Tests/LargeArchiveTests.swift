#if targetEnvironment(simulator)
import XCTest
import UIKit
@testable import NHShelf

final class LargeArchiveTests: XCTestCase {
    private static func resident() -> Int {
        var info = mach_task_basic_info()
        var count = mach_msg_type_number_t(MemoryLayout.size(ofValue: info) / 4)
        let result = withUnsafeMutablePointer(to: &info) {
            $0.withMemoryRebound(to: integer_t.self, capacity: Int(count)) {
                task_info(mach_task_self_, task_flavor_t(MACH_TASK_BASIC_INFO), $0, &count)
            }
        }
        return result == KERN_SUCCESS ? Int(info.resident_size / 1048576) : -1
    }

    func testRepeatedManifestReads() async throws {
        let source = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples/catalog.cbz").standardizedFileURL
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".cbz")
        try FileManager.default.copyItem(at: source, to: url)
        defer { try? FileManager.default.removeItem(at: url) }
        let index = try await FolderScanner().index(url: url, in: [])
        let mounted = MountedBooks(folders: [index.folder])
        let card = try XCTUnwrap(index.cards.first)
        let origin = try XCTUnwrap(card.mountedSource)
        let archive = try ComicArchive(url: url)
        for page in [1, 2, 3, 2, 1] {
            let bytes = try await mounted.data(origin, number: page)
            XCTAssertEqual(bytes, try archive.contents(at: page - 1))
        }
        try Data([0]).write(to: url)
        do {
            _ = try await mounted.data(origin, number: 1)
            XCTFail("Stale manifest")
        } catch ShelfError.folderChanged {}
    }

    @MainActor func testMountedSequence() async throws {
        let fixtures = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../.build/reader-trial").standardizedFileURL
        let fm = FileManager.default
        let large = fixtures.appendingPathComponent("large.cbz")
        guard fm.fileExists(atPath: large.path) else { throw XCTSkip("Local performance fixture required") }
        let root = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: root) }
        let paths = Paths(profile: .demo, sandbox: root)
        try paths.prepare()
        let url = root.appendingPathComponent("large.cbz")
        try fm.copyItem(at: large, to: url)
        let formats = try ComicArchive(url: fixtures.appendingPathComponent("formats.cbz"))
        for i in 0..<3 {
            let bitmap = try PictureCodec.decode(formats.contents(at: i), pixels: 768)
            XCTAssertGreaterThan(bitmap.width, 0)
        }
        try await Task.sleep(for: .milliseconds(600))
        let startRSS = Self.resident()
        var peak = startRSS
        let monitor = Task { @MainActor in
            while !Task.isCancelled {
                peak = max(peak, Self.resident())
                try? await Task.sleep(for: .milliseconds(20))
            }
        }
        defer { monitor.cancel() }
        let start = CACurrentMediaTime()
        let index = try await FolderScanner().index(url: url, in: [])
        let mounted = MountedBooks(folders: [index.folder])
        let book = try await mounted.open(XCTUnwrap(index.cards.first))
        let opened = CACurrentMediaTime()
        XCTAssertEqual(book.pages.count, 144)
        XCTAssertTrue(book.pages.allSatisfy { $0.width == 1024 && $0.height == 1536 })
        let images = ImagePipeline(paths: paths, catalog: DemoCatalog(), mounted: mounted)
        let warm = PageWarmup()
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.first as? UIWindowScene)
        let window = try XCTUnwrap(scene.windows.first { !$0.isHidden })
        let view = UIImageView(frame: window.bounds)
        window.addSubview(view)
        defer { warm.stop(); view.removeFromSuperview() }
        var times = [Double](), hits = 0
        for n in 1...144 {
            let before = CACurrentMediaTime()
            let page = book.pages[n-1]
            let pixels = ReaderSizing.fittedPixels(for: page, limit: 1536)
            warm.update(book: book, visible: n...n, distance: 2, pixels: 1536, images: images)
            if images.cachedPage(page.image, pixels: pixels, visible: true) != nil { hits += 1 }
            let image = try await images.picture(page.image, pixels: pixels, intent: .reader)
            view.image = UIImage(cgImage: image)
            CATransaction.flush()
            times.append((CACurrentMediaTime()-before)*1000)
            if n <= 96 { try await Task.sleep(for: .milliseconds(80)) }
        }
        let endRSS = Self.resident()
        warm.stop()
        view.image = nil
        view.removeFromSuperview()
        try await Task.sleep(for: .milliseconds(500))
        let back = Self.resident()
        await images.stop()
        try await Task.sleep(for: .milliseconds(500))
        func stats(_ values: ArraySlice<Double>) -> String {
            let sorted = values.sorted()
            return String(format: "%.2f/%.2f", sorted[sorted.count/2], sorted[Int(Double(sorted.count)*0.95)])
        }
        print("TRIAL openMs=\((opened-start)*1000) firstMs=\(times[0]) normal=\(stats(times[1..<96])) fast=\(stats(times[96...])) hits=\(hits) RSS=\(startRSS)/\(peak)/\(endRSS)/\(back)/\(Self.resident())")
    }
}
#endif
