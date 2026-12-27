/// Self-authored, offline test set. Draw the annotation ground truth first.
/// Nothing in the app knows these strings, coordinates or fixture names.
import Foundation
import CoreGraphics
import CoreText
@testable import NHShelf

struct JapaneseRegion: Codable {
    let area: CGRect
    let columns: [String] // reading order
    let meaning: String
    var vertical = false
    var style = "plain"
    var source: String { columns.joined() }
}

struct JapanesePanel: Codable {
    let name: String
    let regions: [JapaneseRegion]
    var dark = false
    var scale = 1.0
    var spread = false
    var width: CGFloat { spread ? 1600 : 1000 }
    var height: CGFloat { 1000 }
    func make() throws -> CGImage {
        let w = Int(width * scale), h = Int(height * scale)
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 4 * w,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { throw ShelfError.invalidImage }
        ctx.scaleBy(x: scale, y: scale)
        let paper: CGFloat = dark ? 0.06 : 1
        let ink: CGFloat = dark ? 1 : 0.03
        ctx.setFillColor(gray: paper, alpha: 1)
        ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
        ctx.setStrokeColor(gray: ink, alpha: 1)
        ctx.setLineWidth(5)
        ctx.stroke(CGRect(x: 16, y: 16, width: width - 32, height: height - 32))
        if spread { ctx.stroke(CGRect(x: width / 2 - 11, y: 17, width: 22, height: height - 34)) }
        if scale < 1 || regions.isEmpty {
            for y in stride(from: 24, to: 974, by: 11) {
                for x in stride(from: 24 + y % 7, to: Int(width) - 24, by: 11) {
                    ctx.setFillColor(gray: ink, alpha: 0.48)
                    ctx.fillEllipse(in: CGRect(x: x, y: y, width: 5, height: 5))
                }
            }
        }
        // A border, a stylized cloud and halftone shading make the blank negative nontrivial.
        ctx.move(to: CGPoint(x: 18, y: 80))
        ctx.addCurve(to: CGPoint(x: width - 20, y: 74), control1: CGPoint(x: 430, y: 170),
                     control2: CGPoint(x: width - 300, y: 12))
        ctx.strokePath()
        func write(_ text: String, x: CGFloat, y: CGFloat, font: String, size: CGFloat, angle: CGFloat = 0) {
            ctx.saveGState()
            ctx.translateBy(x: x, y: height - y)
            ctx.rotate(by: angle)
            ctx.textMatrix = .identity
            ctx.textPosition = .zero
            let attributes: [NSAttributedString.Key: Any] = [
                NSAttributedString.Key(kCTFontAttributeName as String): CTFontCreateWithName(font as CFString, size, nil),
                NSAttributedString.Key(kCTForegroundColorAttributeName as String): CGColor(gray: ink, alpha: 1)
            ]
            CTLineDraw(CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: attributes)), ctx)
            ctx.restoreGState()
        }
        for region in regions {
            let rect = region.area
            let box = CGRect(x: rect.minX, y: height - rect.maxY, width: rect.width, height: rect.height)
            let path = CGPath(roundedRect: box, cornerWidth: 47, cornerHeight: 47, transform: nil)
            if region.style != "effect" {
                ctx.setFillColor(gray: paper, alpha: scale < 1 ? 0.55 : 1)
                ctx.addPath(path)
                ctx.drawPath(using: .fillStroke)
            }
            let decorated = region.style == "flourish" || region.style == "effect"
            let font = decorated ? "HiraMinProN-W6" : "HiraginoSans-W5"
            let count = CGFloat(region.columns.map(\.count).max() ?? 1)
            let n = CGFloat(region.columns.count)
            let length = (region.vertical ? rect.height : rect.width) - 56
            let cross = (region.vertical ? rect.width : rect.height) - 48
            let point = floor(min(58, length / (count * 1.08), cross / (n * 1.3)))
            for (i, line) in region.columns.enumerated() {
                let offset = (CGFloat(i) - (n - 1) / 2) * point * 1.26
                if region.style == "hand" {
                    // Hand-drawn く and し, in our own strokes. No font.
                    ctx.saveGState()
                    ctx.translateBy(x: rect.midX - 110, y: height - rect.midY)
                    ctx.setLineCap(.round)
                    ctx.setLineJoin(.round)
                    ctx.setLineWidth(10)
                    ctx.move(to: CGPoint(x: 77, y: 52))
                    ctx.addLine(to: CGPoint(x: 23, y: 4))
                    ctx.addLine(to: CGPoint(x: 78, y: -47))
                    ctx.move(to: CGPoint(x: 137, y: 57))
                    ctx.addCurve(to: CGPoint(x: 210, y: -19), control1: CGPoint(x: 132, y: -15), control2: CGPoint(x: 112, y: -94))
                    ctx.strokePath()
                    ctx.restoreGState()
                } else if region.vertical {
                    let x = rect.midX - offset - point / 2
                    let top = rect.minY + 27
                    for (j, glyph) in line.enumerated() {
                        let y = top + point * (CGFloat(j) * 1.05 + 0.9)
                        write(String(glyph), x: x, y: y, font: font, size: point)
                    }
                    if region.style == "ruby", i == 0 {
                        for (j, glyph) in "あした".enumerated() {
                            write(String(glyph), x: x + point * 1.03,
                                  y: top + point * (CGFloat(j) + 1) * 0.45, font: font, size: point * 0.43)
                        }
                    }
                } else {
                    let y = rect.midY + offset + point * 0.36
                    let x = rect.midX - point * CGFloat(line.count) / 2
                    if decorated {
                        for (j, glyph) in line.enumerated() {
                            write(String(glyph), x: x + CGFloat(j) * point, y: y + sin(Double(j)) * 8,
                                  font: font, size: point, angle: j.isMultiple(of: 2) ? 0.12 : -0.15)
                        }
                    } else { write(line, x: x, y: y, font: font, size: point) }
                }
            }
        }
        guard let image = ctx.makeImage() else { throw ShelfError.invalidImage }
        return image
    }
}

