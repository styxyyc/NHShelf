// Appended to a temporary XCTest copy. Observe, do not teach, the text.
// Empty ground-truth regions have an explicit false-positive check.
import CryptoKit
import UIKit
extension NHShelfTests {
    @MainActor func testSupplementalBalloons() async throws {
        for scene in recoveryFixtures() {
            let image = try scene.make()
            let png = try PictureCodec.png(image)
            let sha = SHA256.hash(data:png).map { String(format:"%02x",$0) }.joined()
            let picture = XCTAttachment(data:png,uniformTypeIdentifier:"public.png")
            picture.name = scene.name
            picture.lifetime = .keepAlways
            add(picture)
            for hint in [ReaderLanguage.japanese,nil] {
                for retry in [false,true] {
                    let start = CACurrentMediaTime()
                    let items = try await PageOCR.recognize(image,source:hint,enhanced:retry)
                    let timeMS = (CACurrentMediaTime()-start)*1000
                    var outside = [String]()
                    var answers = Array(repeating:[String](),count:scene.regions.count)
                    var display = [Bool]()
                    for block in items {
                        let center = CGPoint(x:block.box.midX*scene.width,y:block.box.midY*scene.height)
                        if let idx = scene.regions.firstIndex(where:{ $0.area.contains(center) }) {
                            answers[idx].append(block.text)
                        } else { outside.append(block.text) }
                        display.append(block.canLetter)
                    }
                    let inputs = scene.regions.map { $0.source.filter { !$0.isWhitespace } }
                    let outputs = answers.map { $0.joined().filter { !$0.isWhitespace } }
                    let row:[String:Any] = ["scene":scene.name,"source":hint?.rawValue ?? "auto","enhanced":retry,
                        "ms":timeMS,"inputs":inputs,"outputs":outputs,"outside":outside,"eligible":display,"sha256":sha]
                    let data = try JSONSerialization.data(withJSONObject:row,options:[.sortedKeys])
                    print("NH_RECOVERY "+String(decoding:data,as:UTF8.self))
                    XCTAssertTrue(outside.isEmpty)
                    for i in inputs.indices where inputs[i].isEmpty {
                        XCTAssertTrue(outputs[i].isEmpty,"Empty balloon")
                    }
                }
            }
        }
    }
}
