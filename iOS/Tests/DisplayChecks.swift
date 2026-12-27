import Foundation
import CoreGraphics
import SwiftUI
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    static func panelPage(dark: Bool = false, color: Bool = false, border: Bool = false,
                          edgeDetail: Bool = false) throws -> CGImage {
        let width = 800, height = 1200
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width*4,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { throw CheckFailure(description: "cannot create fixture") }
        ctx.setFillColor(gray: dark ? 0 : 1, alpha: 1)
        ctx.fill(CGRect(x: 0,y: 0,width: width,height: height))
        ctx.setFillColor(red: color ? 0.88 : dark ? 0.89 : 0.1, green: dark ? 0.89 : 0.1, blue: dark ? 0.89 : 0.1, alpha: 1)
        if border { ctx.fill(CGRect(x: 0,y: 0,width: width,height: height)) }
        else {
            ctx.fill([CGRect(x: 62,y: 66,width: 676,height: 490),
                      CGRect(x: 62,y: 611,width: 268,height: 509),
                      CGRect(x: 370,y: 611,width: 368,height: 509)])
        }
        if edgeDetail { ctx.fill(CGRect(x: 3,y: 40,width: 8,height: 9)) }
        guard let image = ctx.makeImage() else { throw CheckFailure(description: "test image") }
        return image
    }

    @MainActor static func visualAids() async throws {
        for theme in ThemeColor.allCases {
            for increased in [false,true] {
                let fill = theme.readerFill(increased: increased).resolve(in: EnvironmentValues())
                let luminance = 0.2126*Double(fill.linearRed) + 0.7152*Double(fill.linearGreen)
                    + 0.0722*Double(fill.linearBlue)
                let ratio = 1.05 / (0.05 + luminance)
                print(String(format: "Reader action %@ high=%d ratio=%.2f", theme.rawValue, increased ? 1 : 0, ratio))
                try check(ratio >= (increased ? 7 : 4.5), "white confirm label against the reading action fill")
                let link = theme.link(in: .dark, increased: increased).resolve(in: EnvironmentValues())
                let surface = Color(red: 0.222, green: 0.222, blue: 0.23).resolve(in: EnvironmentValues())
                func brightness(_ c: Color.Resolved) -> Double {
                    0.2126 * Double(c.linearRed) + 0.7152 * Double(c.linearGreen) + 0.0722 * Double(c.linearBlue)
                }
                let dark = (brightness(link) + 0.05) / (brightness(surface) + 0.05)
                print(String(format: "Dark link %@ high=%d ratio=%.2f", theme.rawValue, increased ? 1 : 0, dark))
                try check(dark >= (increased ? 7 : 4.5), "accent text on the dark presentation surface")
                for scheme in [ColorScheme.dark, .light] {
                    var environment = EnvironmentValues()
                    environment.colorScheme = scheme
                    environment.shelfTheme = theme
                    let text = ShelfTint.link.resolve(in: environment)
                    let button = ShelfTint.prominent.resolve(in: environment)
                    try check(text == theme.link(in: scheme, increased: false)
                              && button == theme.readerFill(increased: false), "per-surface tint")
                }
            }
        }
        var options = ReaderSettings()
        try check(options.display == PageDisplay() && options.breakMinutes == 0, "nonintrusive defaults")
        options.display.trim = true
        options.display.panels = true
        options.display.mono = .negative
        options.display.color = .warm
        options.breakMinutes = 20
        let data = try JSONEncoder().encode(options)
        try check(try JSONDecoder().decode(ReaderSettings.self, from: data) == options, "display presets")
        for dark in [false,true] {
            let image = try panelPage(dark: dark)
            let png = try PictureCodec.png(image)
            let layout = try await PageAnalysis.inspect(image, display: options.display)
            try check(layout.crop.minX > 0.03 && layout.crop.minX < 0.078 &&
                      layout.crop.minY > 0.03 && layout.crop.minY < 0.067, "safely inset light and dark edges")
            let right = layout.panels(order: .backward)
            let left = layout.panels(order: .forward)
            try check(left.count == 3 && right.count == 3 && left.first == right[1] &&
                      left[0].midX < left[1].midX && right.last!.minY > right.first!.maxY, "ordered panel gutters")
            let display = try await PageAnalysis.render(image, analysis: layout, display: options.display, dark: true)
            try check(display.width < image.width && display.height < image.height && !layout.isColor, "crop is display-only")
            try check(try PictureCodec.png(image) == png, "source bytes are untouched")
            let view = CGRect(x: 10,y: 20,width: 400,height: 510)
            let full = PageAnalysis.sourceFrame(window: layout.crop, display: view)
            let mapped = TextBlock(text: "", box: layout.crop).frame(in: full)
            try check(abs(mapped.minX-view.minX) < 0.01 && abs(mapped.maxY-view.maxY) < 0.01, "lettering crop matrix")
        }
        let plain = try await PageAnalysis.inspect(panelPage(border: true), display: options.display)
        try check(plain.crop == PageAnalysis.unit && plain.panels(order: .forward).isEmpty,
                  "unreliable panels fall back to standard zoom")
        let edge = try await PageAnalysis.inspect(panelPage(edgeDetail: true), display: options.display)
        try check(edge.crop.minX <= 0.00375 && edge.crop.maxY >= 0.966, "preserve edge details")
        let color = try await PageAnalysis.inspect(panelPage(color: true), display: options.display)
        try check(color.isColor && options.display.effect(color: true, dark: false) == .warm, "distinct color override")
        options.display.mono = .automatic
        try check(options.display.effect(color: false, dark: true) == .negative &&
                  options.display.effect(color: false, dark: false) == .original, "system night palette")
        var clock = BreakClock()
        let now = Date(timeIntervalSince1970: 500)
        clock.set(active: true, now: now)
        clock.set(active: false, now: now.addingTimeInterval(240))
        try check(clock.remaining(minutes: 5, now: now.addingTimeInterval(7200)) == 60, "paused time excluded")
        clock.set(active: true, now: now.addingTimeInterval(7300))
        try check(clock.remaining(minutes: 5, now: now.addingTimeInterval(7360)) == 0, "resumed reading")
        clock.restart(now: now.addingTimeInterval(7360))
        try check(clock.remaining(minutes: 5, now: now.addingTimeInterval(7361)) == 299, "next period")
    }
}
#if os(macOS)

