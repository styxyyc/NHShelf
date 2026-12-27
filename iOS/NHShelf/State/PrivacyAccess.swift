import Foundation
import Observation
import LocalAuthentication
#if os(iOS)
import UIKit
import SwiftUI
#endif

enum LockDelay: Int, CaseIterable {
    case immediate = 0, minute = 60, five = 300, fifteen = 900
    var title: String { self == .immediate ? "立即" : "\(rawValue/60) 分钟" }
}

@MainActor @Observable final class PrivacyAccess {
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let authenticate: @MainActor (String) async -> Bool
    @ObservationIgnored private let renderShield: Bool
    @ObservationIgnored private var leftAt: Date?
    @ObservationIgnored private var pendingAutomatic = false
    @ObservationIgnored private var generation = 0
    private(set) var active = false
    private(set) var enabled: Bool
    private(set) var locked: Bool
    private(set) var evaluating = false
    var problem: String?
    var delay: LockDelay { didSet { defaults.set(delay.rawValue,forKey: "device.lockAfter") } }
    var cover: Bool { didSet { defaults.set(cover,forKey: "device.coverSwitcher"); refresh() } }
    var privacy = false { didSet { refresh() } }
    var switching = false { didSet { refresh() } }
    var obscured: Bool { switching || locked || (!active && (enabled || cover || privacy)) }
    var allowsContent: Bool { active && !locked && !switching }
    #if os(iOS)
    @ObservationIgnored private var shield: UIWindow?
    #endif

    init(defaults: UserDefaults, authenticate: (@MainActor (String) async -> Bool)? = nil) {
        self.defaults = defaults
        renderShield = authenticate == nil
        let enabled = defaults.bool(forKey: "device.lockEnabled")
        self.enabled = enabled
        locked = enabled
        pendingAutomatic = enabled
        cover = defaults.object(forKey: "device.coverSwitcher") as? Bool ?? true
        delay = LockDelay(rawValue: defaults.integer(forKey: "device.lockAfter")) ?? .immediate
        self.authenticate = authenticate ?? { reason in await Self.systemAuthentication(reason) }
    }

    @concurrent private static func systemAuthentication(_ reason: String) async -> Bool {
        let context = LAContext()
        defer { context.invalidate() }
        var error: NSError?
        guard context.canEvaluatePolicy(.deviceOwnerAuthentication, error: &error) else { return false }
        return (try? await context.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason)) == true
    }

    func setEnabled(_ value: Bool) async {
        guard allowsContent, !evaluating, value != enabled else { return }
        evaluating = true
        let id = generation
        problem = nil
        let success = await authenticate(value ? "验证身份后开启 NHshelf 应用锁" : "验证身份后关闭 NHshelf 应用锁")
        evaluating = false
        guard id == generation && !locked else { return }
        if success {
            enabled = value
            defaults.set(value,forKey: "device.lockEnabled")
            refresh()
        } else { problem = "未完成身份验证。请确认已设置设备密码，再重试。" }
    }

    /// Cover before the system takes a snapshot. A permission or biometric
    /// dialog also deactivates a scene but does not start a new timeout.
    func deactivate() {
        active = false
        refresh()
    }

    func background(at date: Date = .now) {
        active = false
        if leftAt == nil { leftAt = date; generation &+= 1 }
        refresh()
    }

    func activate(at date: Date = .now) async {
        if let leftAt {
            let duration = date.timeIntervalSince(leftAt)
            if enabled && (duration < 0 || duration >= TimeInterval(delay.rawValue)) {
                if !locked { pendingAutomatic = true }
                locked = true
            }
            self.leftAt = nil
        }
        active = true
        refresh()
        if pendingAutomatic && locked && !evaluating {
            pendingAutomatic = false
            await unlock()
        }
    }

    func unlock() async {
        guard active,locked,enabled,!evaluating,!switching else { return }
        evaluating = true
        problem = nil
        let id = generation
        pendingAutomatic = false
        let success = await authenticate("解锁 NHshelf 以继续访问书库")
        evaluating = false
        guard generation == id && leftAt == nil else { return }
        if success { locked = false }
        else { problem = "验证已取消或暂不可用。可重试或使用系统提供的设备密码。" }
        refresh()
    }

    func lockNow() {
        guard enabled && !locked else { return }
        locked = true
        pendingAutomatic = false
        refresh()
    }

    private func refresh() {
        #if os(iOS)
        guard renderShield else { return }
        // The app supports one window scene. A separately hosted surface also
        // covers presented sheets, the reader, file pickers and popovers.
        guard obscured else {
            shield?.isHidden = true
            shield?.rootViewController = nil
            shield = nil
            return
        }
        guard shield == nil, let scene = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first
        else { return }
        let window = UIWindow(windowScene: scene)
        window.backgroundColor = .systemBackground
        let view = UIHostingController(rootView: PrivacyCurtain(access: self))
        view.view.accessibilityViewIsModal = true
        window.rootViewController = view
        window.windowLevel = .alert + 1
        shield = window
        window.isHidden = false
        view.view.layoutIfNeeded()
        #endif
    }
}

