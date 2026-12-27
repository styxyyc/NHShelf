import SwiftUI

/// A line can fit any number of tags. A single, unusually long name can
/// wrap within its own link without displacing the next classification.
struct TagFlow: Layout {
    var spacing: CGFloat = 6
    var lineSpacing: CGFloat = 4

    private func layout(width: CGFloat?, subviews: Subviews) -> (CGSize, [CGRect]) {
        let bounded = width.flatMap { $0.isFinite ? max(0, $0) : nil }
        let limit = max(bounded ?? .infinity, 1)
        var x: CGFloat = 0, y: CGFloat = 0, bottom: CGFloat = 0, right: CGFloat = 0
        var frames = [CGRect]()
        for view in subviews {
            var size = view.sizeThatFits(.unspecified)
            if size.width > limit { size = view.sizeThatFits(.init(width: limit, height: nil)) }
            if x > 0 && x + size.width > limit {
                x = 0
                y = bottom + lineSpacing
            }
            let frame = CGRect(origin: CGPoint(x: x, y: y), size: size)
            frames.append(frame)
            bottom = max(bottom, frame.maxY)
            right = max(right, frame.maxX)
            x = frame.maxX + spacing
        }
        return (CGSize(width: bounded ?? right, height: bottom), frames)
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        layout(width: proposal.width, subviews: subviews).0
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let frames = layout(width: bounds.width, subviews: subviews).1
        for (view, frame) in zip(subviews, frames) {
            view.place(at: CGPoint(x: bounds.minX + frame.minX, y: bounds.minY + frame.minY),
                       anchor: .topLeading, proposal: ProposedViewSize(frame.size))
        }
    }
}

struct TagRows: View {
    @Environment(BookNavigation.self) private var navigation
    @Environment(\.dynamicTypeSize) private var typeSize
    @ScaledMetric(relativeTo: .subheadline) private var labelWidth: CGFloat = 38
    let card: Card
    var inline = false
    var detail = false
    var expandByDefault = false
    @State private var expanded = Set<String>()
    @State private var showOtherTags: Bool?
    @State private var stripPosition = ScrollPosition()

    var body: some View {
        if inline {
            ScrollView(.horizontal) {
                LazyHStack(spacing: 7) {
                    // One horizontal strip, with a new value and accessibility
                    // label in each visible slot. Recreating whole sections
                    // here interrupted a cover turn on wide layouts.
                    let items = card.tagSections.flatMap { section in
                        section.tags.map { (tag: $0, title: section.title) }
                    }
                    ForEach(items.indices, id: \.self) { i in
                        link(items[i].tag, category: items[i].title)
                    }
                }
            }
            .defaultScrollAnchor(.center, for: .alignment)
            .scrollPosition($stripPosition)
            // Keep the scroll view and its gesture recognizers alive. Reset
            // just the offset when the user moves to a different book.
            .onChange(of: card.id) {
                if stripPosition.isPositionedByUser { stripPosition.scrollTo(edge: .leading) }
            }
            .scrollBounceBehavior(.basedOnSize)
            .scrollIndicators(.hidden)
        } else if detail {
            detailSections
                .onChange(of: expandByDefault) { showOtherTags = nil }
                .onChange(of: card.id) { showOtherTags = nil }
        } else { sections(card.tagSections, translator: true) }
    }

    private var detailSections: some View {
        let all = card.tagSections
        let primary = all.filter { $0.id == "artist" || $0.id == "language" }
        let others = all.filter { $0.id != "artist" && $0.id != "language" }
        let count = others.reduce(0) { $0 + $1.tags.count }
        let scanlator = card.scanlator?.isEmpty == false
        let isExpanded = Binding(get: { showOtherTags ?? expandByDefault }, set: { showOtherTags = $0 })
        return VStack(alignment: .leading, spacing: 6) {
            ViewThatFits(in: .horizontal) {
                if !typeSize.isAccessibilitySize && primary.count == 2 && primary.allSatisfy({ $0.tags.count == 1 }) {
                    HStack(spacing: 20) {
                        ForEach(primary) { section in
                            HStack(spacing: 9) {
                                Text(section.title).font(.subheadline).foregroundStyle(.shelfCaption)
                                link(section.tags[0], category: section.title)
                            }
                        }
                    }
                    .fixedSize()
                }
                sections(primary, languageFallback: true)
            }
            if count > 0 || scanlator {
                DisclosureGroup(isExpanded: isExpanded) {
                    sections(others, translator: true).padding(.vertical, 6)
                } label: {
                    HStack(spacing: 8) {
                        Text(count == 0 ? "翻译信息" : "其他标签")
                        if count > 0 { Text(count, format: .number).foregroundStyle(.shelfCaption) }
                        Spacer(minLength: 0)
                    }
                    .font(.subheadline.weight(.medium))
                    .frame(minHeight: 44).contentShape(Rectangle())
                    .accessibilityIdentifier("detail-tags")
                }
                .tint(ShelfTint.muted)
            }
        }.frame(maxWidth: .infinity, alignment: .leading)
    }