func japaneseFixtures(holdout: Bool) -> [JapanesePanel] {
    func region(_ x: Double, _ y: Double, _ w: Double, _ h: Double, _ lines: [String], _ ref: String,
                _ vertical: Bool = false, _ style: String = "plain") -> JapaneseRegion {
        JapaneseRegion(area: CGRect(x: x, y: y, width: w, height: h), columns: lines, meaning: ref, vertical: vertical, style: style)
    }
    if holdout {
        return [
            JapanesePanel(name: "H1", regions: [
                region(588, 104, 285, 680, ["姉さんには", "まだ言わないで"], "先别告诉姐姐", true),
                region(102, 92, 270, 660, ["わかったよ"], "知道啦", true)]),
            JapanesePanel(name: "H2", regions: [region(64, 120, 866, 218, ["チケットは買ってないよ"], "我还没买票呢"),
                                         region(80, 430, 810, 203, ["じゃあ、急ごう！"], "那就快走吧！")], dark: true),
            JapanesePanel(name: "H3", regions: [region(65, 120, 826, 252, ["きっと大丈夫だよ"], "一定没问题的", false, "flourish"),
                                         region(90, 439, 550, 244, ["ざあざあ"], "哗啦哗啦", false, "effect")], scale: 0.46),
            JapanesePanel(name: "H4", regions: [region(95, 110, 590, 194, ["コーヒーを二つ"], "请给我两杯咖啡"),
                                        region(95, 315, 590, 188, ["砂糖はいりません"], "不要糖")], spread: true),
            JapanesePanel(name: "H5", regions: [], dark: true)]
    }
    return [
        JapanesePanel(name: "D1", regions: [region(70, 87, 832, 215, ["今日は海へ行こう"], "今天去海边吧"),
                                    region(80, 408, 815, 268, ["ちょっと待って", "まだ早いよ"], "等一下，还早呢")]),
        JapanesePanel(name: "D2", regions: [region(571, 99, 316, 712, ["明日は", "出かけないよ"], "明天不出门", true, "ruby"),
                                    region(212, 95, 293, 665, ["本当ですか"], "真的吗", true)]),
        JapanesePanel(name: "D3", regions: [region(80, 160, 855, 218, ["ケーキはちっちゃいね"], "蛋糕好小呀"),
                                    region(115, 478, 782, 208, ["先生、行かないで！"], "老师，别走！")], dark: true),
        JapanesePanel(name: "D4", regions: [region(61, 95, 744, 250, ["かばんを忘れたよ"], "忘带包啦"),
                                    region(80, 416, 659, 255, ["ドキドキ"], "怦怦", false, "effect")], scale: 0.38),
        JapanesePanel(name: "D5", regions: [region(903, 71, 535, 213, ["花火だよ"], "是烟花呀", false, "flourish"),
                                    region(117, 53, 548, 220, ["見えた？"], "看见了吗？"),
                                    region(248, 376, 268, 445, ["見えない"], "看不见", true)], spread: true),
        JapanesePanel(name: "D6", regions: [region(144, 177, 500, 268, ["くし"], "梳子", false, "hand")]),
        JapanesePanel(name: "D7", regions: [])]
}


