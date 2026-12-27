#if os(iOS)
import SwiftUI
import UIKit

struct ReaderExit {
    var pull: Bool
    var twoFingers: Bool
    let offset: (CGFloat) -> Void
    let close: () -> Void
}

/// Offscreen tiles stay lightweight. PageWarmup owns the neighboring requests.
@MainActor
final class ReaderTile: UIView, UIContextMenuInteractionDelegate {
    private let picture = UIImageView()
    private let spinner = UIActivityIndicatorView(style: .medium)
    private let retry = UIButton(type: .system)
    private var work: Task<Void, Never>?
    private var spinnerDelay: Task<Void, Never>?
    private var detailWork: Task<Void, Never>?
    private var fittedImage: UIImage?
    private var detailImage: CGImage?
    private var displayOptions = PageDisplay()
    private var dark = false
    private var analysis: PageAnalysis?
    private var activeWindow = PageAnalysis.unit
    private var processing: Task<Void, Never>?
    private static let displayLimit = WorkLimit(2)

    func setDisplay(_ options: PageDisplay, dark: Bool) {
        guard displayOptions != options || self.dark != dark else { return }
        displayOptions = options
        self.dark = dark
        analysis = nil
        applyDisplay()
    }

    func panelTargets(order: ReadingOrder) -> [CGRect] {
        guard displayOptions.panels, let size = picture.image?.size, let analysis else { return [] }
        let frame = PageAnalysis.sourceFrame(window: activeWindow, display: ReaderLettering.imageRect(size: size, in: bounds))
        return analysis.panels(order: order).map { TextBlock(text: "", box: $0).frame(in: frame).intersection(bounds) }
    }

    private func applyDisplay() {
        processing?.cancel()
        processing = nil
        guard let source = detailImage ?? fittedImage?.cgImage else { return }
        guard visibleScale > 0, displayOptions != PageDisplay() else {
            activeWindow = PageAnalysis.unit
            picture.image = detailImage.map { UIImage(cgImage: $0) } ?? fittedImage
            layoutLettering()
            return
        }
        // Keep the fitted bitmap until the optional filtered view is ready.
        // OCR, export and menus continue to use the unmodified source.
        let display = displayOptions, dark = dark, existing = analysis
        let small = fittedImage?.cgImage ?? source
        let limit = Self.displayLimit
        processing = Task(priority: .userInitiated) { [weak self] in
            do {
                let (plan, image) = try await limit.run {
                    let plan: PageAnalysis
                    if let existing { plan = existing }
                    else { plan = try await PageAnalysis.inspect(small, display: display) }
                    let image = try await PageAnalysis.render(source, analysis: plan, display: display, dark: dark)
                    return (plan,image)
                }
                guard !Task.isCancelled, let self, self.visibleScale > 0 else { return }
                self.analysis = plan
                self.activeWindow = plan.exactCrop(source)
                self.picture.image = UIImage(cgImage: image)
                self.layoutLettering()
            } catch { /* Source stays readable on cancellation or render failure. */ }
        }
    }
    private var lettering: ReaderLettering?
    private var translation: ReaderTranslations.Session?
    private var translationWork: Task<Void, Never>?
    private var captions: [PageCaption] = []
    private var visibleScale: CGFloat
    private let page: ComicPage
    private let pipeline: ImagePipeline
    private let pixels: Int
    private let detailPixels: Int
    private let number: Int
    var actions: ((Int) -> [PageAction])?
    var displayed: ((PagePresentation) -> Void)? { didSet { notifyIfReady() } }
    private var presentation: UUID?

    private func notifyIfReady() {
        guard presentation == nil, fittedImage != nil, visibleScale > 0, let displayed else { return }
        let token = UUID()
        presentation = token
        Task { @MainActor [weak self] in
            guard let self, self.presentation == token, self.visibleScale > 0, self.fittedImage != nil else { return }
            displayed(PagePresentation(number:self.number,id:token,visible:true))
        }
    }

