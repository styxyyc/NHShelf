// Test-only instrumentation appended to two temporary copies of NHShelfApp.swift.
// No deployment target or archive links this file.
#if DEBUG && os(iOS)
import Synchronization

@MainActor final class ProbeMeters: NSObject {
    static let shared = ProbeMeters()
    nonisolated static let requests = Mutex((network: 0, recognition: 0))

    private struct Image {
        weak var picture: UIImageView?
        let page: Int
    }
    private var images: [Image] = []
    private var link: CADisplayLink?
    private var scroll = false
    private var last = 0.0
    private var pressed = 0.0
    private var delays: [Double] = []
    private var lookups: [Double] = []
    private var words: [Double] = []
    private var turns: [Int] = []
    private var swipeStart: Double?
    private var turnDelays: [Int] = []
    private var first: Double?
    private var longest = 0.0
    private var firstShelf = 0.0
    private var launchStart = 0.0
    private var target = ""
    private var appeared = false
    private var firstCardMS = 0.0

    func tile(_ key: String) {
        if key == target { appeared = true }
    }

    func start() {
        guard link == nil else { return }
        launchStart = CACurrentMediaTime()
        target = ProcessInfo.processInfo.arguments.contains("-ProbeShelf") ? "site-1" : "sample-1"
        let meter = CADisplayLink(target: self, selector: #selector(tick))
        meter.add(to: .main, forMode: .common)
        link = meter
    }
    func register(_ view: UIImageView, page: Int) {
        images.append(Image(picture: view, page: page))
    }
    func reader() {
        pressed = CACurrentMediaTime()
        first = nil
        turns.removeAll()
    }
    func startTurn() {
        guard pressed > 0, first != nil else { return }
        swipeStart = CACurrentMediaTime()
    }
    func dragging(_ active: Bool) {
        scroll = active
    }
    func lookup(_ start: Double, typing: Bool) {
        let elapsed = (CACurrentMediaTime() - start) * 1000
        if firstShelf == 0 { firstShelf = elapsed }
        if typing { words.append(elapsed) }
        else { lookups.append(elapsed) }
    }
    @objc private func tick() {
        let now = CACurrentMediaTime()
        defer { last = now }
        if appeared, firstCardMS == 0 { firstCardMS = (now - launchStart) * 1000 }
        if last > 0, scroll { delays.append((now - last) * 1000) }
        if last > 0, pressed > 0 { longest = max(longest, (now - last) * 1000) }
        guard pressed > 0 else { return }
        images.removeAll { $0.picture == nil }
        for item in images {
            guard let picture = item.picture, let window = picture.window, !picture.isHidden,
                  let bitmap = picture.image?.cgImage, bitmap.width >= 240, picture.bounds.width > 50 else { continue }
            let frame = picture.convert(picture.bounds, to: window)
            guard frame.intersection(window.bounds).width > frame.width * 0.8,
                  frame.intersection(window.bounds).height > frame.height * 0.7 else { continue }
            if first == nil { first = (now - pressed) * 1000 }
            if turns.last != item.page {
                if let swipeStart {
                    turnDelays.append(Int(((now - swipeStart)*1000).rounded()))
                    self.swipeStart = nil
                }
                turns.append(item.page)
            }
            break
        }
    }
    func report() -> String {
        var r = rusage()
        getrusage(RUSAGE_SELF, &r)
        let counters = Self.requests.withLock { $0 }
        func rounded(_ n: Double) -> Double { (n * 10).rounded() / 10 }
        func quantile(_ data: [Double], _ p: Double) -> Double {
            guard !data.isEmpty else { return 0 }
            return rounded(data.sorted()[Int(Double(data.count-1) * p)])
        }
        let fields: [String: Any] = [
            "peakBytes": r.ru_maxrss, "network": counters.network, "ocrRequests": counters.recognition,
            "firstImageMS": rounded(first ?? 0), "visiblePages": turns, "turnMS": turnDelays,
            "maxReadingTickMS": rounded(longest), "scrollTicks": delays.count,
            "scrollP50MS": quantile(delays, 0.5), "scrollP95MS": quantile(delays, 0.95),
            "scrollMaxMS": quantile(delays, 1), "scrollOver50": delays.filter { $0 > 50 }.count,
            "firstCardMS": rounded(firstCardMS), "shelfFirstMS": rounded(firstShelf), "lookups": lookups.count,
            "lookupMedianMS": quantile(lookups, 0.5), "typedMedianMS": quantile(words, 0.5),
            "typedMaxMS": quantile(words, 1), "typedLookups": words.count
        ]
        return String(decoding: try! JSONSerialization.data(withJSONObject: fields, options: [.sortedKeys]), as: UTF8.self)
    }
}

struct ProbeReport: UIViewRepresentable {
    class Status: UIView {
        override var accessibilityValue: String? {
            get { ProbeMeters.shared.report() }
            set {}
        }
    }
    func makeUIView(context: Context) -> Status {
        let status = Status()
        status.isAccessibilityElement = true
        status.accessibilityIdentifier = "probe-meter"
        status.accessibilityLabel = "本机测量"
        status.isUserInteractionEnabled = false
        return status
    }
    func updateUIView(_ uiView: Status, context: Context) {}
}
#endif

