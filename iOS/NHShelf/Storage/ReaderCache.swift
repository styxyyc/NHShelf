import CoreGraphics
import Foundation
import os

/// The main thread may ask for an already decoded page during a pan. A hit
/// never waits for the actor doing disk I/O. Only references move under the lock.
final class ReaderCache: Sendable {
    typealias Key = ImagePipeline.Request
    private struct Value {
        let image: CGImage
        let cost: Int
    }
    private struct State {
        var pages = [Key: Value]()
        var recency = [Key]()
        var viewed = [Key]()
        var wanted = [Key: Int]()
        var bytes = 0

        mutating func touch(_ key: Key, viewedNow: Bool) {
            recency.removeAll { $0 == key }
            recency.append(key)
            if viewedNow {
                viewed.removeAll { $0 == key }
                viewed.append(key)
                if viewed.count > 4 { viewed.removeFirst() }
            }
        }

        func priority(_ key: Key) -> Int {
            // Leave room for the very next page on memory-constrained devices.
            // Among equal priorities the oldest access loses first.
            let previous = viewed.last == key ? 80 : viewed.contains(key) ? 35 : 0
            return max(previous, wanted[key] ?? 0)
        }
    }

    private let state = OSAllocatedUnfairLock(initialState: State())
    private let byteLimit: Int
    private let countLimit: Int

    init(byteLimit: Int = min(168 * 1_048_576, max(72 * 1_048_576, Int(ProcessInfo.processInfo.physicalMemory / 40))),
         countLimit: Int = 12) {
        self.byteLimit = max(0, byteLimit)
        self.countLimit = max(1, countLimit)
    }

    func picture(_ key: Key, visible: Bool) -> CGImage? {
        state.withLock { data in
            guard let item = data.pages[key] else { return nil }
            if visible { data.touch(key, viewedNow: true) }
            return item.image
        }
    }

    func preview(of artwork: Artwork) -> CGImage? {
        state.withLock { data in
            let best = data.recency.filter { $0.artwork == artwork }.max { $0.pixels < $1.pixels }
            return best.flatMap { data.pages[$0]?.image }
        }
    }

    func prioritize(visible: [Key], neighbors: [Key]) {
        var ranks = [Key: Int]()
        for (i, key) in neighbors.enumerated() {
            ranks[key] = max(ranks[key] ?? 0, 60 - i * 7)
        }
        for key in visible { ranks[key] = 100 }
        state.withLock { [ranks] in $0.wanted = ranks }
    }

    func insert(_ image: CGImage, for key: Key, visible: Bool) {
        let cost = image.bytesPerRow * image.height
        guard cost <= byteLimit else { return }
        let removed = state.withLock { data -> [CGImage] in
            var released = [CGImage]()
            if let old = data.pages.updateValue(Value(image: image, cost: cost), forKey: key) {
                data.bytes -= old.cost
                released.append(old.image)
            }
            data.bytes += cost
            data.touch(key, viewedNow: visible)
            while data.bytes > byteLimit || data.pages.count > countLimit {
                // New speculative images cannot flush all of the pages just read.
                guard let victim = data.recency.min(by: { data.priority($0) < data.priority($1) }) else { break }
                data.recency.removeAll { $0 == victim }
                data.viewed.removeAll { $0 == victim }
                if let old = data.pages.removeValue(forKey: victim) {
                    data.bytes -= old.cost
                    released.append(old.image)
                }
            }
            return released
        }
        withExtendedLifetime(removed) {}
    }

    func clear() {
        let old = state.withLock { data in
            let old = data
            data = State()
            return old
        }
        withExtendedLifetime(old) {}
    }
}

/// One-based physical page numbers. A two-page spread gets the same number
/// of neighbors per side as a single page, even when displayed right to left.
struct ReadingWindow: Equatable, Sendable {
    let visible: ClosedRange<Int>
    let count: Int
    let distance: Int

