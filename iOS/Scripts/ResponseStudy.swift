import Foundation
import Darwin
@testable import NHShelf

/// Reuse identical inputs across builds. Run each mode in a fresh process.
/// This reports the Mac process RSS and not an estimate of device memory.
@main struct ResponseStudy {
    @MainActor static func main() async throws {
        let mode = CommandLine.arguments[1]
        let start = ContinuousClock.now
        func ms(_ t: ContinuousClock.Instant) -> Int {
            let d = t.duration(to: .now).components
            return Int(d.seconds * 1000 + d.attoseconds / 1_000_000_000_000_000)
        }
        if mode == "search" {
            var shelf = Library()
            for n in 1...5020 {
                let card = Card(id: .site(n), title: "海边来信 第 \(n) 卷", cover: .bundled(n % 12),
                                pageCount: 120, tagIDs: [100], tags: [Tag(id: 100, type: "artist", name: "海风")])
                shelf.markFavorite(card, true, now: Date(timeIntervalSince1970: Double(n)), discovered: true)
            }
            for term in ["", "海边", "海边来芯", "4018", "海风"] {
                var times: [Int] = []
                var count = 0
                for _ in 1...7 {
                    let time = ContinuousClock.now
                    let found = shelf.shelf(.favorites, folder: nil, query: term, sort: .recent)
                    times.append(ms(time))
                    count = found.count
                    if term == "海边来芯" { precondition(found.isEmpty) }
                    if term == "4018" { precondition(found.map(\.card.id) == [.site(4018)]) }
                }
                print("query \(term) count \(count) medianMS \(times.sorted()[3]) trials \(times)")
            }
        } else {
            let enabled = mode == "on"
            let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            defer { try? FileManager.default.removeItem(at: root) }
            let paths = Paths(profile: .demo, sandbox: root)
            try paths.prepare()
            let images = ImagePipeline(paths: paths, catalog: DemoCatalog())
            let page = DemoCatalog.book(0).pages[1]
            let session = ReaderTranslations()
            let job = ReaderTranslations.Key(number: 2, source: .japanese, target: .simplified)
            let time = ContinuousClock.now
            let bitmap = try await images.picture(page.image, pixels: 2560, intent: .reader)
            print("imageMS \(ms(time)) \(bitmap.width)x\(bitmap.height)")
            let ocrStart = ContinuousClock.now
            let ocr = Task {
                if enabled { _ = await session.request(job, image: bitmap, hint: nil, revision: 0) }
            }
            let book = DemoCatalog.book(0)
            let flip = ContinuousClock.now
            for n in [3,4,3,2,1,2,3,4,3,2] {
                let image = try await images.picture(book.pages[n-1].image, pixels: 2560, intent: .reader)
                precondition(image.width > 100)
            }
            print("10 turnsMS \(ms(flip)) transport=bundled")
            await ocr.value
            print("readyMS \(ms(ocrStart))")
            await images.stop()
        }
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        print("mode \(mode) totalMS \(ms(start)) peakBytes \(usage.ru_maxrss)")
    }
}
