#if os(iOS)
import SwiftUI
import UIKit

/// A single continuous zoom surface. Only the viewport and a short buffer are
/// backed by image views. An offset index avoids scanning the book on scroll.
@MainActor
final class StripScroller: ZoomSurface {
    private let warmup = PageWarmup()
    private var model: StripSurface?
    private var plan = StripPlan(pages: [])
    private var anchor: StripAnchor?
    private var tiles = [Int: ReaderTile]()
    private var measured = CGSize.zero
    private var shown = 0
    private var adjusting = false
    private var target: Int?
    private var notification = 0
    private var restoreOffset: Double?

    func configure(_ next: StripSurface) {
        if model?.preloadDistance != next.preloadDistance { setNeedsLayout() }
        if model?.book.id != next.book.id {
            discard()
            measured = .zero
            shown = 0
            anchor = nil
            restoreOffset = next.initialFraction
            plan = StripPlan(pages: next.book.pages)
        } else if model?.pixels != next.pixels {
            discard()
            setNeedsLayout()
        }
        model = next
        configureDisplay(next.display, dark: next.dark, order: next.order, route: next.route)
        tap = next.tap
        exit = next.exit
        for tile in tiles.values {
            tile.actions = next.actions
            tile.displayed = next.displayed
            tile.setTranslation(next.translation)
        }
        if shown != next.current {
            restoreOffset = next.initialFraction
            target = next.current
            shown = next.current
            notification += 1
        }
        if target != nil || measured != bounds.size { setNeedsLayout() }
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        guard model != nil, bounds.width > 0, bounds.height > 0, !adjusting else { return }
        adjusting = true
        defer { adjusting = false }
        if measured != bounds.size {
            measured = bounds.size
            clearPanel()
            setZoomScale(1, animated: false)
            let height = plan.y(plan.count, width: bounds.width)
            canvas.frame = CGRect(x: 0, y: 0, width: bounds.width, height: height)
            contentSize = canvas.bounds.size
            if target == nil, let anchor {
                let y = anchor.top(viewport: bounds.height, width: bounds.width, total: height)
                setContentOffset(CGPoint(x: 0, y: y), animated: false)
            }
        }
        if let page = target, page > 0 && page <= plan.count {
            target = nil
            clearPanel()
            setZoomScale(1, animated: false)
            let y = plan.restoredTop(page: page, fraction: restoreOffset, width: bounds.width, viewport: bounds.height)
            restoreOffset = nil
            setContentOffset(CGPoint(x: 0, y: y), animated: false)
            remember(convert(bounds, to: canvas))
        }
        populate()
    }

    private func remember(_ rect: CGRect) {
        anchor = StripAnchor(top: rect.minY, viewport: rect.height, width: canvas.bounds.width, total: canvas.bounds.height)
    }

    private func index(at position: CGFloat) -> Int {
        plan.index(at: position, width: canvas.bounds.width)
    }

    private func populate() {
        guard let model, plan.count > 0 else { return }
        let rect = convert(bounds, to: canvas)
        let start = index(at: rect.minY)
        let end = min(start + 18, max(start, index(at: rect.maxY.nextDown)))
        for (number, tile) in tiles where number < start || number > end {
            tile.stop()
            tile.removeFromSuperview()
            tiles[number] = nil
        }
        for index in start...end {
            let tile: ReaderTile
            if let existing = tiles[index] { tile = existing }
            else {
                tile = ReaderTile(page: model.book.pages[index], images: model.images, pixels: model.pixels)
                tile.actions = model.actions
                tile.displayed = model.displayed
                tile.setTranslation(model.translation)
                tile.setDisplay(model.display, dark: model.dark)
                tiles[index] = tile
                canvas.addSubview(tile)
            }
            let y = plan.y(index, width: bounds.width)
            tile.frame = CGRect(x: 0, y: y, width: bounds.width, height: plan.y(index + 1, width: bounds.width) - y)
            tile.setVisibleScale(zoomScale)
        }
        warmup.update(book: model.book, visible: (start + 1)...(end + 1), distance: model.preloadDistance,
                      pixels: model.pixels, images: model.images)
    }

    override func scrollViewDidScroll(_ scrollView: UIScrollView) {
        guard !adjusting, measured == bounds.size, target == nil, plan.count > 0, let model else { return }
        populate()
        guard !zoomed && !isZooming && !hasPanel else { return }
        let rect = convert(bounds, to: canvas)
        remember(rect)
        let last = rect.maxY >= canvas.bounds.height - 1 && rect.minY > 0
        let page = last ? model.book.pages.count : index(at: rect.minY + rect.height * StripAnchor.focus) + 1
        let fraction = plan.fraction(page: page, top: rect.minY, width: canvas.bounds.width, viewport: rect.height)
        if isDragging || isDecelerating {
            model.offsetChanged?(page, last ? 1 : fraction)
        }
        guard page != shown else { return }
        shown = page
        notification += 1
        let revision = notification
        // Defer the binding update until UIKit has finished its current layout pass.
        Task { @MainActor [weak self] in
            guard self?.notification == revision else { return }
            model.current = page
        }
    }

    func scrollViewDidEndDragging(_ scrollView: UIScrollView, willDecelerate decelerate: Bool) {
        if let model, shown == plan.count, contentOffset.y > max(0, contentSize.height - bounds.height) + 42 {
            model.pastEnd?()
        }
    }

    func discard() {
        warmup.stop()
        notification += 1
        for tile in tiles.values { tile.stop(); tile.removeFromSuperview() }
        tiles.removeAll()
    }
}

struct StripSurface: UIViewRepresentable {
    let book: Book
    let images: ImagePipeline
    let pixels: Int
    @Binding var current: Int
    let tap: (Double, Bool) -> Void
    var actions: ((Int) -> [PageAction])?
    var preloadDistance = 2
    var exit: ReaderExit?
    var translation: ReaderTranslations.Session?
    var initialFraction: Double?
    var offsetChanged: ((Int, Double) -> Void)?
    var displayed: ((PagePresentation) -> Void)?
    var pastEnd: (() -> Void)?
    var display = PageDisplay()
    var dark = false
    var route: PanelRoute?
    var order: ReadingOrder = .forward

    func makeUIView(context: Context) -> StripScroller {
        let view = StripScroller(frame: .zero)
        view.accessibilityIdentifier = "reader-strip"
        return view
    }
    func updateUIView(_ view: StripScroller, context: Context) { view.configure(self) }
    static func dismantleUIView(_ view: StripScroller, coordinator: ()) { view.discard() }
}
#endif
