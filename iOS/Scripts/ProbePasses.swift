// Experimental per-pass results on detector geometry (no gold boxes).
extension NHShelfTests {
    @MainActor func testInspectPasses() async throws {
        for scene in (recoveryFixtures()+japaneseFixtures(holdout:false)) where ["R1","R3","R5","D6"].contains(scene.name) {
            let image = try scene.make()
            let lines = try await PageOCR.observations(image, source:scene.name == "R5" ? nil : .japanese,correction:true)
            guard let inspection = try GrayPage(image)?.analyze(lines,findGap:true) else { return XCTFail() }
            let extra = inspection.lines.compactMap { $0.text.count == 1 ? $0.enclosure : nil }
            let fields = inspection.gaps + extra
            print("NH_CROP",scene.name,"first",lines.map(\.text),"fields",fields.count)
            for (index,f) in fields.enumerated() {
                for ratio:CGFloat in [0,0.025,0.055,0.09] {
                    let edge = min(f.width*CGFloat(image.width),f.height*CGFloat(image.height))*ratio
                    let crop = f.insetBy(dx:edge/CGFloat(image.width),dy:edge/CGFloat(image.height))
                    for corrected in [false,true] {
                        let rows = try await PageOCR.recognizeRegion(image,region:crop,source:.japanese,singleCorrection:corrected)
                        print("NH_CROP",scene.name,index,ratio,corrected,
                              rows.map { "\($0.text) \(Int($0.confidence*100))" })
                    }
                }
            }
        }
    }
}
