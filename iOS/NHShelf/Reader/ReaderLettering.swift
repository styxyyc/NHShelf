#if os(iOS)
import UIKit

private final class CaptionLabel: UILabel {
    var select: (() -> Void)?
    var peek: ((Bool) -> Void)?
    override func accessibilityActivate() -> Bool {
        guard let select else { return false }
        select()
        return true
    }
    @objc func tapped() { select?() }
    @objc func held(_ gesture: UILongPressGestureRecognizer) {
        switch gesture.state {
        case .began: peek?(true)
        case .ended, .cancelled, .failed: peek?(false)
        default: break
        }
    }
}

/// Only legible captions participate in hit testing. The original page owns
/// taps and long presses everywhere else, including empty layer margins.
@MainActor final class ReaderLettering: UIView {
    private var captions: [PageCaption] = []
    private var labels: [CaptionLabel] = []
    private(set) var placements: [PageCaption.Placement] = []
    var onLayout: (([PageCaption.Placement]) -> Void)?
    var onSelect: ((Int) -> Void)? {
        didSet {
            isUserInteractionEnabled = onSelect != nil
            accessibilityElementsHidden = onSelect == nil
        }
    }

    override func point(inside point: CGPoint, with event: UIEvent?) -> Bool {
        isUserInteractionEnabled && labels.contains { !$0.isHidden && $0.frame.contains(point) }
    }

    func peek(_ index: Int, active: Bool) {
        guard labels.indices.contains(index) else { return }
        labels[index].layer.opacity = active ? 0.02 : 1
    }
    private var lastSize = CGSize.zero

    override init(frame: CGRect) {
        super.init(frame: frame)
        isUserInteractionEnabled = false
        clipsToBounds = true
        isAccessibilityElement = false
        accessibilityElementsHidden = true
    }
    required init?(coder: NSCoder) { nil }

    func display(_ input: [PageCaption], fontSize: Double = 17) {
        let next = input.map { item in
            var value = item
            value.fontSize = item.fontSize ?? fontSize
            return value
        }
        guard next != captions else { return }
        captions = next
        placements = next.map(\.initialPlacement)
        for label in labels { label.removeFromSuperview() }
        labels = next.enumerated().map { index,item in
            let label = CaptionLabel()
            label.isAccessibilityElement = true
            label.accessibilityIdentifier = "caption-\(index)"
            label.accessibilityLabel = item.translation
            label.accessibilityHint = "查看原文和译文，按住查看原图"
            label.accessibilityTraits = .button
            label.select = { [weak self] in self?.onSelect?(index) }
            label.peek = { [weak self] in self?.peek(index, active: $0) }
            let press = UILongPressGestureRecognizer(target: label, action: #selector(CaptionLabel.held(_:)))
            press.minimumPressDuration = 0.28
            let tap = UITapGestureRecognizer(target: label, action: #selector(CaptionLabel.tapped))
            tap.require(toFail: press)
            label.addGestureRecognizer(press)
            label.addGestureRecognizer(tap)
            label.text = item.translation
            label.numberOfLines = 0
            label.textAlignment = .center
            label.lineBreakMode = .byCharWrapping
            label.textColor = item.original.dark ? .white : .black
            // Translucency leaves the original glyphs visible through the new
            // type, especially when zooming into a high-contrast balloon.
            label.backgroundColor = item.original.dark ? UIColor(white: 0.08, alpha: 1) : .white
            // The fill is solid, but the rounded corners are transparent.
            // Never composite opaque backing pixels into those edges.
            label.isOpaque = false
            label.clipsToBounds = true
            label.isUserInteractionEnabled = true
            addSubview(label)
            return label
        }
        lastSize = .zero
        setNeedsLayout()
    }

    static func imageRect(size: CGSize, in bounds: CGRect) -> CGRect {
        guard size.width > 0, size.height > 0, !bounds.isEmpty else { return .zero }
        let factor = min(bounds.width / size.width, bounds.height / size.height)
        let w = size.width * factor, h = size.height * factor
        return CGRect(x: bounds.midX - w / 2, y: bounds.midY - h / 2, width: w, height: h)
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        guard lastSize != bounds.size, !bounds.isEmpty, !captions.isEmpty else { return }
        lastSize = bounds.size
        placements = captions.map(\.initialPlacement)
        defer { onLayout?(placements) }
        let original = captions.map { $0.original.frame(in: bounds) }
        var occupied = original
        for (index, label) in labels.enumerated() {
            let box = original[index]
            label.isHidden = true
            label.frame = .zero
            let caption = captions[index]
            guard caption.initialPlacement == .unmeasured else { continue }
            placements[index] = .tight
            guard !box.isEmpty else { continue }
            guard box.width * box.height <= bounds.width * bounds.height * 0.16 else {
                placements[index] = .oversized
                continue
            }
            let container = caption.original.enclosure.map { region in
                TextBlock(text: "", box: region).frame(in: bounds)
            } ?? bounds
            // Add breathing room to a short speech balloon without covering
            // neighboring text. Vertical Japanese usually needs more width.
            let margin = max(1.5, min(4, min(box.height, box.width) * 0.12))
            let wide = captions[index].original.vertical ? min(box.height * 0.16, bounds.width * 0.045) : margin
            let tall = captions[index].translation.count > captions[index].original.text.count
                ? min(bounds.width * 0.02, box.height * 0.35) : margin
            var frame = CGRect.zero
            for fraction: CGFloat in [1, 0.5, 0.2, 0] {
                // Check the final rounded frame against the other balloons.
                // A fractional label width can leave a hairline after zooming.
                let candidate = box.insetBy(dx: -max(wide, margin) * fraction, dy: -max(tall, margin) * fraction)
                    .integral.intersection(container)
                guard candidate.contains(box) else { continue }
                placements[index] = .overlap
                if !occupied.indices.contains(where: { $0 != index && candidate.intersects(occupied[$0]) }) {
                    frame = candidate
                    break
                }
            }
            guard !frame.isEmpty else { continue }
            placements[index] = .tight
            label.frame = frame
            label.layer.cornerRadius = min(margin, frame.height * 0.14)
            // Fit all lines inside the original text area, never truncate an
            // ending or change the page size to fit a longer translation.
            var lo: CGFloat = 11, hi = min(CGFloat(caption.fontSize ?? 17), frame.height * 0.84)
            let width = max(1, frame.width - 2)
            label.font = .systemFont(ofSize: lo, weight: .medium)
            let minimum = label.sizeThatFits(CGSize(width: width, height: .greatestFiniteMagnitude))
            guard hi >= lo, width >= lo, minimum.width <= frame.width, minimum.height <= frame.height - 1 else { continue }
            placements[index] = .placed
            label.isHidden = false
            occupied[index] = frame
            for _ in 0..<6 {
                let size = (lo + hi) * 0.5
                label.font = .systemFont(ofSize: size, weight: .medium)
                let fit = label.sizeThatFits(CGSize(width: width, height: .greatestFiniteMagnitude))
                if fit.width <= frame.width, fit.height <= frame.height - 1 { lo = size }
                else { hi = size }
            }
            label.font = .systemFont(ofSize: lo, weight: .medium)
        }
    }
}
#endif
