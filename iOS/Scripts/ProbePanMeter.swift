// Added only to a disposable simulator copy, never to the shipped target.
// Save the display-link intervals and gesture delivery in memory until idle.
#if targetEnvironment(simulator)
import QuartzCore

@MainActor private final class PanMeter: NSObject {
    static let shared = PanMeter()
    private var link: CADisplayLink?
    private var trace = [[Int]]()
    private var job: Task<Void,Never>?
    private var origin = CACurrentMediaTime()
    private var sequence = 0
    private func now() -> Int { Int(((CACurrentMediaTime()-origin)*1_000_000).rounded()) }

    @objc private func tick(_ frame: CADisplayLink) {
        trace.append([now(),sequence,0,Int(((frame.timestamp-origin)*1e6).rounded()),
                      Int(((frame.targetTimestamp-frame.timestamp)*1e6).rounded())])
    }
    func event(_ state: UIGestureRecognizer.State, x:CGFloat) {
        if state == .began {
            job?.cancel()
            sequence += 1
            if link == nil {
                let next = CADisplayLink(target:self,selector:#selector(tick(_:)))
                next.add(to:.main,forMode:.common)
                link = next
            }
        }
        guard link != nil else { return }
        trace.append([now(),sequence,state.rawValue,Int(x.rounded())])
    }
    func finish(_ delta:Int) {
        trace.append([now(),sequence,9,delta])
        job = Task { @MainActor in
            do { try await Task.sleep(for:.milliseconds(590)) } catch { return }
            link?.invalidate()
            link = nil
            let url = URL.cachesDirectory.appending(path:"NH-Pan-Trace.json")
            try? JSONEncoder().encode(trace).write(to:url,options:.atomic)
        }
    }
}
#endif
