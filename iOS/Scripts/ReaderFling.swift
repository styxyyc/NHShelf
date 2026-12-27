import Foundation
import CoreGraphics
@testable import NHShelf

/// Deliberately slower than the user's swipes. There is no URLSession in this test.
private actor SlowPages: HTTPClient {
    private let sample: Data
    private let delay: Int
    private(set) var requests = [Int: Int]()

    init(sample: Data, delay: Int) {
        self.sample = sample
        self.delay = delay
    }

    func send(_ request: URLRequest, limit: Int) async throws -> Data {
        guard let url = request.url else { throw ShelfError.invalidURL }
        if url.path.hasSuffix("/cdn") {
            return Data(#"{"image_servers":["https://i4.nhentai.net"],"thumb_servers":["https://t2.nhentai.net"]}"#.utf8)
        }
        guard let page = Int(url.deletingPathExtension().lastPathComponent) else { throw ShelfError.invalidURL }
        requests[page, default: 0] += 1
        try await Task.sleep(for: .milliseconds(delay + page % 3 * delay / 10))
        return sample
    }
}

@main
struct ReaderFling {
    enum Failure: Error { case unfinished, missedReturn, duplicateRequest, outsideWindow }

    enum Pattern {
        case returnTrip
        case forward(milliseconds: Int)
    }

    @MainActor static func main() async throws {
        let sample = try SampleArt.bundled.data(1)
        for delay in [220, 480, 950] {
            for distance in 1...3 {
                try await run(sample: sample, distance: distance, delay: delay, pattern: .returnTrip)
            }
        }
        for delay in [480, 950] {
            for distance in 0...3 {
                try await run(sample: sample, distance: distance, delay: delay, pattern: .forward(milliseconds: 650))
            }
        }
        for distance in 2...3 {
            try await run(sample: sample, distance: distance, delay: 950, pattern: .forward(milliseconds: 450))
        }
    }

    @MainActor private static func run(sample: Data, distance: Int, delay: Int, pattern: Pattern) async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let paths = Paths(profile: .guest, sandbox: root)
        try paths.prepare()
        let host = SlowPages(sample: sample, delay: delay)
        let pipeline = ImagePipeline(paths: paths, catalog: SiteCatalog(http: host))
        let pages = (1...40).map { n in
            let image = Artwork.remote(path: "galleries/456/\(n).png", thumbnail: false)
            return ComicPage(number: n, width: 924, height: 1400, image: image, thumbnail: image)
        }
        let card = Card(id: .site(456), title: "快翻", cover: .bundled(1), pageCount: pages.count)
        let book = Book(card: card, pages: pages)
        let warmup = PageWarmup()
        let pixels = ReaderSizing.fittedPixels(for: pages[0], limit: 1600)
        var visible = [Int: Task<CGImage, Error>]()
        var hits = [Int]()
        // Match the lifetime of the center and immediate side views in PageScroller.
        // The rapid round trip starts cold. For forward reading, start timing
        // once page 5 appears, then measure the next ten pages before demand.
        let sequence: [Int]
        let interval: Int
        switch pattern {
        case .returnTrip:
            sequence = Array(5...14) + (5...13).reversed()
            interval = 130
        case .forward(let milliseconds):
            sequence = Array(5...15)
            interval = milliseconds
        }
        for (step, n) in sequence.enumerated() {
            for (key, task) in visible where abs(n - key) > 1 {
                task.cancel()
                visible[key] = nil
            }
            let artwork = pages[n - 1].image
            if pipeline.cachedPage(artwork, pixels: pixels, visible: true) != nil { hits.append(n) }
            if visible[n] == nil {
                visible[n] = Task(priority: .userInitiated) {
                    try await pipeline.picture(artwork, pixels: pixels, intent: .reader)
                }
            }
            warmup.update(book: book, visible: n...n, distance: distance, pixels: pixels, images: pipeline)
            if step == 0, case .forward = pattern { _ = try await visible[n]?.value }
            try await Task.sleep(for: .milliseconds(interval))
        }
        for task in visible.values { _ = try await task.value }
        let deadline = ContinuousClock.now.advanced(by: .seconds(10))
        while !warmup.idle && .now < deadline { try await Task.sleep(for: .milliseconds(10)) }
        let finished = warmup.idle
        warmup.stop()
        await pipeline.stop()
        let counts = await host.requests
        let repeats = counts.filter { $0.value > 1 }
        guard finished else { throw Failure.unfinished }
        switch pattern {
        case .returnTrip:
            print("合成快翻 \(delay) ms · 前后各 \(distance) 页 · 翻到时已解码 \(hits) · 重复请求 \(repeats)")
            guard hits.last == 5 else { throw Failure.missedReturn }
        case .forward:
            print("顺序阅读 \(delay) ms · 每 \(interval) ms 翻页 · 前后各 \(distance) 页 · 提前解码 \(hits.count)/10 · 原图 \(counts.count) 次")
            let window = (5 - distance)...(15 + distance)
            guard counts.keys.allSatisfy(window.contains),
                  distance != 0 || (hits.isEmpty && counts.count == 11) else { throw Failure.outsideWindow }
        }
        guard repeats.isEmpty else { throw Failure.duplicateRequest }
    }
}
