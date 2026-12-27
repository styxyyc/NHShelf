// Round10, Approved-N/Export.swift. Regenerate from the project root with Scripts/icons.sh.
import Foundation
import CoreGraphics
import ImageIO

// Standalone 1024-point drawings, in top-left coordinates.
let space = CGColorSpace(name: CGColorSpace.sRGB)!
typealias F = CGFloat
func point(_ x:F,_ y:F) -> CGPoint { CGPoint(x:x,y:y) }
func color(_ n:Int) -> CGColor {
    CGColor(red:F(n>>16)/255,green:F(n>>8&255)/255,blue:F(n&255)/255,alpha:1)
}
func bitmap(_ w:Int,_ h:Int) -> CGContext {
    CGContext(data:nil,width:w,height:h,bitsPerComponent:8,bytesPerRow:w*4,space:space,bitmapInfo:CGImageAlphaInfo.noneSkipLast.rawValue)!
}
func write(_ image:CGImage,_ name:String) {
    let dest=CGImageDestinationCreateWithURL(URL(fileURLWithPath:name+".png") as CFURL,"public.png" as CFString,1,nil)!
    CGImageDestinationAddImage(dest,image,nil)
    precondition(CGImageDestinationFinalize(dest))
}
func box(_ x:F,_ y:F,_ w:F,_ h:F,_ r:F) -> CGPath {
    CGPath(roundedRect:CGRect(x:x,y:y,width:w,height:h),cornerWidth:r,cornerHeight:r,transform:nil)
}
func shape(_ draw:(CGMutablePath)->Void) -> CGPath {
    let p=CGMutablePath()
    draw(p)
    return p
}
extension CGMutablePath {
    func m(_ x:F,_ y:F) { move(to:point(x,y)) }
    func l(_ x:F,_ y:F) { addLine(to:point(x,y)) }
    func q(_ a:F,_ b:F,_ x:F,_ y:F) { addQuadCurve(to:point(x,y),control:point(a,b)) }
    func b(_ a:F,_ b:F,_ d:F,_ e:F,_ x:F,_ y:F) {
        addCurve(to:point(x,y),control1:point(a,b),control2:point(d,e))
    }
}
typealias Style = IconStyle
struct Palette {
    let name:String, top:Int, base:Int, light:Int, deep:Int
    init(_ n:String,_ a:Int,_ b:Int,_ l:Int,_ d:Int) { name=n; top=a; base=b; light=l; deep=d }
}
let coral = Palette("珊瑚红",0xff635d,0xdb1045,0xff8874,0x3a202d)
func render(_ choice:Style,_ ink:Palette,_ dark:Bool) -> CGImage {
    if choice == .classic && ink.name == coral.name {
        let path="NHShelf/Resources/Assets.xcassets/AppIcon.appiconset/AppIcon"+(dark ? "-Dark":"")+".png"
        return CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithURL(URL(fileURLWithPath:path) as CFURL,nil)!,0,nil)!
    }
    let c=bitmap(1024,1024)
    c.translateBy(x:0,y:1024)
    c.scaleBy(x:1,y:-1)
    func save(_ body:()->Void) { c.saveGState(); body(); c.restoreGState() }
    func shade(_ p:CGPath,_ colors:[Int],_ x:F,_ y:F,_ u:F,_ v:F,_ rim:F=0) {
        save {
            c.addPath(p)
            c.clip(using:.evenOdd)
            let g=CGGradient(colorsSpace:space,colors:colors.map(color) as CFArray,locations:nil)!
            c.drawLinearGradient(g,start:point(x,y),end:point(u,v),options:[.drawsBeforeStartLocation,.drawsAfterEndLocation])
            if rim>0 {
                c.addPath(p); c.setStrokeColor(CGColor(gray:1,alpha:rim)); c.setLineWidth(6); c.strokePath()
            }
        }
    }
    func bg(_ colors:[Int]) { shade(box(0,0,1024,1024,0),colors,278,0,690,1024) }
    func lift(_ opacity:F,_ blur:F,_ drop:F,_ body:()->Void) {
        save {
            c.setShadow(offset:CGSize(width:drop*0.16,height:-drop),blur:blur,color:CGColor(gray:0,alpha:opacity))
            c.beginTransparencyLayer(auxiliaryInfo:nil)
            body()
            c.endTransparencyLayer()
        }
    }
    func mirror(_ x:F,_ body:()->Void) {
        for s:F in [-1,1] {
            save { c.translateBy(x:x,y:0); c.scaleBy(x:s,y:1); body() }
        }
    }
    func blend(_ a:Int,_ b:Int,_ t:F)->Int {
        var n=0
        for shift in [0,8,16] {
            let x=F((a>>shift)&255),y=F((b>>shift)&255)
            n |= Int((x+(y-x)*t).rounded()) << shift
        }
        return n
    }
    let top=dark ? ink.light:0xffffff
    let mid=dark ? ink.top:blend(top,ink.top,0.07)
    let low=dark ? blend(ink.top,ink.base,0.48):blend(top,ink.top,0.23)
    let edge=dark ? ink.base:blend(ink.top,0xffffff,0.49)
    let body=[top,mid,low]
    bg(dark ? [ink.deep,0x090a12]:[ink.top,ink.base])
    func spine(_ x:F,_ y:F,_ w:F,_ h:F,_ angle:F=0,_ label:Bool=false, cut:F?=nil, levelHeight:F?=nil) {
        save {
            c.translateBy(x:x,y:y)
            c.rotate(by:angle)
            let p=shape { p in
                let radius:F=choice == .classic ? 31:34
                if let cut {
                    let left=point(-w/2,-h), right=point(w/2,-h+cut)
                    let baseL=point(-w/2,0), baseR=point(w/2,0)
                    p.m(-w/2,-h/2)
                    p.addArc(tangent1End:left,tangent2End:right,radius:17)
                    p.addArc(tangent1End:right,tangent2End:baseR,radius:radius)
                    p.addArc(tangent1End:baseR,tangent2End:baseL,radius:radius)
                    p.addArc(tangent1End:baseL,tangent2End:left,radius:radius)
                    p.closeSubpath()
                } else if let levelHeight {
                    // Intersect both rotated edges with the same horizontal cap.
                    func cap(_ u:F) -> CGPoint {
                        point(u,(-levelHeight/2-sin(angle)*u)/cos(angle)-h/2)
                    }
                    let left=cap(-w/2), right=cap(w/2)
                    let baseL=point(-w/2,0), baseR=point(w/2,0)
                    p.m(-w/2,-h/2)
                    p.addArc(tangent1End:left,tangent2End:right,radius:21)
                    p.addArc(tangent1End:right,tangent2End:baseR,radius:radius)
                    p.addArc(tangent1End:baseR,tangent2End:baseL,radius:radius)
                    p.addArc(tangent1End:baseL,tangent2End:left,radius:radius)
                    p.closeSubpath()
                } else {
                    p.addPath(box(-w/2,-h,w,h,radius))
                }
                if label {
                    for k:F in [65,112] { p.addPath(box(-w*0.28,-k-26,w*0.56,26,12)) }
                }
            }
            lift(dark ? 0.39:0.17,31,18) {
                shade(p,body,0,-h,0,0,0.31)
                if choice != .classic {
                    save {
                        c.setAlpha(0.21)
                        shade(p,[edge,top,mid,edge],-w/2,0,w/2,0)
                    }
                }
            }
        }
    }
    switch choice {
    case .classic:
        spine(275,775,118,515)
        spine(445,775,148,454,0,true)
        spine(744,769,132,526,-0.273)
    case .n:
        // The left joint is open. Only the right joint overlaps.
        let axis:F=197, width:F=122
        let height:F=622, radius:F=34
        let gap:F=14, overlap:F=106
        let xmin:F=300
        let xmax=512+axis-width/2+overlap
        let w:F=118
        // Solve the rotated rounded rectangle's exact bounding box.
        let dx=xmax-xmin-2*radius, dy=height-2*radius
        let half=(w-2*radius)/2
        var a:F=0.5
        for _ in 0..<10 {
            a=atan2(dx-2*half*cos(a),dy-2*half*sin(a))
        }
        let length=(dy-2*half*sin(a))/cos(a)+2*radius
        let cx=(xmin+xmax)/2
        func tilted() {
            spine(cx+sin(a)*length/2,512+cos(a)*length/2,w,length,-a,levelHeight:height)
        }
        let bottom=512+height/2
        // Keep the left spine parallel to the diagonal with a constant gap.
        let leftX=512-axis-width/2
        let leftY=512+(w/2+gap+cos(a)*(leftX-cx))/sin(a)
        spine(512-axis,bottom,width,bottom-leftY,0,true,cut:width/tan(a))
        tilted()
        spine(512+axis,512+height/2,width,height)
    case .turn:
        // Continuously curved edges and rounded sheet tips.
        lift(0.19,37,21) {
            mirror(512) {
                let cover=shape { p in
                    p.m(0,345); p.q(130,270,300,291); p.q(352,297,352,347)
                    p.l(352,686); p.q(352,752,287,746); p.b(125,734,42,796,0,796)
                }
                shade(cover,[edge,low],0,793,355,531,0.3)
            }
        }
        mirror(512) {
            lift(0.20,23,13) {
                let leaf=shape { p in
                    p.m(0,342); p.q(90,259,239,242); p.q(310,234,310,304)
                    p.l(310,631); p.q(310,690,254,692); p.b(119,695,45,762,0,762)
                }
                shade(leaf,[edge,mid,top],0,480,272,490,0.3)
            }
        }
        lift(0.23,35,11) {
            let turning=shape { p in
                p.m(512,347); p.q(527,266,651,199); p.q(726,159,726,244)
                p.l(726,534); p.q(726,580,681,604)
                p.b(596,647,549,690,512,762)
            }
            shade(turning,[edge,top,mid],510,348,722,384,0.51)
        }
    case .stack:
        func row(_ x:F,_ y:F,_ reversed:Bool) {
            lift(0.22,33,19) {
                c.translateBy(x:x,y:y)
                if reversed { c.translateBy(x:610,y:0); c.scaleBy(x:-1,y:1) }
                let p=shape { p in
                    p.m(573,0); p.b(620,0,620,72,573,72)
                    p.l(124,72); p.b(58,72,58,168,124,168); p.l(573,168)
                    p.b(620,168,620,240,573,240); p.l(120,240)
                    p.b(-40,240,-40,0,120,0)
                }
                let pages=shape { p in
                    p.m(565,41); p.q(536,120,565,200); p.l(116,200)
                    p.b(20,200,20,41,116,41)
                }
                shade(pages,[ink.base,ink.top,edge],321,60,321,166)
                shade(p,body,177,0,181,240,0.36)
            }
        }
        row(231,523,false)
        row(183,261,false)
    case .single:
        c.translateBy(x:512,y:512); c.rotate(by:-0.138)
        lift(0.23,39,24) {
            shade(box(-235,-281,470,601,70),[mid,edge],0,123,0,315)
            shade(box(-210,168,428,116,49),[ink.base,ink.top,edge],0,224,0,280)
            let cover=shape { p in
                p.m(-235,253); p.l(-235,-226); p.q(-235,-316,-144,-316)
                p.l(174,-316); p.q(235,-316,235,-255)
                p.l(235,157); p.q(235,219,174,219); p.l(-152,219)
                p.q(-235,219,-235,299)
            }
            shade(cover,body,-86,-303,97,244,0.38)
            save {
                c.addPath(cover); c.clip(); c.setAlpha(0.5)
                shade(box(-235,-317,82,630,0),[edge,top,mid,edge],-235,0,-153,0)
            }
            let tag=shape { p in
                p.m(25,-316); p.l(140,-316); p.l(140,-86); p.q(140,-68,125,-79)
                p.l(82,-114); p.l(40,-79); p.q(25,-68,25,-86)
            }
            lift(0.14,12,8) { shade(tag,dark ? [ink.deep,blend(ink.deep,ink.base,0.47)]:[ink.base,ink.top],50,-316,96,-71,0.23) }
        }
    }
    return c.makeImage()!
}