    private func endPresentation() {
        guard let token = presentation else { return }
        presentation = nil
        let event = PagePresentation(number:number,id:token,visible:false)
        if let displayed {
            // Never update SwiftUI synchronously during UIKit view reconciliation.
            Task { @MainActor in displayed(event) }
        }
    }

    init(page: ComicPage, images: ImagePipeline, pixels: Int, preloading: Bool = false) {
        self.page = page
        number = page.number
        pipeline = images
        detailPixels = pixels
        self.pixels = ReaderSizing.fittedPixels(for: page, limit: pixels)
        visibleScale = preloading ? 0 : 1
        super.init(frame: .zero)
        clipsToBounds = true
        picture.contentMode = .scaleAspectFit
        picture.isUserInteractionEnabled = true
        picture.addInteraction(UIContextMenuInteraction(delegate: self))
        picture.isAccessibilityElement = false
        picture.accessibilityLabel = "第 \(page.number) 页"
        picture.accessibilityIdentifier = "reader-image-\(page.number)"
        addSubview(picture)
        addSubview(spinner)
        var config = UIButton.Configuration.bordered()
        config.title = page.offlineMissing == true ? (page.image.isStoredPage ? "此页缺失，请在下载中修复" : "此页未离线保存，联网重试") : "重试"
        config.titleLineBreakMode = .byWordWrapping
        config.image = UIImage(systemName: "arrow.clockwise")
        config.imagePadding = 6
        retry.configuration = config
        retry.addTarget(self, action: #selector(load), for: .touchUpInside)
        addSubview(retry)
        retry.isHidden = true
        if !preloading { reveal() }
    }

    required init?(coder: NSCoder) { return nil }

    func contextMenuInteraction(_ interaction: UIContextMenuInteraction,
                                configurationForMenuAtLocation location: CGPoint) -> UIContextMenuConfiguration? {
        guard picture.isAccessibilityElement, let image = fittedImage, let actions, let window else { return nil }
        let page = number
        let commands = actions(page)
        guard !commands.isEmpty else { return nil }
        // Keep a stable page even if scroll position or pairing changes while the menu is open.
        let available = window.bounds.inset(by: window.safeAreaInsets).size
        let height = min(275, max(72, available.height - 430))
        let scale = min(height / max(1, image.size.height), 280 / max(1, image.size.width))
        return UIContextMenuConfiguration(identifier: NSNumber(value: page), previewProvider: {
            let preview = UIViewController()
            let view = UIImageView(image: image)
            view.contentMode = .scaleAspectFit
            preview.view = view
            preview.preferredContentSize = CGSize(width: image.size.width * scale, height: image.size.height * scale)
            return preview
        }) { _ in
            PageAction.menu(page: page, actions: commands)
        }
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        picture.frame = bounds
        layoutLettering()
        spinner.center = CGPoint(x: bounds.midX, y: bounds.midY)
        retry.sizeToFit()
        if bounds.width > 32 { retry.bounds.size = retry.sizeThatFits(CGSize(width: bounds.width - 24, height: bounds.height)) }
        retry.center = spinner.center
        updateResolution()
    }

    func stop() {
        setTranslation(nil)
        work?.cancel()
        detailWork?.cancel()
        spinnerDelay?.cancel()
        spinner.stopAnimating()
        actions = nil
        endPresentation()
        displayed = nil
        processing?.cancel()
        processing = nil
        detailImage = nil
        analysis = nil
        fittedImage = nil
        picture.image = nil
        picture.isAccessibilityElement = false
    }

    func setVisibleScale(_ scale: CGFloat) {
        guard scale != visibleScale else { return }
        let visibilityChanged = (scale > 0) != (visibleScale > 0)
        visibleScale = scale
        if visibilityChanged {
            if scale == 0 { endPresentation() }
            applyDisplay()
            translateIfVisible()
            notifyIfReady()
        }
        updateResolution()
    }

    func setTranslation(_ next: ReaderTranslations.Session?) {
        let prior = translation
        translation = next
        if prior?.owner !== next?.owner || prior?.revision != next?.revision ||
            prior?.key(number) != next?.key(number) {
            translateIfVisible()
        } else if prior?.options.lettering != next?.options.lettering ||
                    prior?.options.fontSize != next?.options.fontSize || (prior?.select == nil) != (next?.select == nil) {
            updateLettering()
        }
    }

    private func translateIfVisible() {
        translationWork?.cancel()
        translationWork = nil
        // An edit or retry on the other side of the spread bumps the session
        // revision too. Keep this side visible if its own result is unchanged.
        if visibleScale > 0, fittedImage != nil, let translation,
           let ready = translation.owner.cachedCaptions(for:.init(key:translation.key(number),revision:translation.revision)) {
            captions = ready
            updateLettering()
            return
        }
        captions = []
        updateLettering()
        guard visibleScale > 0, let translation, let image = fittedImage?.cgImage else { return }
        let key = translation.key(number)
        let detail: PageOCR.DetailImage = { [pipeline, page] in
            if max(image.width, image.height) >= 3000 { return image }
            return try await pipeline.picture(page.image, pixels: 3072, intent: .magnified)
        }
        translationWork = Task(priority: .utility) { [weak self] in
            let outcome = await translation.owner.request(key, image: image, hint: translation.hint,
                                                          revision: translation.revision, detail: detail)
            guard !Task.isCancelled, let self, case .ready(let captions) = outcome else { return }
            self.captions = captions
            self.updateLettering()
        }
    }

    private func updateLettering() {
        guard !captions.isEmpty, translation?.options.lettering == true else {
            lettering?.removeFromSuperview()
            lettering = nil
            picture.accessibilityValue = nil
            return
        }
        let layer = lettering ?? ReaderLettering(frame: .zero)
        if lettering == nil { addSubview(layer); lettering = layer }
        if translation?.select != nil {
            layer.onSelect = { [weak self] index in
                guard let self, self.visibleScale > 0 else { return }
                self.translation?.select?(self.number, index)
            }
        } else { layer.onSelect = nil }
        layer.onLayout = { [weak self, weak layer] values in
            guard let self, let session = self.translation else { return }
            let job = ReaderTranslations.Job(key:session.key(self.number), revision:session.revision)
            // Let UIKit finish layout before notifying the SwiftUI controls.
            Task { @MainActor [weak self, weak layer] in
                guard let self, let layer, self.lettering === layer, self.visibleScale > 0,
                      self.translation?.owner === session.owner, self.translation?.key(self.number) == job.key,
                      layer.placements == values else { return }
                session.owner.recordPlacements(values, for:job, captions:self.captions)
            }
        }
        layer.display(captions, fontSize: translation?.options.fontSize ?? 17)
        picture.accessibilityValue = captions.map(\.translation).joined(separator: "\n")
        layoutLettering()
    }

    private func layoutLettering() {
        guard let lettering, let size = picture.image?.size else { return }
        let rect = ReaderLettering.imageRect(size: size, in: bounds)
        lettering.frame = PageAnalysis.sourceFrame(window: activeWindow, display: rect)
    }

    /// When zooming or fitting an oversized page to the width, keep the
    /// fitted bitmap visible until the more detailed bitmap is ready.
    /// The original has already been loaded by the normal page request.
    private func updateResolution() {
        guard detailPixels > pixels, fittedImage != nil else { return }
        let screenPixels = max(bounds.width, bounds.height) * traitCollection.displayScale * visibleScale
        guard screenPixels > CGFloat(pixels) else {
            if let detailWork {
                detailWork.cancel()
                self.detailWork = nil
                detailImage = nil
                applyDisplay()
            }
            return
        }
        guard detailWork == nil else { return }
        detailWork = Task(priority: .userInitiated) { [weak self, pipeline, page, detailPixels] in
            // A short pinch or a page passing by should not trigger another decode.
            do {
                try await Task.sleep(for: .milliseconds(70))
                let image = try await pipeline.picture(page.image, pixels: detailPixels, intent: .magnified)
                try Task.checkCancellation()
                self?.detailImage = image
                self?.applyDisplay()
            } catch { /* Keep the fitted page readable if the original is unavailable. */ }
        }
    }

    func reveal() {
        guard picture.image == nil, work == nil, retry.isHidden else { return }
        load()
    }

    private func display(_ image: CGImage) {
        spinnerDelay?.cancel()
        spinner.stopAnimating()
        fittedImage = UIImage(cgImage: image)
        picture.image = fittedImage
        applyDisplay()
        picture.isAccessibilityElement = true
        notifyIfReady()
        translateIfVisible()
        updateResolution()
    }

    @objc private func load() {
        work?.cancel()
        retry.isHidden = true
        if let ready = pipeline.cachedPage(page.image, pixels: pixels, visible: true) {
            display(ready)
            return
        }
        spinnerDelay?.cancel()
        spinnerDelay = Task { [weak self] in
            do { try await Task.sleep(for: .milliseconds(150)) } catch { return }
            self?.spinner.startAnimating()
        }
        work = Task(priority: .userInitiated) { [weak self, pipeline, page, pixels] in
            do {
                if let preview = await pipeline.preview(for: page) {
                    try Task.checkCancellation()
                    self?.picture.image = UIImage(cgImage: preview)
                }
                let result = try await pipeline.picture(page.image, pixels: pixels, intent: .reader)
                try Task.checkCancellation()
                self?.display(result)
            } catch {
                guard !Task.isCancelled else { return }
                self?.spinnerDelay?.cancel()
                self?.spinner.stopAnimating()
                // A checksum failure must not reveal an untrusted thumbnail.
                if error as? ShelfError == .badOfflinePage {
                    self?.picture.image = nil
                    self?.retry.configuration?.title = "此页缺失或损坏，请在「下载」中修复。点此重试"
                    self?.setNeedsLayout()
                }
                self?.retry.isHidden = false
            }
        }
    }
}

@MainActor
final class PanelRoute {
    weak var surface: ZoomSurface?
    var active: Bool { surface?.hasPanel == true }
    func advance(_ forward: Bool) -> Bool { surface?.advancePanel(forward) == true }
    func clear() { surface?.clearPanel() }
}

@MainActor
class ZoomSurface: UIScrollView, UIScrollViewDelegate, UIGestureRecognizerDelegate {
    let canvas = UIView()
    var tap: ((Double, Bool) -> Void)?
    var zoomChanged: ((Bool) -> Void)?
    var exit: ReaderExit?
    private weak var route: PanelRoute?
    private var order = ReadingOrder.forward
    private var targets = [CGRect]()
    private var selectedPanel: Int?
    var hasPanel: Bool { selectedPanel != nil }
    private(set) var displayOptions = PageDisplay()
    private(set) var night = false

