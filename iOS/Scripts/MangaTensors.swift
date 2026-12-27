import Foundation
import CoreGraphics
import ImageIO

/// Convert the published, labeled boxes to local model inputs only. The
/// negative controls are full textless panels, never a missing annotation.
private struct Sample: Decodable {
    struct Region: Decodable {
        let area: CGRect
        let columns: [String]
    }
    let name: String
    let scale: CGFloat
    let spread: Bool
    let regions: [Region]
}

private struct Input: Encodable {
    let name: String
    let columns: [String]
    let subset: String
}

@main struct MangaTensors {
    static func main() throws {
        let args = Array(CommandLine.arguments.dropFirst())
        print("macOS thermalState \(ProcessInfo.processInfo.thermalState.rawValue)")
        if args == ["thermal"] { return }
        guard args.count == 2 else { throw CocoaError(.fileReadUnknown) }
        let root = URL(fileURLWithPath: args[0])
        let output = URL(fileURLWithPath: args[1])
        var inputs = [Input]()
        for (subset, id) in [("开发", "D"), ("复测", "H")] {
            let base = root.appendingPathComponent(subset, isDirectory: true)
            let samples = try JSONDecoder().decode([Sample].self, from: Data(contentsOf: base.appendingPathComponent("labels.json")))
            for (index, sample) in samples.enumerated() {
                guard sample.name == "\(id)\(index + 1)",
                      let source = CGImageSourceCreateWithURL(base.appendingPathComponent(sample.name + ".png") as CFURL, nil),
                      let image = CGImageSourceCreateImageAtIndex(source, 0, nil),
                      image.width == Int((sample.spread ? 1600 : 1000) * sample.scale),
                      image.height == Int(1000 * sample.scale) else { throw CocoaError(.fileReadCorruptFile) }
                let blank = Sample.Region(area: CGRect(x: 0, y: 0, width: 1000, height: 1000), columns: [])
                for (n, label) in (sample.regions.isEmpty ? [blank] : sample.regions).enumerated() {
                    let box = label.area.applying(.init(scaleX: sample.scale, y: sample.scale)).integral
                    guard let area = image.cropping(to: box),
                          let ctx = CGContext(data: nil, width: 224, height: 224, bitsPerComponent: 8, bytesPerRow: 224,
                                              space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
                          let bytes = ctx.data else { throw CocoaError(.fileReadCorruptFile) }
                    ctx.interpolationQuality = .medium
                    ctx.draw(area, in: CGRect(x: 0, y: 0, width: 224, height: 224))
                    let key = "\(sample.name).\(n + 1)"
                    try Data(bytes: bytes, count: 224 * 224).write(to: output.appendingPathComponent(key + ".gray"))
                    inputs.append(Input(name: key, columns: label.columns, subset: subset))
                }
            }
        }
        guard inputs.count == 22, inputs.filter({ $0.columns.isEmpty }).count == 2 else {
            throw CocoaError(.fileReadCorruptFile)
        }
        try JSONEncoder().encode(inputs).write(to: output.appendingPathComponent("inputs.json"))
    }
}

