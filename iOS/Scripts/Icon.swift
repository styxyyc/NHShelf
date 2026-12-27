import CoreGraphics
import Foundation
import ImageIO

// Draw the mark in vector coordinates, keeping the full square for system masking.
func rgb(_ hex: Int) -> CGColor {
    CGColor(red: CGFloat(hex >> 16) / 255, green: CGFloat((hex >> 8) & 255) / 255,
            blue: CGFloat(hex & 255) / 255, alpha: 1)
}

func icon(_ mode: String) throws {
    let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!
    let c = CGContext(data: nil, width: 1024, height: 1024, bitsPerComponent: 8, bytesPerRow: 4096,
                      space: colorSpace, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
    let dark = mode == "-Dark", mono = mode == "-Tinted"
    let bg = mono ? [0x383838, 0x080808] : (dark ? [0x362534, 0x100D15] : [0xff5656, 0xd60942])
    let glyph = mono ? [0xffffff, 0xcfcfcf] : (dark ? [0xff7668, 0xf01b51] : [0xffffff, 0xffe1dc])
    func gradient(_ colors: [Int], _ a: CGPoint, _ b: CGPoint) {
        let fill = CGGradient(colorsSpace: colorSpace, colors: colors.map(rgb) as CFArray, locations: [0,1])!
        c.drawLinearGradient(fill, start: a, end: b, options: [.drawsBeforeStartLocation,.drawsAfterEndLocation])
    }
    gradient(bg, CGPoint(x: 364, y: 1002), CGPoint(x: 708, y: 0))
    func book(x: Double, y: Double, width: Double, height: Double, angle: Double, label: Bool = false) {
        c.saveGState()
        c.translateBy(x: x, y: y)
        c.rotate(by: angle)
        let rect = CGRect(x: -width / 2, y: 0, width: width, height: height)
        let path = CGMutablePath()
        path.addRoundedRect(in: rect, cornerWidth: 31, cornerHeight: 31)
        if label {
            path.addRoundedRect(in: CGRect(x: -width*0.28, y: 65, width: width*0.56, height: 26), cornerWidth: 11, cornerHeight: 11)
            path.addRoundedRect(in: CGRect(x: -width*0.28, y: 112, width: width*0.56, height: 26), cornerWidth: 11, cornerHeight: 11)
        }
        c.setShadow(offset: CGSize(width: 4, height: -18), blur: 30, color: CGColor(gray: 0, alpha: dark ? 0.48 : 0.14))
        c.setFillColor(rgb(glyph[1]))
        c.addPath(path)
        c.fillPath(using: .evenOdd)
        c.setShadow(offset: .zero, blur: 0, color: nil)
        c.addPath(path)
        c.clip(using: .evenOdd)
        gradient(glyph, CGPoint(x: 0, y: height), CGPoint(x: 0, y: -45))
        c.restoreGState()
    }
    book(x: 275, y: 249, width: 118, height: 515, angle: 0)
    book(x: 445, y: 249, width: 148, height: 454, angle: 0, label: true)
    book(x: 744, y: 255, width: 132, height: 526, angle: 0.273)
    let path = "NHShelf/Resources/Assets.xcassets/AppIcon.appiconset/AppIcon\(mode).png"
    let output = CGImageDestinationCreateWithURL(URL(fileURLWithPath: path) as CFURL, "public.png" as CFString, 1, nil)!
    CGImageDestinationAddImage(output, c.makeImage()!, nil)
    guard CGImageDestinationFinalize(output) else { throw CocoaError(.fileWriteUnknown) }
}

for variant in ["","-Dark","-Tinted"] { try icon(variant) }
