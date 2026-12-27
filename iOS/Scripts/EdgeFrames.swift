// Decode only the disposable simulator stream. Retain unmodified XCTest
// screenshots, the per-frame measurements and a few transition frames.
import AVFoundation
import CoreImage
import CoreGraphics
import ImageIO
import Foundation

private enum Fault: Error { case frame, movie, output }

private func median(_ values:[Int]) -> Int { values.sorted()[values.count/2] }

/// Read narrow gutters on both sides, clear of the clock, rounded cards,
/// scroll indicator and tab labels. Do not compare the contents of a card.
private func margins(_ w:Int, _ h:Int, _ read:(Int,Int)->Int) -> [Int] {
    func sample(_ low:Int,_ high:Int) -> Int {
        var a = [Int]()
        for k in stride(from:low,through:high,by:4) {
            for x in [9,14,17,983,986,991] { a.append(read(w*x/1000,h*k/1000)) }
        }
        return median(a)
    }
    return [sample(15,39),sample(235,715),sample(950,979)]
}

private func still(_ url:URL) throws -> [Int] {
    guard let source = CGImageSourceCreateWithURL(url as CFURL,nil),
          let image = CGImageSourceCreateImageAtIndex(source,0,nil) else { throw Fault.frame }
    let w = image.width, h = image.height
    guard let context = CGContext(data:nil,width:w,height:h,bitsPerComponent:8,bytesPerRow:w*4,
            space:CGColorSpace(name:CGColorSpace.sRGB)!,bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue),
          let output = context.data else { throw Fault.frame }
    context.draw(image,in:CGRect(x:0,y:0,width:w,height:h))
    let bytes = output.assumingMemoryBound(to: UInt8.self)
    return margins(w,h){ x,y in
        let i = 4*(x+w*y)
        return (Int(bytes[i])*54+Int(bytes[i+1])*183+Int(bytes[i+2])*19+128)/256
    }
}

private struct Sample: Codable {
    let ms:Int
    let sides:[Int]
    let contrast:Int
    let change:Int
    let blank:Bool
    let controlY:Int?
    let posterPoints:Int?
}

// Track displacement of the actual illustration, separately from the text,
// controls and navigation chrome. Compare horizontal translations against
// the last stable frame of the same recorded gesture, not the source file.
private struct TranslationSample: Codable {
    let ms: Int
    let dx: Int
    let error: Int
    let trailingPoints: Int
}

private struct TranslationTrack: Codable {
    let width: Int
    let startMS: Int?
    let restingMS: Int?
    let intermediate: [Int]
    let samples: [TranslationSample]
}

private struct PosterGrid {
    static let width = 144, height = 24
    let ms: Int
    let grid: [UInt8]

    init(ms: Int, _ read: (Double,Double) -> UInt8) {
        self.ms = ms
        var values = [UInt8]()
        values.reserveCapacity(Self.width*Self.height)
        for y in 0..<Self.height {
            for x in 0..<Self.width {
                values.append(read((Double(x)+0.5)/Double(Self.width),
                                   0.1+0.8*(Double(y)+0.5)/Double(Self.height)))
            }
        }
        grid = values
    }

    // Only compare the common area. Ignore rounded corners and outer edges.
    private func match(_ target: Self, direction: Int) -> TranslationSample {
        let w = Self.width
        var best = Int.max, position = 0
        for step in 0...w*7/10 {
            let shift = step*direction
            let left = 6+max(0,-shift), right = w-6-max(0,shift)
            var error = 0
            for y in 0..<Self.height {
                for i in (y*w+left)..<(y*w+right) {
                    error += abs(Int(grid[i+shift]) - Int(target.grid[i]))
                }
            }
            let score = error*100 / ((right-left)*Self.height)
            if score < best { best = score; position = shift }
        }
        // When the incoming book still has about a third of a cover width
        // to travel, its neighbour should occupy the opposite edge. Use a
        // narrow strip inside the former card, away from the inter-card gap.
        let start = direction > 0 ? 6 : w - 18
        var visible = 0
        for y in 0..<Self.height {
            for x in start..<(start+12) where grid[w*y+x] < 214 { visible += 1 }
        }
        return TranslationSample(ms:ms, dx:position, error:(best+50)/100, trailingPoints:visible)
    }

