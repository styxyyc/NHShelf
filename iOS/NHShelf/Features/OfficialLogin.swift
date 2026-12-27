#if os(iOS)
import SwiftUI
import WebKit

/// Keep website login, CAPTCHA and key issuance inside an ephemeral browser.
/// Import only a newly issued key or an explicit selection on the settings page.
@MainActor @Observable
final class OfficialLoginSession: NSObject, WKNavigationDelegate {
    static let settings = URL(string: "https://nhentai.net/user/settings#apikeys")!
    let browser: WKWebView
    var loading = false
    var message: String?

    override init() {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        browser = WKWebView(frame: .zero, configuration: config)
        super.init()
        browser.navigationDelegate = self
        browser.allowsBackForwardNavigationGestures = true
    }

    static func official(_ url: URL) -> Bool {
        url.scheme == "https" && url.host?.lowercased() == ServicePolicy.domain &&
            url.user == nil && url.password == nil && (url.port == nil || url.port == 443)
    }

    static func canImport(_ url: URL?) -> Bool {
        guard let url, official(url) else { return false }
        return url.path == "/user/settings" || url.path == "/user/settings/"
    }

    func showSettings() {
        message = nil
        browser.load(URLRequest(url: Self.settings))
    }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction) async -> WKNavigationActionPolicy {
        guard let frame = action.targetFrame, let url = action.request.url else { return .cancel }
        if !frame.isMainFrame { return .allow }
        if Self.official(url) { return .allow }
        message = "仅允许在此窗口访问 nhentai.net。"
        return .cancel
    }

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        loading = true
        message = nil
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) { loading = false }

    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
        loading = false
        if (error as? URLError)?.code != .cancelled { message = "网页加载失败，请重试或手动连接。" }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        webView.stopLoading()
        self.webView(webView, didFail: navigation, withError: error)
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        loading = false
        message = "网页已关闭，请重新打开密钥设置。"
    }

    // Only the visible, one-time result on the official settings page.
    // Never inspect session storage, requests, passwords or the clipboard.
    func issuedKey() async -> String? {
        guard !browser.isLoading, Self.canImport(browser.url) else { return nil }
        let script = #"""
        (() => {
          if (location.origin !== 'https://nhentai.net' ||
              !['/user/settings', '/user/settings/'].includes(location.pathname)) return '';
          const keys = new Set();
          for (const el of document.querySelectorAll(
            'code,pre,kbd,output,input[readonly][type=text],input[readonly]:not([type]),textarea[readonly],.api-key,.api-key-value,[data-api-key],.font-mono,.monospace')) {
            if (!el.checkVisibility({opacityProperty:true,visibilityProperty:true}) ||
                el.closest('[hidden],[aria-hidden=true],[contenteditable]')) continue;
            const field = el.matches('input,textarea');
            if (field && (!el.readOnly || (el.matches('input') && el.type !== 'text'))) continue;
            const value = (field ? el.value : el.innerText).trim();
            if (!/^[A-Za-z0-9_+/=.~-]{20,512}$/.test(value) || value.includes('...')) continue;
            const box = el.closest('dialog,[role=dialog],[role=alert],.modal-content,.alert,section') ||
                        el.parentElement?.parentElement;
            if (!box || box === document.body || box === document.documentElement) continue;
            const label = box.innerText.replace(/(?:create|generate|add) (?:a )?new api key/ig, '');
            if (!/api[ _-]*key/i.test(label) ||
                !/(here is your (?:new )?api key|new (?:api )?key|(?:key|api key) (?:has been |was )?(?:created|generated)|only (?:be )?(?:shown|displayed|visible|see|once)|only time|won't be (?:shown|able)|(?:新建|新生成|已创建|仅显示一次|只显示一次))/i.test(label)) continue;
            keys.add(value);
          }
          return keys.size === 1 ? [...keys][0] : '';
        })()
        """#
        guard let value = try? await browser.evaluateJavaScript(script, in: nil, contentWorld: .defaultClient) as? String,
              !browser.isLoading, Self.canImport(browser.url), Self.validSelection(value) else { return nil }
        return value
    }

    func selectedKey() async -> String? {
        guard !browser.isLoading, Self.canImport(browser.url) else {
            message = "请先登录，再打开密钥设置。"
            return nil
        }
        let script = """
        (() => {
          if (location.origin !== 'https://nhentai.net' ||
              !['/user/settings', '/user/settings/'].includes(location.pathname)) return '';
          const selection = window.getSelection();
          if (!selection || selection.isCollapsed || selection.rangeCount !== 1) return '';
          const node = selection.getRangeAt(0).commonAncestorContainer;
          const element = node.nodeType === 1 ? node : node.parentElement;
          if (!element || element.closest('input,textarea,[contenteditable]')) return '';
          return selection.toString().trim().slice(0, 513);
        })()
        """
        guard let value = try? await browser.evaluateJavaScript(script, in: nil, contentWorld: .defaultClient) as? String,
              Self.canImport(browser.url), !browser.isLoading, Self.validSelection(value) else {
            message = "未检测到新密钥。可选中完整的 API Key 后重试。"
            return nil
        }
        return value
    }

    static func validSelection(_ value: String) -> Bool {
        (16...512).contains(value.utf8.count) && !value.contains("://") &&
            value.utf8.allSatisfy { (33...126).contains($0) }
    }
}

private struct LoginBrowser: UIViewRepresentable {
    let session: OfficialLoginSession
    let fixture: Bool

    func makeUIView(context: Context) -> WKWebView {
        #if DEBUG
        if fixture { return session.browser }
        #endif
        session.showSettings()
        return session.browser
    }

    func updateUIView(_ uiView: WKWebView, context: Context) {}
    static func dismantleUIView(_ uiView: WKWebView, coordinator: ()) {
        uiView.navigationDelegate = nil
        uiView.stopLoading()
    }
}

struct OfficialLogin: View {
    @Environment(Accounts.self) private var accounts
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var phase
    @State private var session = OfficialLoginSession()
    @State private var connecting = false
    @State private var attempted = false

    var body: some View {
        NavigationStack {
            LoginBrowser(session: session, fixture: accounts.testing)
                .privacySensitive()
                .overlay { if phase != .active { Color(uiColor: .systemBackground) } }
                .overlay(alignment: .top) { if session.loading { ProgressView().padding() } }
                .safeAreaInset(edge: .bottom, spacing: 0) {
                    VStack(spacing: 8) {
                        if let message = session.message ?? accounts.problem {
                            Text(message).font(.footnote).foregroundStyle(.red)
                                .accessibilityIdentifier("login-feedback")
                        } else {
                            Text("在官网创建 API Key 后，应用会自动识别、验证并保存。")
                                .font(.footnote).foregroundStyle(.secondary)
                        }
                        Button {
                            connecting = true
                            session.message = nil
                            accounts.problem = nil
                            Task {
                                defer { connecting = false }
                                guard let key = await session.selectedKey(), !accounts.testing else { return }
                                attempted = true
                                await accounts.connect(key)
                            }
                        } label: {
                            if connecting { ProgressView().frame(maxWidth: .infinity) }
                            else { Text("手动连接所选密钥").frame(maxWidth: .infinity) }
                        }
                        .buttonStyle(.borderedProminent).tint(ShelfTint.prominent)
                        .disabled(connecting || session.loading)
                        .accessibilityIdentifier("connect-selected-key")
                    }
                    .padding(.horizontal).padding(.vertical, 10).background(.regularMaterial)
                }
                .navigationTitle("nhentai.net").compactTitle()
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button("关闭") { dismiss() }.disabled(connecting)
                            .accessibilityIdentifier("close-web-login")
                    }
                    ToolbarItem {
                        Button("密钥设置") { session.showSettings() }.disabled(connecting || accounts.testing)
                    }
                }
        }
        .interactiveDismissDisabled(connecting)
        .task(id: phase) {
            guard phase == .active, !accounts.testing else { return }
            while !Task.isCancelled && !attempted {
                do { try await Task.sleep(for: .milliseconds(600)) } catch { return }
                guard !connecting, !session.loading, !accounts.switching,
                      let key = await session.issuedKey(), !Task.isCancelled,
                      !connecting, !attempted, !accounts.switching else { continue }
                attempted = true
                connecting = true
                session.message = nil
                // Keep the account transition independent of the browser's view lifetime.
                Task {
                    defer { connecting = false }
                    await accounts.connect(key)
                }
            }
        }
    }
}
#endif
