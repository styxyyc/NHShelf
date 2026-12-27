import Foundation
#if os(iOS)
import CoreHaptics
#endif

extension ShelfStore {
    func feedback(_ event: FeedbackEvent) {
        #if os(iOS)
        let pulses = event.pulses(options: options)
        guard active, !pulses.isEmpty else { return }
        Task { await FeedbackEngine.shared.play(pulses) }
        #endif
    }
}

#if os(iOS)
/// One haptics-only engine, off the main actor. Unsupported devices simply
/// keep the visual feedback. A rapid scroll should not generate a buzz.
private actor FeedbackEngine {
    static let shared = FeedbackEngine()
    private let supported = CHHapticEngine.capabilitiesForHardware().supportsHaptics
    private var engine: CHHapticEngine?
    private var last = Date.distantPast

    func play(_ pulses: [FeedbackEvent.Pulse]) {
        guard supported, !pulses.isEmpty, Date().timeIntervalSince(last) > 0.09 else { return }
        last = Date()
        do {
            let playerEngine: CHHapticEngine
            if let engine { playerEngine = engine }
            else {
                playerEngine = try CHHapticEngine()
                playerEngine.playsHapticsOnly = true
                playerEngine.isAutoShutdownEnabled = true
                engine = playerEngine
            }
            try playerEngine.start()
            let events = pulses.map { pulse in
                CHHapticEvent(eventType: .hapticTransient, parameters: [
                    CHHapticEventParameter(parameterID: .hapticIntensity, value: pulse.intensity),
                    CHHapticEventParameter(parameterID: .hapticSharpness, value: pulse.sharpness)
                ], relativeTime: pulse.time)
            }
            let pattern = try CHHapticPattern(events: events, parameters: [])
            try playerEngine.makePlayer(with: pattern).start(atTime: CHHapticTimeImmediate)
        } catch { engine = nil }
    }
}
#endif
