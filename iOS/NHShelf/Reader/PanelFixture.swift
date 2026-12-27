#if DEBUG
import Foundation
import CoreGraphics
import CoreText

/// A generated input for the isolated UI suite. Import through the real CBZ
/// decoder. Vision, lettering, page effects and zoom see only ordinary pixels.
enum PanelFixture {
    static func page(_ index: Int) throws -> Data {
        guard let ctx = CGContext(data: nil, width: 1000, height: 1500, bitsPerComponent: 8, bytesPerRow: 4000,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { throw ShelfError.invalidImage }
        ctx.setFillColor(gray: 1,alpha: 1)
        ctx.fill(CGRect(x: 0,y: 0,width: 1000,height: 1500))
        ctx.setStrokeColor(gray: 0.05,alpha: 1)
        ctx.setLineWidth(7)
        func frame(_ rect: CGRect, _ shade: CGFloat) {
            ctx.setFillColor(gray: shade,alpha: 1)
            ctx.fill(rect)
            ctx.stroke(rect)
        }
        frame(CGRect(x: 65,y: 823,width: 418,height: 590),0.23)
        frame(CGRect(x: 517,y: 823,width: 418,height: 590),0.75)
        frame(CGRect(x: 65,y: 86,width: 870,height: 697),0.47)
        ctx.setFillColor(gray: 0.85,alpha: 1)
        ctx.fillEllipse(in: CGRect(x: 156,y: 930,width: 236,height: 236))
        ctx.setFillColor(gray: 0.23,alpha: 1)
        ctx.fillEllipse(in: CGRect(x: 222,y: 980,width: 212,height: 212))
        ctx.setFillColor(gray: 0.16,alpha: 1)
        for x in [535,580,740,790] {
            ctx.fill(CGRect(x: x, y: 832, width: 15, height: 385))
        }
        for x in [115,485,655] {
            ctx.setFillColor(gray: 0.25,alpha: 1)
            ctx.fill(CGRect(x: x,y: 94,width: 192,height: 190 + x%127))
        }
        let text = ["閱讀這本書","明天見面","圖書館"][index%3]
        ctx.setFillColor(gray: 1,alpha: 1)
        ctx.fillEllipse(in: CGRect(x: 161,y: 409,width: 678,height: 254))
        ctx.strokeEllipse(in: CGRect(x: 161,y: 409,width: 678,height: 254))
        let font = CTFontCreateWithName("PingFangTC-Semibold" as CFString, 86, nil)
        let label = NSAttributedString(string: text, attributes: [
            NSAttributedString.Key(kCTFontAttributeName as String): font,
            NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(gray: 0, alpha: 1)
        ])
        ctx.textPosition = CGPoint(x: 500-43*text.count,y: 506)
        CTLineDraw(CTLineCreateWithAttributedString(label),ctx)
        guard let image = ctx.makeImage() else { throw ShelfError.invalidImage }
        return try PictureCodec.png(image)
    }
}
#endif
