
// Diagnostic variant also measures how much printed border remains in a
// known annotation crop. The app itself never receives the annotation file.
extension NHShelfTests {
    @MainActor func testInspectCrops() async throws {
        for scene in recoveryFixtures() where ["R1","R3","R5","R6","R7"].contains(scene.name) {
            let bitmap = try scene.make()
            let first = try await PageOCR.observations(bitmap,source:.japanese,correction:true)
            guard let map = GrayPage(bitmap) else { return XCTFail("Cannot open sample") }
            let scan = try map.analyze(first,findGap:true)
            func rect(_ b: CGRect) -> [Int] {
                [b.minX,b.minY,b.width,b.height].map { Int(($0*1000).rounded()) }
            }
            func show(_ origin:String, _ records:[TextBlock]) {
                print("NH_CROP",scene.name,origin,records.map {
                    "\($0.text) \(Int($0.confidence*100)) \($0.vertical ? "V":"H") \($0.retry ? "retry":"ok") \(rect($0.box)) \($0.enclosure.map(rect) ?? [])"
                })
            }
            show("first",scan.lines)
            if let gap = scan.gap {
                print("NH_CROP",scene.name,"gap",rect(gap))
                show("detector",try await PageOCR.recognizeRegion(bitmap,region:gap,source:.japanese))
            }
            for (idx,r) in scene.regions.enumerated() where !r.source.trimmingCharacters(in:.whitespaces).isEmpty {
                let box = r.area.applying(CGAffineTransform(scaleX:1/scene.width,y:1/scene.height))
                for amount: CGFloat in [0.008,0.025,0.042,0.063] {
                    let crop = box.insetBy(dx:amount,dy:amount)
                    guard crop.width>0.02, crop.height>0.02 else {continue}
                    show("annotation-\(idx)-\(amount)",
                         try await PageOCR.recognizeRegion(bitmap,region:crop,source:.japanese))
                }
            }
        }
    }
}