    static func verify() throws {
        // A discontinuous jump has the same final picture as a smooth turn.
        // Verify that the metric tells these two cases apart in both directions.
        for (name,shifts) in [("ExploreLeft",[70,70,70,57,47,29,18,8,3,0,0]),
                              ("ExploreBack",[-70,-70,-70,-57,-47,-29,-18,-8,-3,0,0]),
                              ("ExploreCancel",[0,-7,-13,-13,-13,-8,-6,-4,-2,0,0])] {
            for skipping in [false,true] {
                let positions = skipping ? Array(shifts.prefix(5))+[0,0,0,0] : shifts
                let frames = positions.enumerated().map { i, shift in
                    PosterGrid(ms:16*i) { x,y in
                        let u = Int(x*Double(Self.width))-shift
                        let v = Int(y*100)
                        return UInt8(truncatingIfNeeded: u*u*17 + u*63 + v*u*5)
                    }
                }
                let result = try evaluate(frames, name:name)
                guard result.samples.map(\.dx) == positions, result.restingMS != nil,
                      skipping ? result.intermediate.count <= 1 : result.intermediate.count >= 3 else {
                    throw Fault.frame
                }
            }
        }
    }

    static func evaluate(_ frames: [Self], name: String) throws -> TranslationTrack {
        guard let target = frames.last, frames.count > 6 else { throw Fault.frame }
        let direction = name == "ExploreLeft" ? 1 : -1
        let rows = frames.map { $0.match(target,direction:direction) }
        let good = rows.filter { $0.error <= 19 }
        // Both committed swipes travel 56% of the original card width.
        // Entering the last 38% therefore requires release. A short cancel
        // instead holds at its extremum before returning to the same card.
        let threshold = name == "ExploreCancel" ?
            max(5,(good.map { abs($0.dx) }.max() ?? 0) * 4/5) : width * 38/100
        let mark = good.last { abs($0.dx) >= threshold }?.ms
        let after = good.filter { $0.ms > (mark ?? Int.max) }
        let rest = after.first { abs($0.dx) <= 1 }?.ms
        let passage = after.filter { $0.ms < (rest ?? 0) && abs($0.dx) > 1 && abs($0.dx) < threshold }
        return TranslationTrack(width:width,startMS:mark,restingMS:rest,
                                intermediate:Array(Set(passage.map(\.dx))).sorted(), samples:rows)
    }
}

private struct Report: Codable {
    let movement:[String:TranslationTrack]
    let detailMS:[String:Int]
    let stills:[String:[Int]]
    let recordingOffsetMS:Int
    let approximateShotTimes:[String:Double]
    let count:Int
    let possibleBlankFrames:Int
    let timeline:[Sample]
    let examples:[String:Int]
}

private struct Capture {
    var timeline = [Sample]()
    var grids = [String:[PosterGrid]]()
    var previous = [Int]()
    var choices = [String:(Int,Int,CGImage)]()
    var firstChange = [String:Int]()
    var lastQueryChange: Int?
    var details = [String:Int]()
    let context = CIContext(options:[.cacheIntermediates:false])