    private func sections(_ groups: [TagSection], languageFallback: Bool = false, translator: Bool = false) -> some View {
        let vertical = typeSize.isAccessibilitySize
        let layout = vertical ? AnyLayout(VStackLayout(alignment: .leading, spacing: 4)) :
            AnyLayout(HStackLayout(alignment: .top, spacing: 9))
        return VStack(alignment: .leading, spacing: vertical ? 14 : (detail ? 7 : 4)) {
            ForEach(groups) { section in
                let showAll = detail || expanded.contains(section.id)
                let limit = 12
                layout {
                    Text(section.title).font(.subheadline).foregroundStyle(.shelfCaption)
                        .frame(width: vertical ? nil : labelWidth, alignment: .leading)
                        .padding(.top, vertical ? 0 : 7)
                        .accessibilityAddTraits(.isHeader)
                    TagFlow {
                        ForEach(section.tags.prefix(showAll ? section.tags.count : limit)) { tag in
                            link(tag, category: section.title)
                        }
                        if !detail && section.tags.count > limit {
                            Button {
                                if showAll { expanded.remove(section.id) } else { expanded.insert(section.id) }
                            } label: {
                                Text(showAll ? "收起" : "还有 \(section.tags.count - limit) 个")
                                    .font(.subheadline.weight(.medium)).padding(.horizontal, 6).frame(minHeight: 34)
                            }
                        }
                    }
                }
            }
            if languageFallback && card.languageTags.isEmpty {
                layout {
                    Text("语言").foregroundStyle(.shelfCaption)
                        .frame(width: vertical ? nil : labelWidth, alignment: .leading)
                    Text("未标注").foregroundStyle(.shelfCaption)
                }
                .font(.subheadline).padding(.vertical, 6)
            }
            if translator, let translator = card.scanlator, !translator.isEmpty {
                layout {
                    Text("翻译").foregroundStyle(.shelfCaption)
                        .frame(width: vertical ? nil : labelWidth, alignment: .leading)
                    Text(translator).textSelection(.enabled)
                }
                .font(.subheadline).padding(.vertical, 6)
            }
        }
    }

    private func link(_ tag: Tag, category: String) -> some View {
        let mark = card.languageMark(for: tag)
        let title = mark?.label ?? tag.localized
        let chip = HStack(spacing: 7) {
            if let region = mark?.region { LanguageFlag(region: region) }
            Text(title).font(detail ? .subheadline : .subheadline.weight(.medium))
                .multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
            if !detail, let count = tag.count, count > 0, !typeSize.isAccessibilitySize {
                Text(count.formatted(.number.notation(.compactName)))
                    .font(.caption.monospacedDigit()).foregroundStyle(.shelfCaption).fixedSize()
            }
        }
        .padding(.horizontal, detail ? 13 : 10).padding(.vertical, detail ? 8 : 5).frame(minHeight: 29)
        .background {
            if detail { Capsule().fill(.secondary.opacity(0.10)) }
            else { RoundedRectangle(cornerRadius: 7, style: .continuous).fill(.primary.opacity(0.055)) }
        }
        // Keep the visible chip compact. Give the link the reserved
        // height of the Explore strip, including the clear padding.
        .padding(.vertical, detail || inline ? 0 : 2)
        .frame(minWidth: inline ? 44 : nil, minHeight: inline ? 44 : nil)
        .contentShape(Rectangle())
        return Group {
            if inline, let detail = navigation.selected?.detail {
                // The tag strip and the adjacent detail can show the same
                // author. Keep Explore in place when either link is tapped.
                Button { detail.path = NavigationPath([Route.tag(tag)]) } label: { chip }
            } else {
                NavigationLink(value: Route.tag(tag)) { chip }
            }
        }
        .buttonStyle(.plain).accessibilityLabel("\(category)，\(title)")
        .accessibilityIdentifier(inline ? "explore-tag-\(tag.id)" : "detail-tag-\(tag.id)")
        .accessibilityHint("查看相关作品")
    }
}