/// Additional scenes for pages where two speech fields can be missed
/// together. These never enter the established development/holdout results.
func recoveryFixtures() -> [JapanesePanel] {
    let one = JapaneseRegion(area:CGRect(x:72,y:76,width:385,height:220),
                             columns:["くし"],meaning:"梳子",style:"hand")
    let two = JapaneseRegion(area:CGRect(x:512,y:384,width:392,height:264),
                             columns:["くし"],meaning:"梳子",style:"hand")
    let base = JapaneseRegion(area:CGRect(x:74,y:707,width:520,height:126),
                              columns:["ここにあるよ"],meaning:"在这里哦")
    let empty = JapaneseRegion(area:CGRect(x:80,y:370,width:332,height:248),
                               columns:[" "],meaning:"")
    let narrow = JapaneseRegion(area:CGRect(x:687,y:72,width:158,height:286),
                                columns:["出発"],meaning:"出发",vertical:true)
    return [
        JapanesePanel(name:"R1",regions:[one,two,empty]),
        JapanesePanel(name:"R2",regions:[one,two,base,empty]),
        JapanesePanel(name:"R3",regions:[one,two,narrow,empty],dark:true),
        JapanesePanel(name:"R4",regions:[empty],dark:true),
        JapanesePanel(name:"R5",regions:[
            JapaneseRegion(area:CGRect(x:130,y:103,width:339,height:139),columns:["もういいの？"],meaning:"已经好了吗？"),
            JapaneseRegion(area:CGRect(x:547,y:397,width:342,height:177),columns:["ちょっと待ってよ"],meaning:"等一下啊"),
            empty,base],scale:0.29),
        JapanesePanel(name:"R6",regions:[
            JapaneseRegion(area:CGRect(x:115,y:68,width:502,height:211),columns:["きょうは寒いね"],meaning:"今天真冷啊"),
            JapaneseRegion(area:CGRect(x:642,y:342,width:184,height:508),columns:["ゆっくり","帰ろう"],meaning:"慢慢回家吧",vertical:true),
            empty],dark:true,scale:0.35),
        JapanesePanel(name:"R7",regions:[empty,one],scale:0.54)
    ]
}

/// Additional fixed follow-up after the two-field change. All speech differs
/// from the development scenes. Keep these results in their own report.
func additionalPanels() -> [JapanesePanel] {
    func line(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ text: [String],
              _ meaning:String, _ vertical:Bool=false, _ style:String="plain") -> JapaneseRegion {
        .init(area:CGRect(x:x,y:y,width:w,height:h),columns:text,meaning:meaning,vertical:vertical,style:style)
    }
    return [
        JapanesePanel(name:"F1", regions:[
            line(718,83,188,682,["もうすぐ","雨が降るね"],"快要下雨了呢",true),
            line(340,117,214,660,["傘はあるよ"],"有伞呢",true),
            line(63,585,240,228,[" "],"")],scale:0.47),
        JapanesePanel(name:"F2", regions:[
            line(92,63,570,188,["メモは持った？"],"带便签了吗？"),
            line(119,308,751,227,["まだ書いてないよ"],"我还没写呢",false,"flourish"),
            line(107,654,381,143,["ごめんね"],"对不起呀"),
            line(602,605,284,219,[" "],"")],dark:true,scale:0.38),
        JapanesePanel(name:"F3", regions:[
            line(930,72,536,156,["駅はどっち？"],"车站在哪边？"),
            line(940,400,338,175,["こっちだよ"],"在这边呀"),
            line(68,157,642,200,["ありがとう！"],"谢谢！",false,"flourish"),
            line(278,526,366,224,[" "],"")],scale:0.31,spread:true),
        JapanesePanel(name:"F4", regions:[
            line(696,77,175,526,["ちょっと","休もうか"],"休息一会儿吧",true),
            line(248,211,281,608,["うん","そうしよう"],"嗯，就这样吧",true),
            line(584,693,291,151,[" "],"")],dark:true,scale:0.32),
        JapanesePanel(name:"F5", regions:[
            line(118,93,269,145,[" "],""),
            line(608,265,248,419,[" "],""),
            line(101,610,310,232,[" "],"")],scale:0.39)
    ]
}