    mutating func process(_ buffer:CMSampleBuffer, shots:[String:Double], anchors:[Double]) throws {
        let t = CMSampleBufferGetPresentationTimeStamp(buffer).seconds
        guard t >= shots["Discover"]!,t <= shots["SearchRestored"]!,
              let frame = CMSampleBufferGetImageBuffer(buffer) else { return }
        guard CVPixelBufferLockBaseAddress(frame,.readOnly)==kCVReturnSuccess else { throw Fault.frame }
        defer { CVPixelBufferUnlockBaseAddress(frame,.readOnly) }
        let w = CVPixelBufferGetWidthOfPlane(frame,0), h = CVPixelBufferGetHeightOfPlane(frame,0)
        let row = CVPixelBufferGetBytesPerRowOfPlane(frame,0)
        guard w>300,h>300,let plane = CVPixelBufferGetBaseAddressOfPlane(frame,0) else { throw Fault.frame }
        let bytes = plane.assumingMemoryBound(to:UInt8.self)
        let sides = margins(w,h){ x,y in Int(bytes[x+row*y]) }
        var grid = [Int]()
        for j in 1..<80 {
            for i in 1..<46 { grid.append(Int(bytes[w*i/46+row*(h*j/80)])) }
        }
        let delta = zip(previous,grid).reduce(0){ $0+abs($1.0-$1.1) } / grid.count
        let contrast = (grid.max() ?? 0)-(grid.min() ?? 0)
        let ms = Int((t*1000).rounded())
        previous = grid
        var center: Int?, ink: Int?
        if t >= shots["Explore"]!, t <= shots["ExploreCancel"]! {
            // Observe both interior sides of the red button, clear of
            // the white text. Report physical pixels of this recording.
            let origin = Int(Double(h)*anchors[1])
            let height = max(1,Int(Double(h)*anchors[3]))
            let columns = [0.22,0.26,0.74,0.78].map { min(w-1,Int(Double(w)*(anchors[0]+anchors[2]*$0))) }
            let lo = max(0,origin-height/3), hi = min(h,origin+height*4/3)
            let band = (lo..<hi).filter { y in
                columns.filter { bytes[row*y+$0]<160 }.count >= 3
            }
            if let first = band.first, let last = band.last, band.count>height/3 {
                center = (first+last)/2
            }
            var visible = 0
            for i in 1...19 {
                let x = min(w-1,Int(Double(w)*(anchors[4]+anchors[6]*Double(i)/20)))
                for j in 1...19 {
                    let y = min(h-1,Int(Double(h)*(anchors[5]+anchors[7]*Double(j)/20)))
                    if bytes[row*y+x]<215 { visible += 1 }
                }
            }
            ink = visible
            let key = t < shots["ExploreLeft"]! ? "ExploreLeft" : t < shots["ExploreBack"]! ? "ExploreBack" : "ExploreCancel"
            grids[key,default:[]].append(PosterGrid(ms:ms) { rx,ry in
                let x = min(w-1,Int(Double(w)*(anchors[4]+anchors[6]*rx)))
                let y = min(h-1,Int(Double(h)*(anchors[5]+anchors[7]*ry)))
                return bytes[y*row+x]
            })
        }
        timeline.append(Sample(ms:ms,sides:sides,contrast:contrast,change:delta,blank:contrast<24,
                               controlY:center,posterPoints:ink))
        // Save one actual intermediate frame per gesture, by temporal change.
        // Keep only small, non-interactive previews for the visual review.
        // Once a transition is detected, also capture an already settled
        // frame at the requested time. A stable picture can have zero delta.
        for (a,b) in [("Discover","Profile"),("Profile","Scrolled"),("Scrolled","Returned"),
                      ("Returned","Account"),("Account","Pop"),("Appearance","Theme"),
                      ("Theme","Dark"),("DarkDiscover","DarkRevisit"),
                      ("DarkRevisit","Landscape"),("Landscape","Portrait"),
                      ("Portrait","Recent"),("Recent","Privacy"),("Privacy","SearchReturn"),
                      ("SearchReturn","SearchWide"),("SearchWide","SearchRestored"),
                      ("Explore","ExploreLeft"),("ExploreLeft","ExploreBack"),("ExploreBack","ExploreCancel")] {
            guard t > shots[a]!, t < shots[b]! else { continue }
            // Typing the query and tapping the matching row are separate
            // actions between Recent and Privacy. Measure the navigation
            // after the result list has settled, not the keyboard update.
            if b == "Privacy", delta >= 3 {
                if let lastQueryChange, ms - lastQueryChange > 340 {
                    firstChange[b] = nil
                    choices[b] = nil
                    for stage in ["Start", "Middle", "End"] { details[b+"-"+stage] = nil }
                }
                lastQueryChange = ms
            }
            if ["Account","Pop","Dark","Privacy","SearchReturn"].contains(b) {
                if firstChange[b] == nil && delta >= 3 { firstChange[b] = ms }
                if let initial = firstChange[b] {
                    for (name,wait) in [("Start",0),("Middle",85),("End",165)] {
                        let id = b+"-"+name
                        if ms-initial >= wait && details[id] == nil { details[id] = ms }
                    }
                }
            }
            guard delta>(choices[b]?.0 ?? 0) else { continue }
            let source = CIImage(cvPixelBuffer:frame)
            let scale = min(1,940/CGFloat(max(w,h)))
            let image = source.transformed(by:CGAffineTransform(scaleX:scale,y:scale))
            if let cg = context.createCGImage(image,from:image.extent) {
                choices[b] = (delta,ms,cg)
            }
        }
    }
}