    /// Visible pages use the foreground path. For the default two-page
    /// window, allow one extra slot only while an earlier page finishes
    /// outside it. A three-page window can keep three neighbors in flight.
    func freeSlots(active: some Sequence<Int>) -> Int {
        guard distance > 0 else { return 0 }
        let range = (visible.lowerBound - distance)...(visible.upperBound + distance)
        var occupied = 0
        var retained = false
        for page in active where !visible.contains(page) {
            occupied += 1
            if !range.contains(page) { retained = true }
        }
        let limit = distance >= 3 || (distance == 2 && retained) ? 3 : 2
        return max(0, limit - occupied)
    }

    func neighbors(forward: Bool) -> [Int] {
        guard count > 1 && distance > 0 else { return [] }
        var result = [Int]()
        for gap in 1...min(3, distance) {
            let before = visible.lowerBound - gap, after = visible.upperBound + gap
            for number in (forward ? [after, before] : [before, after]) where (1...count).contains(number) {
                result.append(number)
            }
        }
        return result
    }
}

/// Own the in-flight requests independently of the views. Diff the wanted pages
/// instead of canceling and resubmitting them every time the user moves a page.
@MainActor final class PageWarmup {
    private struct Operation {
        let id: UUID
        let task: Task<Void, Never>
    }

    private var active = [Int: Operation]()
    private var waiting = [Int]()
    private var window: ReadingWindow?
    private var book: Book?
    private var pixels = 0
    private var images: ImagePipeline?
    private var forward = true
    var idle: Bool { active.isEmpty && waiting.isEmpty }

    func update(book: Book, visible: ClosedRange<Int>, distance: Int, pixels: Int, images: ImagePipeline) {
        if self.book?.id != book.id || self.pixels != pixels || self.images !== images { stop() }
        let next = ReadingWindow(visible: visible, count: book.pages.count, distance: min(3, max(0, distance)))
        guard window != next else { return }
        if let prior = window, visible.lowerBound != prior.visible.lowerBound {
            forward = visible.lowerBound > prior.visible.lowerBound
        }
        window = next
        self.book = book
        self.images = images
        self.pixels = pixels
        let neighbors = next.neighbors(forward: forward)
        func request(_ n: Int) -> ImagePipeline.Request {
            let page = book.pages[n - 1]
            return ImagePipeline.Request(artwork: page.image, pixels: ReaderSizing.fittedPixels(for: page, limit: pixels))
        }
        images.prioritizePages(visible: visible.map(request), neighbors: neighbors.map(request))
        // Keep an already-started neighbor through a one-page reversal. A jump
        // across the book, or turning preloading off, immediately clears stale work.
        let extra = next.distance + 1
        let keep = (visible.lowerBound - extra)...(visible.upperBound + extra)
        for (number, op) in active where next.distance == 0 || !keep.contains(number) {
            op.task.cancel()
            active[number] = nil
        }
        waiting = neighbors.filter { active[$0] == nil }
        drain()
    }

    private func drain() {
        guard let book, let images, let window else { return }
        // As the user turns the page, a pending neighbor becomes foreground
        // work. Keep its request alive, but let the next neighbor start now.
        var slots = window.freeSlots(active: active.keys)
        while slots > 0, !waiting.isEmpty {
            let number = waiting.removeFirst()
            let page = book.pages[number - 1]
            let resolution = ReaderSizing.fittedPixels(for: page, limit: pixels)
            if images.cachedPage(page.image, pixels: resolution, visible: false) != nil { continue }
            let id = UUID()
            // These bitmaps will be onscreen within a swipe. Use normal
            // priority so system background throttling cannot stall them.
            // Visible tiles use userInitiated. Media ordering is explicit.
            let task = Task(priority: .medium) { [weak self] in
                // Current pages get first access to networking and decoding.
                try? await Task.sleep(for: .milliseconds(32))
                if !Task.isCancelled { _ = try? await images.picture(page.image, pixels: resolution, intent: .prefetch) }
                guard let self, active[number]?.id == id else { return }
                active[number] = nil
                drain()
            }
            active[number] = Operation(id: id, task: task)
            slots -= 1
        }
    }

    func stop() {
        for job in active.values { job.task.cancel() }
        active.removeAll()
        waiting.removeAll()
        window = nil
        images?.prioritizePages(visible: [], neighbors: [])
        images = nil
        book = nil
        forward = true
    }

    isolated deinit { stop() }
}