#if os(iOS)
struct PrivacyCurtain: View {
    let access: PrivacyAccess
    @ScaledMetric(relativeTo: .body) private var column: CGFloat = 355

    private var notice: some View {
        VStack(spacing: 14) {
            Image(systemName: "lock.fill")
                .font(.system(size: 44)).foregroundStyle(Color.shelfRed)
                .accessibilityHidden(true)
            Text("NHshelf 已锁定").font(.title2.bold())
                .accessibilityIdentifier("lock-title")
            if let issue = access.problem {
                Text(issue).font(.subheadline).foregroundStyle(.shelfCaption)
                    .accessibilityIdentifier("lock-issue")
            }
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    private var unlock: some View {
        Button { Task { await access.unlock() } } label: {
            let title = access.evaluating ? "正在验证" : "解锁书库"
            ViewThatFits(in: .horizontal) {
                Label(title,systemImage: "lock.open").fixedSize()
                Text(title).fixedSize(horizontal: false, vertical: true)
            }
            .frame(minHeight: 35).padding(.horizontal, 12)
        }
        .primaryShelfButton().disabled(access.evaluating).accessibilityIdentifier("unlock-library")
    }

    var body: some View {
        ZStack {
            Color(uiColor: .systemBackground).ignoresSafeArea()
            if access.active && access.locked {
                // The authentication prompt can leave several lines of text.
                // Keep the retry action available even in a short iPad window.
                ViewThatFits(in: .vertical) {
                    VStack(spacing: 16) { notice; unlock }
                        .fixedSize(horizontal: false, vertical: true)
                    VStack(spacing: 12) {
                        ScrollView { notice.frame(maxWidth: .infinity) }
                            .scrollBounceBehavior(.basedOnSize)
                        unlock
                    }
                }
                .frame(maxWidth: min(820, column))
                .padding(.horizontal, 20).padding(.vertical, 12)
                .multilineTextAlignment(.center)
            } else {
                Label("NHshelf",systemImage: "books.vertical.fill").font(.title2.bold()).foregroundStyle(.shelfCaption)
            }
        }
    }
}
#endif

/// Read synchronously when a request starts and when its result arrives.
/// A session boundary invalidates late writes even after the mode ends.
final class CachePrivacy: @unchecked Sendable {
    private let lock = NSLock()
    private var generation = 0
    private var blocked = false
    func set(_ value: Bool) {
        lock.withLock {
            guard blocked != value else { return }
            blocked = value
            generation &+= 1
        }
    }
    var ticket: Int? { lock.withLock { blocked ? nil : generation } }
    func permits(_ ticket: Int?) -> Bool { lock.withLock { !blocked && generation == ticket } }
}