// Simulator startup can take a few seconds after spawning recordVideo.
// Tie the wall clock to the actual light/dark switch, not process creation.
// Restrict the search to that tap and require a stable, large luminance step.
private func recordingOffset(_ asset: AVAsset, _ track: AVAssetTrack, near tap: Double) throws -> Double {
    let reader = try AVAssetReader(asset:asset)
    reader.timeRange = CMTimeRange(start:CMTime(seconds:tap-9,preferredTimescale:600),
                                   duration:CMTime(seconds:11,preferredTimescale:600))
    let stream = AVAssetReaderTrackOutput(track:track,outputSettings:[
        kCVPixelBufferPixelFormatTypeKey as String:kCVPixelFormatType_420YpCbCr8BiPlanarFullRange
    ])
    stream.alwaysCopiesSampleData = false
    reader.add(stream)
    guard reader.startReading() else { throw Fault.movie }
    defer { reader.cancelReading() }
    var bright = 0, dim = 0
    var first:Double?
    while let frame = stream.copyNextSampleBuffer() {
        guard let buffer = CMSampleBufferGetImageBuffer(frame),
              CVPixelBufferLockBaseAddress(buffer,.readOnly)==kCVReturnSuccess else { throw Fault.frame }
        defer { CVPixelBufferUnlockBaseAddress(buffer,.readOnly) }
        let w = CVPixelBufferGetWidthOfPlane(buffer,0), h = CVPixelBufferGetHeightOfPlane(buffer,0)
        let row = CVPixelBufferGetBytesPerRowOfPlane(buffer,0)
        guard let plane = CVPixelBufferGetBaseAddressOfPlane(buffer,0) else { throw Fault.frame }
        let bytes = plane.assumingMemoryBound(to:UInt8.self)
        var avg = 0
        for y in 1...20 {
            for x in 1...20 { avg += Int(bytes[w*x/21+row*(h*y/21)]) }
        }
        avg /= 400
        if avg>180 { bright += 1; dim = 0; first = nil }
        if avg<70 && bright>=4 {
            if first==nil { first = CMSampleBufferGetPresentationTimeStamp(frame).seconds }
            dim += 1
            if dim>=3, let first { return tap-first }
        }
    }
    throw Fault.frame
}

