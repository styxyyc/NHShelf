import SwiftUI
#if os(iOS)
import CoreHaptics
#endif

struct ReadingPreferences: View {
    @Environment(ShelfStore.self) private var store
    @State private var defaults = false
    @State private var guide = false

    private var settings: Binding<ReaderSettings> {
        Binding(get: { store.library.settings }, set: {
            store.library.settings = $0
            store.persist()
        })
    }

    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                Button { defaults = true } label: {
                    HStack {
                        Text("默认阅读设置").foregroundStyle(.primary)
                        Spacer()
                        Text(store.library.settings.mode.rawValue).foregroundStyle(.secondary)
                        Image(systemName: "slider.horizontal.3")
                    }.frame(minHeight: 33).contentShape(Rectangle())
                }
                .buttonStyle(.plain).accessibilityIdentifier("reader-defaults")
                PreloadPicker(distance: settings.preloadDistance)
                Toggle("读完提示下一本", isOn: $store.options.showNextBook)
            } footer: {
                Text("默认设置包含翻页方向、双页、条漫、亮度、翻译与嵌字。单独设置过的作品会沿用自己的方案。下一本沿用进入阅读时的列表或目录顺序。")
            }
            Section {
                Toggle("工具栏左右滑动翻页", isOn: $store.options.toolbarSwipe)
                    .accessibilityIdentifier("toolbar-swipe")
                Toggle("下拉退出阅读", isOn: $store.options.pullToExit)
                    .accessibilityIdentifier("pull-exit")
                Toggle("双指轻点退出阅读", isOn: $store.options.twoFingerExit)
                    .accessibilityIdentifier("two-finger-exit")
            } header: {
                Text("操作")
            } footer: {
                Text("放大图片时暂停退出手势。条漫和长图需要先滚动到顶部，才能下拉退出。")
            }
            Section {
                Button { guide = true } label: { Label("重看阅读手势", systemImage: "hand.tap") }
                    .accessibilityIdentifier("show-reading-guide")
            }
        }
        .sheet(isPresented: $defaults) { ReaderPreferences(settings: settings) }
        .sheet(isPresented: $guide) { ReadingGuide() }
    }

}

struct PreloadPicker: View {
    @Binding var distance: Int
    var body: some View {
        Picker("前后预加载", selection: $distance) {
            Text("关闭").tag(0)
            ForEach(1...3, id: \.self) { value in Text("各 \(value) 页").tag(value) }
        }
        .accessibilityIdentifier("reader-prefetch")
    }
}

struct HapticPreferences: View {
    @Environment(ShelfStore.self) private var store
    private var supported: Bool {
        #if os(iOS)
        CHHapticEngine.capabilitiesForHardware().supportsHaptics
        #else
        false
        #endif
    }

    var body: some View {
        @Bindable var store = store
        Form {
            Section {
                Toggle("触感反馈", isOn: $store.options.haptics).accessibilityIdentifier("haptics-master")
                if store.options.haptics {
                    VStack(alignment: .leading, spacing: 6) {
                        LabeledContent("强度", value: store.options.hapticStrength.formatted(.percent))
                            .monospacedDigit()
                        Slider(value: $store.options.hapticStrength, in: AppOptions.hapticRange, step: 0.05) { changing in
                            if !changing, let event = FeedbackEvent.allCases.first(where: { !store.options.mutedFeedback.contains($0) }) {
                                store.feedback(event)
                            }
                        }.accessibilityValue(store.options.hapticStrength.formatted(.percent)).accessibilityLabel("触感强度").accessibilityIdentifier("haptic-strength")
                    }.padding(.vertical, 5)
                }
            } footer: {
                Text(supported ? "5% 至 200%。超过 100% 可增强较轻的触感，已达设备上限的振动不会再增强。系统菜单和开关由系统管理。" :
                     "当前设备不支持自定义触感。可以在这里查看和保存偏好。")
            }

            if store.options.haptics {
                Section {
                    ForEach(FeedbackEvent.allCases, id: \.self) { event in
                        Toggle(isOn: enabled(event)) {
                            PreferenceLabel(title: event.rawValue, symbol: event.symbol)
                        }.accessibilityIdentifier("haptic-" + event.rawValue)
                    }
                } header: {
                    Text("按操作设置")
                } footer: {
                    Text("打开某项时会试振一次。总开关关闭后，各项设置仍会保留。")
                }

                if supported {
                    Section {
                        Menu {
                            ForEach(FeedbackEvent.allCases, id: \.self) { event in
                                Button { store.feedback(event) } label: { Label(event.rawValue, systemImage: event.symbol) }
                                    .disabled(store.options.mutedFeedback.contains(event))
                            }
                        } label: { Label("试振", systemImage: "waveform") }
                    }
                }
            }

            Section {
                Toggle("显示操作提示", isOn: $store.options.actionHints)
                    .accessibilityIdentifier("action-hints")
            } header: {
                Text("视觉反馈")
            } footer: {
                Text("收藏、书签、待读和下载操作后短暂显示结果。关闭后仍会显示错误和必要的确认。")
            }
        }
    }

    private func enabled(_ event: FeedbackEvent) -> Binding<Bool> {
        Binding(get: { !store.options.mutedFeedback.contains(event) }, set: { newValue in
            if newValue {
                store.options.mutedFeedback.remove(event)
                store.feedback(event)
            } else { store.options.mutedFeedback.insert(event) }
        })
    }
}