    func configureDisplay(_ next: PageDisplay, dark: Bool, order: ReadingOrder, route: PanelRoute?) {
        if next != displayOptions || order != self.order || route !== self.route { clearPanel() }
        self.route = route
        self.order = order
        displayOptions = next
        night = dark
        for case let tile as ReaderTile in canvas.subviews { tile.setDisplay(next, dark: dark) }
    }

    func clearPanel() {
        guard selectedPanel != nil else { return }
        selectedPanel = nil
        if route?.surface === self { route?.surface = nil }
        targets = []
        if zoomed { setZoomScale(1, animated: false) }
    }

    func pickPanel(at point: CGPoint, animated: Bool) -> Bool {
        guard displayOptions.panels, let route else { return false }
        let tiles = canvas.subviews.compactMap { $0 as? ReaderTile }
        let ordered = tiles.sorted { a,b in
            if abs(a.frame.midY - b.frame.midY) > min(a.bounds.height, b.bounds.height) * 0.45 {
                return a.frame.midY < b.frame.midY
            }
            return order == .forward ? a.frame.minX < b.frame.minX : a.frame.maxX > b.frame.maxX
        }
        let areas = ordered.flatMap { tile in
            tile.panelTargets(order: order).map { tile.convert($0, to: canvas) }
        }
        guard let match = areas.firstIndex(where: { $0.contains(point) }) else { return false }
        route.clear()
        route.surface = self
        targets = areas
        showPanel(match, animated: animated)
        return true
    }