@main private struct Program {
    static func main() async throws {
        try PosterGrid.verify()
        let args = CommandLine.arguments
        if args.count == 2 && args[1] == "--self-test" { print("PASS  六组跳变与连续横移识别"); return }
        guard args.count == 5 else { throw Fault.frame }
        let folder = URL(fileURLWithPath:args[2])
        func name(_ key:String) -> URL { folder.appendingPathComponent(args[3]+"-"+key+".png") }
        var marks = try JSONDecoder().decode([String:Double].self,from:Data(contentsOf:URL(fileURLWithPath:args[4])))
        guard let tap = marks.removeValue(forKey:"switchMidpoint") else { throw Fault.frame }
        let asset = AVURLAsset(url:URL(fileURLWithPath:args[1]))
        guard let track = try await asset.loadTracks(withMediaType:.video).first else { throw Fault.movie }
        let offset = try recordingOffset(asset,track,near:tap)
        let points = (0..<8).compactMap { marks.removeValue(forKey:"point\($0)") }
        guard points.count==8, points.allSatisfy({ $0>0 && $0<1 }) else { throw Fault.frame }
        let shots = marks.mapValues { ($0-offset)*1000 }.mapValues { $0.rounded()/1000 }
        var stills = [String:[Int]]()
        for key in shots.keys { stills[key] = try still(name(key)) }
        let reader = try AVAssetReader(asset:asset)
        let output = AVAssetReaderTrackOutput(track:track,outputSettings:[
            kCVPixelBufferPixelFormatTypeKey as String:kCVPixelFormatType_420YpCbCr8BiPlanarFullRange
        ])
        output.alwaysCopiesSampleData = false
        reader.add(output)
        guard reader.startReading() else { throw reader.error ?? Fault.movie }
        var state = Capture()
        while let sample = output.copyNextSampleBuffer() {
            try autoreleasepool { try state.process(sample,shots:shots,anchors:points) }
        }
        guard reader.status == .completed else { throw reader.error ?? Fault.movie }
        for (key,(_,_,image)) in state.choices {
            guard let dest = CGImageDestinationCreateWithURL(name("During-"+key) as CFURL,"public.png" as CFString,1,nil)
                else { throw Fault.output }
            CGImageDestinationAddImage(dest,image,nil)
            guard CGImageDestinationFinalize(dest) else { throw Fault.output }
        }
        var movement = [String:TranslationTrack]()
        for (key,frames) in state.grids {
            movement[key] = try PosterGrid.evaluate(frames, name:key)
        }
        var additional = state.details
        for (name,track) in movement {
            guard let first = track.startMS, let done = track.restingMS else { continue }
            let positions = track.samples.filter { $0.error <= 19 && $0.ms > first && $0.ms < done && abs($0.dx)>1 }
            if !positions.isEmpty { additional[name+"-Release"] = positions[positions.count/2].ms }
            if name != "ExploreCancel", let outgoing = positions.first(where:{ abs($0.dx) >= 22 }) {
                additional[name+"-Outgoing"] = outgoing.ms
            }
        }
        // Read additional samples from the original asset without buffering
        // an entire recording in memory. Record actual, not requested, times.
        let generator = AVAssetImageGenerator(asset:asset)
        generator.requestedTimeToleranceBefore = CMTime(value:2,timescale:1000)
        generator.requestedTimeToleranceAfter = CMTime(value:2,timescale:1000)
        generator.maximumSize = CGSize(width:940,height:940)
        var detailMS = [String:Int]()
        for (id,ms) in additional.sorted(by:{ $0.value < $1.value }) {
            let time = CMTime(value:Int64(ms),timescale:1000)
            let (image,actual) = try await generator.image(at:time)
            guard let dest = CGImageDestinationCreateWithURL(name("During-"+id) as CFURL,"public.png" as CFString,1,nil)
            else { throw Fault.output }
            CGImageDestinationAddImage(dest,image,nil)
            guard CGImageDestinationFinalize(dest) else { throw Fault.output }
            detailMS[id] = Int((actual.seconds*1000).rounded())
        }
        let report = Report(movement:movement,detailMS:detailMS,stills:stills,recordingOffsetMS:Int((offset*1000).rounded()),approximateShotTimes:shots,count:state.timeline.count,
                            possibleBlankFrames:state.timeline.filter(\.blank).count,
                            timeline:state.timeline,examples:state.choices.mapValues { $0.1 })
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys]
        try encoder.encode(report).write(to:folder.appendingPathComponent(args[3]+".json"),options:.withoutOverwriting)
    }
}