// A grayscale master for system tinting. Preserve the approved paths, lighting
// and layer order, using the same neutral material for system tinting.
func tinted(_ style: Style) -> CGImage {
    let neutral = Palette("Tint", 0xe7e7e7, 0xa4a4a4, 0xffffff, 0x383838)
    let image = render(style, neutral, true)
    let c = CGContext(data: nil, width: 1024, height: 1024, bitsPerComponent: 8, bytesPerRow: 1024,
                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue)!
    c.draw(image, in: CGRect(x: 0, y: 0, width: 1024, height: 1024))
    return c.makeImage()!
}

@main struct Export {
    static func main() throws {
        let root = URL(fileURLWithPath: "NHShelf/Resources/Assets.xcassets")
        let template = try String(contentsOf: root.appendingPathComponent("AppIcon.appiconset/Contents.json"), encoding: .utf8)
        let preview = """
        {"images":[{"filename":"light.png","idiom":"universal","scale":"1x"},
        {"filename":"dark.png","idiom":"universal","scale":"1x","appearances":[{"appearance":"luminosity","value":"dark"}]}],
        "info":{"author":"xcode","version":1}}
        """
        for style in Style.allCases {
            let mono = tinted(style)
            let item = ApplicationIcon(style: style)
            let name = item.rawValue
            let icons = root.appendingPathComponent(name + ".appiconset")
            let proofs = root.appendingPathComponent("Preview" + name + ".imageset")
            for dir in [icons, proofs] {
                try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            }
            if item != .original {
                try template.replacingOccurrences(of: "AppIcon", with: name)
                    .write(to: icons.appendingPathComponent("Contents.json"), atomically: true, encoding: .utf8)
                write(mono, icons.appendingPathComponent(name + "-Tinted").path)
            }
            try preview.write(to: proofs.appendingPathComponent("Contents.json"), atomically: true, encoding: .utf8)
            for dark in [false,true] {
                let image = render(style, coral, dark)
                if item != .original { write(image, icons.appendingPathComponent(name + (dark ? "-Dark" : "")).path) }
                let proof = bitmap(320,320)
                proof.interpolationQuality = .high
                proof.draw(image, in: CGRect(x:0, y:0, width:320, height:320))
                write(proof.makeImage()!, proofs.appendingPathComponent(dark ? "dark" : "light").path)
            }
            print(name, item.title)
        }
    }
}