    func advancePanel(_ forward: Bool) -> Bool {
        guard let index = selectedPanel else { return false }
        let next = index + (forward ? 1 : -1)
        guard targets.indices.contains(next) else { clearPanel(); return false }
        showPanel(next, animated: !UIAccessibility.isReduceMotionEnabled)
        return true
    }

    private func showPanel(_ index: Int, animated: Bool) {
        let box = targets[index].insetBy(dx: -5,dy: -5).intersection(canvas.bounds)
        selectedPanel = index
        zoom(to: box, animated: animated)
        if UIAccessibility.isVoiceOverRunning {
            UIAccessibility.post(notification: .announcement, argument: "第 \(index+1) 格，共 \(targets.count) 格")
        }
    }

    private let pull = UIPanGestureRecognizer()
    private let twoFingers = UITapGestureRecognizer()
    var zoomed: Bool { zoomScale > minimumZoomScale + 0.01 }

    override init(frame: CGRect) {
        super.init(frame: frame)
        addSubview(canvas)
        delegate = self
        minimumZoomScale = 1
        maximumZoomScale = 4
        showsVerticalScrollIndicator = false
        showsHorizontalScrollIndicator = false
        contentInsetAdjustmentBehavior = .never
        backgroundColor = .clear
        isDirectionalLockEnabled = true
        let single = UITapGestureRecognizer(target: self, action: #selector(touched(_:)))
        let double = UITapGestureRecognizer(target: self, action: #selector(twice(_:)))
        double.numberOfTapsRequired = 2
        single.require(toFail: double)
        single.delegate = self
        double.delegate = self
        addGestureRecognizer(single)
        addGestureRecognizer(double)
        pull.addTarget(self, action: #selector(pulled(_:)))
        pull.maximumNumberOfTouches = 1
        pull.delegate = self
        addGestureRecognizer(pull)
        twoFingers.addTarget(self, action: #selector(exitByTap))
        twoFingers.numberOfTouchesRequired = 2
        twoFingers.delegate = self
        addGestureRecognizer(twoFingers)
    }

    required init?(coder: NSCoder) { return nil }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer, shouldReceive touch: UITouch) -> Bool {
        if gestureRecognizer == pull && exit?.pull != true { return false }
        if gestureRecognizer == twoFingers && exit?.twoFingers != true { return false }
        var view = touch.view
        while let current = view, current !== self {
            if current is UIControl || current is ReaderLettering { return false }
            view = current.superview
        }
        return true
    }

    override func gestureRecognizerShouldBegin(_ gestureRecognizer: UIGestureRecognizer) -> Bool {
        guard gestureRecognizer == pull else { return super.gestureRecognizerShouldBegin(gestureRecognizer) }
        let v = pull.velocity(in: window)
        return exit?.pull == true && GesturePolicy.canExit(zoomed: zoomed || isZooming,
            top: contentOffset.y + adjustedContentInset.top, vx: v.x, vy: v.y, touches: pull.numberOfTouches)
    }

    func gestureRecognizer(_ gestureRecognizer: UIGestureRecognizer,
                           shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool {
        gestureRecognizer == pull && other == panGestureRecognizer
    }

    @objc private func pulled(_ gesture: UIPanGestureRecognizer) {
        let d = gesture.translation(in: window)
        switch gesture.state {
        case .changed:
            exit?.offset(min(170, max(0, d.y) * 0.68))
        case .ended:
            if !zoomed && !isZooming && GesturePolicy.finishExit(dx: d.x, dy: d.y, vy: gesture.velocity(in: window).y,
                                                               height: bounds.height) {
                exit?.close()
            } else { exit?.offset(0) }
        case .cancelled, .failed: exit?.offset(0)
        default: break
        }
    }

    @objc private func exitByTap() {
        if !zoomed && !isZooming && exit?.twoFingers == true { exit?.close() }
    }

    @objc private func touched(_ recognizer: UITapGestureRecognizer) {
        let x = recognizer.location(in: self).x - bounds.minX
        tap?(Double(x / max(bounds.width, 1)), zoomed)
    }

    @objc private func twice(_ recognizer: UITapGestureRecognizer) {
        let animate = !UIAccessibility.isReduceMotionEnabled
        if zoomed || hasPanel {
            clearPanel()
            setZoomScale(1, animated: animate)
            return
        }
        let at = recognizer.location(in: canvas)
        if pickPanel(at: at, animated: animate) { return }
        let size = CGSize(width: bounds.width / 2.35, height: bounds.height / 2.35)
        zoom(to: CGRect(x: at.x - size.width / 2, y: at.y - size.height / 2, width: size.width, height: size.height),
             animated: animate)
    }

    func viewForZooming(in scrollView: UIScrollView) -> UIView? { canvas }
    func scrollViewDidZoom(_ scrollView: UIScrollView) {
        zoomChanged?(zoomed || isZooming)
        for case let tile as ReaderTile in canvas.subviews { tile.setVisibleScale(zoomScale) }
    }
    func scrollViewWillBeginZooming(_ scrollView: UIScrollView, with view: UIView?) {
        if pinchGestureRecognizer?.state == .began || pinchGestureRecognizer?.state == .changed {
            selectedPanel = nil
            targets = []
            if route?.surface === self { route?.surface = nil }
        }
        zoomChanged?(true)
    }
    func scrollViewDidEndZooming(_ scrollView: UIScrollView, with view: UIView?, atScale scale: CGFloat) {
        zoomChanged?(zoomed)
    }
    func scrollViewDidScroll(_ scrollView: UIScrollView) {}
}

@MainActor
private final class SpreadSurface: ZoomSurface {
    private let pages: [ComicPage]
    private var tiles = [ReaderTile]()
    private let fitWidth: Bool
    private var measured = CGSize.zero
    var actions: ((Int) -> [PageAction])? {
        didSet { for tile in tiles { tile.actions = actions } }
    }

    init(pages: [ComicPage], images: ImagePipeline, pixels: Int, fitWidth: Bool, preloading: Bool) {
        self.pages = pages
        self.fitWidth = fitWidth
        super.init(frame: .zero)
        for page in pages {
            let tile = ReaderTile(page: page, images: images, pixels: pixels, preloading: preloading)
            canvas.addSubview(tile)
            tiles.append(tile)
        }
    }

    required init?(coder: NSCoder) { return nil }

    override func layoutSubviews() {
        super.layoutSubviews()
        guard bounds.size != measured, bounds.width > 0, bounds.height > 0 else { return }
        measured = bounds.size
        clearPanel()
        setZoomScale(1, animated: false)
        let total = pages.reduce(CGFloat.zero) { $0 + CGFloat($1.aspect) }
        let h = fitWidth ? bounds.width / total : min(bounds.height, bounds.width / total)
        let height = max(bounds.height, h)
        contentSize = CGSize(width: bounds.width, height: height)
        canvas.frame = CGRect(origin: .zero, size: contentSize)
        var x = (bounds.width - total * h) * 0.5
        for (index, page) in pages.enumerated() {
            let width = h * CGFloat(page.aspect)
            tiles[index].frame = CGRect(x: x, y: (height - h) * 0.5, width: width, height: h)
            x += width
        }
    }

    func onDisplay(_ callback: ((PagePresentation) -> Void)?) {
        for tile in tiles { tile.displayed = callback }
    }

    func setVisible(_ shown: Bool) {
        if !shown { clearPanel() }
        for tile in tiles {
            tile.setVisibleScale(shown ? zoomScale : 0)
            if shown { tile.reveal() }
        }
    }

    func setTranslation(_ session: ReaderTranslations.Session?) {
        for tile in tiles { tile.setTranslation(session) }
    }

    func discard() {
        for tile in tiles { tile.stop() }
        removeFromSuperview()
    }
}

/// Only the current spread and its immediate neighbors are mounted, even
/// for very large books. Physical scroll positions are reversed for RTL.
@MainActor
final class PageScroller: UIScrollView, UIScrollViewDelegate {
    private let warmup = PageWarmup()
    private var model: PagedSurface?
    private var visible = [Int: SpreadSurface]()
    private var previousSize = CGSize.zero
    private var selected = 0
    private var aligning = false
    private var needsAlignment = true
    private var animateAlignment = false

    override init(frame: CGRect) {
        super.init(frame: frame)
        delegate = self
        isPagingEnabled = true
        alwaysBounceHorizontal = true
        showsHorizontalScrollIndicator = false
        showsVerticalScrollIndicator = false
        contentInsetAdjustmentBehavior = .never
        isDirectionalLockEnabled = true
        panGestureRecognizer.maximumNumberOfTouches = 1
        semanticContentAttribute = .forceLeftToRight
    }

    required init?(coder: NSCoder) { return nil }

    func configure(_ next: PagedSurface) {
        if model?.preloadDistance != next.preloadDistance { setNeedsLayout() }
        let reset = model?.book.id != next.book.id || model?.plan != next.plan ||
            model?.fitWidth != next.fitWidth || model?.pixels != next.pixels
        model = next
        if reset {
            discard()
            needsAlignment = true
            animateAlignment = false
        }
        for view in visible.values {
            view.tap = next.tap
            view.actions = next.actions
            view.onDisplay(next.displayed)
            view.exit = next.exit
            view.setTranslation(next.translation)
            view.configureDisplay(next.display, dark: next.dark, order: next.plan.order, route: next.route)
        }
        let index = next.plan.index(for: next.current)
        let physical = next.plan.order == .forward ? index : next.plan.groups.count - index - 1
        if selected != physical {
            animateAlignment = next.animateTurns && !reset && abs(selected - physical) == 1 &&
                previousSize == bounds.size && window != nil && !isTracking && !isDecelerating &&
                !UIAccessibility.isReduceMotionEnabled
            visible[selected]?.setZoomScale(1, animated: false)
            isScrollEnabled = true
            selected = physical
            needsAlignment = true
        }
        if needsAlignment { setNeedsLayout() }
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        guard let model, bounds.width > 0, bounds.height > 0, !aligning else { return }
        if previousSize != bounds.size || needsAlignment {
            aligning = true
            previousSize = bounds.size
            contentSize = CGSize(width: CGFloat(model.plan.groups.count) * bounds.width, height: bounds.height)
            setContentOffset(CGPoint(x: CGFloat(selected) * bounds.width, y: 0), animated: animateAlignment)
            needsAlignment = false
            animateAlignment = false
            aligning = false
        }
        populate()
    }

    private func populate() {
        guard let model, bounds.width > 0, !model.plan.groups.isEmpty else { return }
        let last = model.plan.groups.count - 1
        let position = min(CGFloat(last), max(0, contentOffset.x / bounds.width))
        let active = Int(position.rounded())
        let onScreen = Int(position.rounded(.down))...Int(position.rounded(.up))
        for (index, surface) in visible where abs(index - active) > 1 {
            surface.discard()
            visible.removeValue(forKey: index)
        }
        var low = model.book.pages.count, high = 0
        for index in [active, active + 1, active - 1] where model.plan.groups.indices.contains(index) {
            let frame = CGRect(x: CGFloat(index) * bounds.width, y: 0, width: bounds.width, height: bounds.height)
            let group = model.plan.order == .forward ? index : last - index
            let numbers = model.plan.groups[group]
            let shown = onScreen.contains(index)
            if shown {
                low = min(low, numbers[0])
                high = max(high, numbers[numbers.count - 1])
            }
            if let surface = visible[index] {
                surface.tap = model.tap
                if surface.frame != frame { surface.frame = frame }
                surface.setVisible(shown)
                continue
            }
            let pages = model.plan.spread(at: numbers[0]).map { model.book.pages[$0 - 1] }
            let surface = SpreadSurface(pages: pages, images: model.images, pixels: model.pixels,
                                        fitWidth: model.fitWidth, preloading: !shown)
            surface.frame = frame
            surface.tap = model.tap
            surface.actions = model.actions
            surface.exit = model.exit
            surface.onDisplay(model.displayed)
            surface.setTranslation(model.translation)
            surface.configureDisplay(model.display, dark: model.dark, order: model.plan.order, route: model.route)
            surface.zoomChanged = { [weak self] zooming in
                guard let self, self.selected == index else { return }
                self.isScrollEnabled = !zooming
            }
            visible[index] = surface
            addSubview(surface)
        }
        if low <= high {
            warmup.update(book: model.book, visible: low...high, distance: model.preloadDistance,
                          pixels: model.pixels, images: model.images)
        }
    }

    func scrollViewDidScroll(_ scrollView: UIScrollView) {
        guard !aligning, !needsAlignment else { return }
        populate()
    }
    func scrollViewDidEndDecelerating(_ scrollView: UIScrollView) { settle() }
    func scrollViewDidEndDragging(_ scrollView: UIScrollView, willDecelerate decelerate: Bool) {
        if let model, model.plan.index(for: model.current) == model.plan.groups.count - 1 {
            let extra = model.plan.order == .forward ? contentOffset.x - max(0, contentSize.width - bounds.width) : -contentOffset.x
            if extra > 34 { model.pastEnd?() }
        }
        if !decelerate { settle() }
    }

    private func settle() {
        guard let model, bounds.width > 0 else { return }
        let index = Int((contentOffset.x / bounds.width).rounded())
        guard model.plan.groups.indices.contains(index), selected != index else { return }
        selected = index
        let group = model.plan.order == .forward ? index : model.plan.groups.count - index - 1
        if let page = model.plan.groups[group].first { model.current = page }
    }

    func discard() {
        warmup.stop()
        for view in visible.values { view.discard() }
        visible.removeAll()
        isScrollEnabled = true
    }
}

struct PagedSurface: UIViewRepresentable {
    let book: Book
    let plan: PagePlan
    let images: ImagePipeline
    let pixels: Int
    let fitWidth: Bool
    @Binding var current: Int
    let tap: (Double, Bool) -> Void
    var actions: ((Int) -> [PageAction])?
    var animateTurns = false
    var preloadDistance = 2
    var exit: ReaderExit?
    var translation: ReaderTranslations.Session?
    var displayed: ((PagePresentation) -> Void)?
    var pastEnd: (() -> Void)?
    var display = PageDisplay()
    var dark = false
    var route: PanelRoute?

    func makeUIView(context: Context) -> PageScroller { PageScroller(frame: .zero) }
    func updateUIView(_ view: PageScroller, context: Context) { view.configure(self) }
    static func dismantleUIView(_ view: PageScroller, coordinator: ()) { view.discard() }
}
#endif
