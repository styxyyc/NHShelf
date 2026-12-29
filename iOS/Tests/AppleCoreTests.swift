#if os(iOS) && targetEnvironment(simulator)
import XCTest
import UIKit
@testable import NHShelf

final class AppleCoreTests: XCTestCase {
    #if canImport(NHShelfRust)
    @MainActor func testPages() throws {
        let samples = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../Core/samples").standardizedFileURL
        let url = samples.appendingPathComponent("pages.cbz")
        print("Rust crate", AppleCore.version)
        let window = UIWindow(windowScene: try XCTUnwrap(UIApplication.shared.connectedScenes.first as? UIWindowScene))
        let controller = UIViewController()
        window.rootViewController = controller
        let view = UIImageView(frame: window.bounds)
        controller.view.addSubview(view)
        window.isHidden = false
        defer { window.isHidden = true }
        weak var released: AppleCore.Book?
        do {
            let book = try AppleCore.Book(url)
            released = book
            XCTAssertEqual(book.count, 3)
            let native = try ComicArchive(url: url)
            for index in [0, 1, 2, 0] {
                let name = String(decoding: try book.read(index, nameOnly: true), as: UTF8.self)
                XCTAssertEqual(name, "漫画/\([1,2,10][index]).png")
                let data = try book.read(index)
                XCTAssertEqual(data, try native.contents(at: index))
                view.image = try XCTUnwrap(UIImage(data: data))
                let rendered = UIGraphicsImageRenderer(size: CGSize(width: 1, height: 1)).image { _ in
                    view.drawHierarchy(in: CGRect(x: 0, y: 0, width: 1, height: 1), afterScreenUpdates: true)
                }
                let context = try XCTUnwrap(CGContext(data: nil, width: 1, height: 1, bitsPerComponent: 8,
                    bytesPerRow: 4, space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
                context.draw(try XCTUnwrap(rendered.cgImage), in: CGRect(x: 0, y: 0, width: 1, height: 1))
                let pixel = try XCTUnwrap(context.data).assumingMemoryBound(to: UInt8.self)
                XCTAssertEqual(Int(pixel[index]), index == 1 ? 128 : 255, accuracy: 2)
                XCTAssertLessThan(pixel[(index+1)%3], 3)
                XCTAssertLessThan(pixel[(index+2)%3], 3)
            }
        }
        XCTAssertNil(released)
        XCTAssertThrowsError(try AppleCore.Book(samples.appendingPathComponent("truncated.cbz")))
        _ = try AppleCore.Book(url)
    }
    #else
    func testNeedsCore() throws { throw XCTSkip("Run Scripts/apple-core.sh first") }
    #endif
}
#endif