extension Checks {
    /// White is the worst-case cover for fixed white lettering. Measure the
    /// real tile at the page counter's baseline away from foreground glyphs.
    @MainActor static func continueContrast() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at:root) }
        let paths = Paths(profile:.demo,sandbox:root)
        try paths.prepare()
        let state = ShelfStore(profile:.demo,service:DemoCatalog(),disk:DiskShelf(paths:paths),library:Library())
        let color = CGColorSpace(name:CGColorSpace.sRGB)!
        let ctx = CGContext(data:nil,width:360,height:540,bitsPerComponent:8,bytesPerRow:1440,space:color,
                            bitmapInfo:CGImageAlphaInfo.noneSkipLast.rawValue)!
        ctx.setFillColor(gray:1,alpha:1)
        ctx.fill(CGRect(x:0,y:0,width:360,height:540))
        let sample = 201
        RenderSamples.images[sample] = ctx.makeImage()
        defer { RenderSamples.images[sample] = nil }
        var cover = DemoCatalog.card(1)
        cover.cover = .bundled(sample)
        cover.title = "晨"
        let tile = ContinueTile(entry:Entry(card:cover,page:2))
            .frame(width:392,height:154)
            .environment(state).environment(BookNavigation())
        let renderer = ImageRenderer(content:tile)
        renderer.scale = 1
        guard let image = renderer.cgImage,
              let result = CGContext(data:nil,width:392,height:154,bitsPerComponent:8,bytesPerRow:392*4,space:color,
                                     bitmapInfo:CGImageAlphaInfo.noneSkipLast.rawValue),
              let raw = result.data?.assumingMemoryBound(to:UInt8.self) else { throw CheckFailure(description:"tile render") }
        result.draw(image,in:CGRect(x:0,y:0,width:392,height:154))
        func component(_ x: Int,_ y: Int) -> Double {
            let i = 4*(y*392+x)
            return Double(Int(raw[i])+Int(raw[i+1])+Int(raw[i+2]))/765
        }
        func light(_ v:Double) -> Double { v <= 0.04045 ? v/12.92 : pow((v+0.055)/1.055,2.4) }
        let white = component(58,78)
        let background = (70..<91).map { component(270,$0) }.max()!
        let text = light(background + (1-background) * 0.84)
        let ratio = (text+0.05)/(light(background)+0.05)
        print(String(format:"White cover %.3f · counter background %.3f · contrast %.2f",white,background,ratio))
        try check(white > 0.97 && ratio >= 4.5, "reading counter on a bright white cover")
        await state.deactivate()
    }
}
#endif
