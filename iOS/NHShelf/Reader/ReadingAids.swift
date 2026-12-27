import SwiftUI

struct ReadingGuide: View {
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        NavigationStack {
            List {
                Section {
                    guided("hand.tap", "轻点中央", "收起或显示工具栏。两边可以翻页，起读方向和轻点范围可在阅读设置中调整。")
                    guided("arrow.up.left.and.arrow.down.right", "双击或捏合", "放大细节，再双击恢复。开启分镜后，双击格子放大，点两侧逐格读。")
                    guided("slider.horizontal.below.rectangle", "拖动进度或轻点页码", "跳看后可返回原位。翻到下一页或点「从此页继续」再更新进度。")
                    guided("hand.point.up.left", "长按书页", "操作所按的单页。也可以用工具栏的更多菜单提取文字、保存或分享原图。")
                }
                Section {
                    guided("translate", "查看译文", "开启翻译后，点嵌字校正原文，按住对照原图。未嵌入的文字可以在对照里查看。")
                    guided("keyboard", "使用键盘", "方向键翻页，空格向前，B 切换书签，Esc 或 ⌘W 离开阅读。")
                }
            }
            .navigationTitle("阅读手势").compactTitle()
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("知道了") { dismiss() } } }
        }.presentationDetents([.medium,.large])
    }

    private func guided(_ icon: String, _ title: String, _ detail: String) -> some View {
        Label {
            VStack(alignment: .leading, spacing: 5) {
                Text(title).font(.headline)
                Text(detail).font(.subheadline).foregroundStyle(.secondary)
            }
        } icon: { Image(systemName: icon).foregroundStyle(Color.accentColor) }.padding(.vertical, 5)
    }
}

struct ReadingBreaks: ViewModifier {
    let minutes: Int
    let active: Bool
    @Binding var showing: Bool
    let leave: () -> Void
    @State private var clock = BreakClock()
    private struct Trigger: Hashable {
        let minutes: Int
        let active: Bool
    }
    func body(content: Content) -> some View {
        content
            .onChange(of: minutes) { _, _ in clock.restart() }
            .onChange(of: active, initial: true) { _, running in clock.set(active: running && minutes > 0) }
            .task(id: Trigger(minutes: minutes, active: active)) {
                guard active && minutes > 0 else { clock.set(active: false); return }
                clock.set(active: true)
                let remaining = clock.remaining(minutes: minutes)
                do { try await Task.sleep(for: .seconds(remaining)) } catch { return }
                guard !Task.isCancelled && active else { return }
                clock.restart()
                showing = true
            }
            .alert("休息一下吧", isPresented: $showing) {
                Button("继续阅读", role: .cancel) {}
                Button("退出阅读") { leave() }
            } message: { Text("本次已阅读 \(minutes) 分钟。可以暂时放下书，稍后从这里继续。") }
    }
}

struct PageDisplayPreferences: View {
    @Binding var settings: ReaderSettings
    var body: some View {
        Form {
            Section {
                Toggle("裁去外围白边或黑边", isOn: $settings.display.trim).accessibilityIdentifier("reader-trim")
                Toggle("按分镜阅读", isOn: $settings.display.panels).accessibilityIdentifier("reader-panels")
            } header: { Text("页面范围") } footer: {
                Text("只裁掉连续的空边。双击识别到的格子放大，轻点两侧或用方向键逐格读，再双击恢复。分格不清时保留原有缩放。")
            }
            Section {
                Picker("黑白书页", selection: $settings.display.mono) {
                    ForEach(PageEffect.allCases, id: \.self) { effect in Text(effect.rawValue).tag(effect) }
                }.accessibilityIdentifier("reader-mono")
                Picker("彩色书页", selection: $settings.display.color) {
                    ForEach(PageEffect.allCases.filter { $0 != .negative }, id: \.self) { effect in Text(effect.rawValue).tag(effect) }
                }
                Toggle("降低亮白背景亮度", isOn: $settings.display.dimWhite).accessibilityIdentifier("reader-white")
            } header: { Text("夜间显示") } footer: {
                Text("跟随系统时，深色外观下黑白书页反转，彩页使用暖纸。翻译、保存和导出始终使用原图。")
            }
            Section {
                Picker("休息提醒", selection: $settings.breakMinutes) {
                    Text("关闭").tag(0)
                    ForEach([5,10,15,20,30,45,60,90,120], id: \.self) { Text("\($0) 分钟").tag($0) }
                }.accessibilityIdentifier("reader-break")
            } footer: { Text("只累计本次前台阅读时间，试读、临时跳看、打开设置和锁屏时暂停。") }
        }.navigationTitle("画面与阅读辅助").compactTitle()
    }
}
