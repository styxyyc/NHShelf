
// Added to the application only in a disposable test copy.
#if DEBUG && os(iOS)
@MainActor final class PreviewStats {
    static let shared = PreviewStats()
    var requests = [Int]()
    var completed = [Int]()
    var begin: CFTimeInterval?
    var firstMS: Double?

    func expand() {
        begin = CACurrentMediaTime()
    }

    func ready(page: Int) {
        completed.append(page)
        if let begin, firstMS == nil {
            firstMS = (CACurrentMediaTime() - begin) * 1000
        }
    }

    func report() -> String {
        let values = [
            "requests": requests.count,
            "distinct": Set(requests).count,
            "max": requests.max() ?? 0,
            "completed": completed.count,
            "ready": Set(completed).count,
            "readyMax": completed.max() ?? 0,
            "firstMS": Int((firstMS ?? -1).rounded())
        ]
        return String(decoding: try! JSONEncoder().encode(values), as: UTF8.self)
    }
}

struct PreviewReport: UIViewRepresentable {
    final class Status: UIView {
        override var accessibilityValue: String? {
            get { PreviewStats.shared.report() }
            set {}
        }
    }
    func makeUIView(context: Context) -> Status {
        let status = Status()
        status.isAccessibilityElement = true
        status.accessibilityIdentifier = "probe-previews"
        status.accessibilityLabel = "缩略图测量"
        status.isUserInteractionEnabled = false
        return status
    }
    func updateUIView(_ uiView: Status, context: Context) {}
}
#endif
