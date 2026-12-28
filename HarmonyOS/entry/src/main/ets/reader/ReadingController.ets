import { window } from '@kit.ArkUI'
import { Book, ReaderOptions, Page, editRecord, clamp, boundPage } from '../core/Models'
import { PagePlan, ReadingSession, usePairs, swipeAction, tapAction } from '../core/Reading'
import { StripGeometry, Transform } from '../core/Geometry'
import { LibraryModel } from '../state/LibraryModel'
import { Rows } from '../ui/Rows'
import { ReaderVision } from '../vision/ReaderVision'

@ObservedV2
export class ReadingController {
  @Trace options: ReaderOptions = new ReaderOptions()
  @Trace nextBook: Book | undefined = undefined
  private breakTimer: number = -1
  private elapsed: number = 0
  private started: number = 0

  private scheduleBreak(active:boolean): void {
    clearTimeout(this.breakTimer)
    if (this.started) this.elapsed += Math.max(0,Date.now()-this.started)
    this.started = 0
    const minutes = this.options.breakMinutes ?? 0
    if (!active || !minutes || !this.live || !this.vm.ui) return
    this.started = Date.now()
    this.breakTimer = setTimeout(() => {
      if (this.live && this.vm.reader === this.session) {
        this.vm.toast('已阅读 ' + minutes + ' 分钟，休息一下眼睛吧')
        this.elapsed = 0
        this.started = 0
        this.scheduleBreak(true)
      }
    },Math.max(500,minutes*60000-this.elapsed))
  }

  private suggestNext(): void {
    if (this.options.nextPrompt === false || !this.session.writable() || this.session.looking ||
      !this.vm.record(this.session.book).completedRun) return
    this.nextBook = this.vm.nextTitle(this.session.book)
  }

  openNext(): void {
    const book = this.nextBook
    if (!book || this.vm.reader !== this.session) return
    const shelf = this.vm.shelf
    const route = this.vm.routeToken
    this.vm.closeReader()
    setTimeout(() => {
      if (this.vm.shelf === shelf && this.vm.routeToken === route && !this.vm.reader) this.vm.read(book)
    },80)
  }

  @Trace current: number = 1
  @Trace plan: PagePlan = new PagePlan([],false,false)
  @Trace preview: boolean = false
  @Trace tools: boolean = true
  @Trace viewW: number = 400
  @Trace viewH: number = 810
  @Trace transform: Transform = new Transform()
  @Trace contentH: number = 810
  @Trace animation: number = 0
  @Trace panel: string = ''
  @Trace lastJump: number = 0
  @Trace slide: number = 0
  @Trace actionPage: number = 0
  @Trace visiblePages: number[] = []
  @Trace rails: number[] = []
  vision: ReaderVision
  vm: LibraryModel
  session: ReadingSession
  strip: StripGeometry
  rows: Rows = new Rows()
  scroller: Scroller = new Scroller()
  private restoring: boolean = false
  private live: boolean = true
  private timer: number = -1
  private preloadTimer: number = -1
  private suppressSwipe: boolean = false
  private pointerDown: boolean = false
  private start: Transform = new Transform()
  private win?: window.Window

  constructor(vm: LibraryModel, session: ReadingSession) {
    this.vm = vm
    this.session = session
    this.viewH = vm.height
    this.viewW = vm.width
    this.options = JSON.parse(JSON.stringify(vm.readerSettings(session.book))) as ReaderOptions
    this.tools = !this.options.hideOnOpen || session.preview
    this.current = session.page
    this.preview = session.preview
    this.strip = new StripGeometry(vm.pages)
    this.vision = new ReaderVision(vm, session)
    this.rows.set(vm.pages.length)
    this.reflow()
    this.configureWindow()
    this.scheduleBreak(true)
    if (this.vm.ui && this.session.writable() && !this.vm.shelf.settings.gesturesSeen) {
      this.vm.shelf.settings.gesturesSeen = true
      this.vm.persist(false)
      this.vm.toast('轻点中央显示工具栏，双击缩放，长按书页打开菜单')
    }
  }

  private async configureWindow(): Promise<void> {
    if (!this.vm.context) return
    try {
      this.win = await window.getLastWindow(this.vm.context)
      if (this.live) await this.win.setWindowKeepScreenOn(this.options.keepAwake)
    } catch (_) {}
  }

  finish(): void {
    this.live = false
    clearTimeout(this.breakTimer)
    this.vision.dispose()
    clearTimeout(this.timer)
    clearTimeout(this.preloadTimer)
    if (this.win) this.win.setWindowKeepScreenOn(false).catch(() => {})
    this.vm.media.pin(this.session.book, [], [])
  }

  updateOptions(o: ReaderOptions): void {
    const old = this.options
    this.options = o
    if (o.nextPrompt === false) this.nextBook = undefined
    if (old.breakMinutes !== o.breakMinutes) {
      this.elapsed = 0
      this.started = 0
      this.scheduleBreak(true)
    }
    if (old.keepAwake !== o.keepAwake) this.configureWindow()
    if (old.layout !== o.layout || old.rtl !== o.rtl || old.fitWidth !== o.fitWidth) this.reflow()
    else if (old.preload !== o.preload) this.prefetch(true)
    if (old.sourceLang !== o.sourceLang || old.targetLang !== o.targetLang ||
      old.embeddedOCR !== o.embeddedOCR || old.autoTranslate !== o.autoTranslate) {
      this.syncVision()
    }
    if (this.session.writable()) {
      editRecord(this.vm.shelf, this.session.book).preset = o
    }
  }

  changeSize(w: number, h: number): void {
    if (w < 1 || h < 1 || (Math.abs(w - this.viewW) < 0.5 && Math.abs(h - this.viewH) < 0.5)) return
    this.viewW = w
    this.viewH = h
    this.reflow()
  }

  reflow(): void {
    const o = this.options
    const from = this.vm.record(this.session.book).groupFrom
    this.plan = new PagePlan(this.vm.pages, usePairs(o, this.viewW, this.viewH), o.rtl && o.layout !== 3, from)
    this.refresh(true)
    if (o.layout === 3) this.restoreStrip()
  }

  private refresh(forward: boolean): void {
    this.current = this.session.page
    this.visiblePages = this.plan.visible(this.current)
    this.lastJump = this.session.looking ? this.session.backPage : 0
    this.actionPage = this.current
    this.slide = 0
    this.contentH = this.viewH
    if (this.options.fitWidth && this.options.layout !== 3 && this.visiblePages.length > 0) {
      for (const n of this.visiblePages) {
        this.contentH = Math.max(this.contentH, this.strip.height(n, this.viewW / this.visiblePages.length))
      }
    }
    this.resetZoom()
    const rail: number[] = []
    const count = this.session.book.count
    const start = clamp(this.current - 5, 1, Math.max(1, count - 10))
    for (let n = start; n <= Math.min(start + 10, count); n++) rail.push(n)
    this.rails = this.plan.rtl ? rail.reverse() : rail
    this.prefetch(forward)
    this.syncVision()
  }

  private syncVision(top: number = -1): void {
    if (this.options.layout === 3) {
      const at = top < 0 ? this.strip.fromPage(this.current, this.session.fraction, this.viewW, this.viewH) : top
      this.vision.change(this.strip.visible(at, this.viewW, this.viewH, this.current), this.options)
    } else {
      this.vision.change(this.visiblePages, this.options)
    }
  }

  openText(n: number, extract: boolean, retry: boolean = false): void {
    this.actionPage = n
    this.vision.wake()
    this.vision.select(n, extract, this.options, retry)
    this.panel = 'text'
  }

  visibility(active: boolean): void {
    this.scheduleBreak(active)
    this.vision.visibility(active)
    if (active && this.panel === 'text') this.openText(this.actionPage, this.vision.extractOnly)
  }

  private prefetch(forward: boolean): void {
    const targets = this.plan.prefetch(this.current, this.options.preload, forward)
    this.vm.media.pin(this.session.book, this.vm.pages, this.visiblePages.concat(targets))
    clearTimeout(this.preloadTimer)
    this.preloadTimer = setTimeout(() => {
      if (!this.live || !this.vm.reader) return
      for (const n of targets) {
        const p = this.vm.pages[n - 1]
        if (p) this.vm.media.get(this.session.book, p, false, false).catch(() => {})
      }
    }, 65)
  }

  confirm(): void {
    if (this.session.confirm()) {
      this.vm.savePosition()
      this.vm.readingDisplay()
    }
    this.preview = false
    this.lastJump = 0
  }

  jump(target: number): void {
    this.nextBook = undefined
    const old = this.current
    if (this.session.writable()) this.session.inspect(target)
    else this.session.jump(target)
    this.refresh(this.session.page >= old)
    if (this.options.layout === 3) this.restoreStrip()
  }

  step(delta: number): void {
    if (!this.live) return
    this.nextBook = undefined
    const neighbor = this.plan.neighbor(this.current, delta)
    if (!neighbor) {
      if (delta > 0 && this.session.reachEnd(this.plan)) {
        this.vm.savePosition()
        this.suggestNext()
        if (!this.nextBook) this.vm.toast('已读完')
      } else {
        if (delta > 0) this.suggestNext()
        if (!this.nextBook) this.vm.toast(delta > 0 ? '已经是最后一页' : '已经是第一页')
      }
      return
    }
    this.vm.tap('page')
    if (this.session.travel(neighbor, this.plan)) {
      this.vm.savePosition()
      if (delta > 0 && neighbor === this.session.book.count) this.suggestNext()
    }
    this.refresh(delta > 0)
    if (this.options.layout === 3) this.restoreStrip()
    else if (this.options.turnAnimation) {
      this.animation = (this.plan.rtl ? -1 : 1) * delta * Math.min(42, this.viewW * 0.08)
      this.vm.ui?.animateTo({duration: 168, curve: Curve.EaseOut}, () => { this.animation = 0 })
    }
  }

  restoreStrip(): void {
    clearTimeout(this.timer)
    this.restoring = true
    this.timer = setTimeout(() => {
      if (!this.live || this.options.layout !== 3) {
        this.restoring = false
        return
      }
      try {
        const index = this.current - 1
        this.scroller.scrollToIndex(index, false, ScrollAlign.START)
        const target = this.strip.fromPage(this.current, this.session.fraction, this.viewW, this.viewH)
        const delta = target - this.strip.offsets[index] * this.viewW
        if (Math.abs(delta) > 0.5 && this.session.fraction < 1) this.scroller.scrollBy(0, delta)
        if (this.session.fraction === 1) this.scroller.scrollEdge(Edge.Bottom)
      } catch (_) {}
      this.timer = setTimeout(() => { this.restoring = false }, 90)
    }, 32)
  }

  onStrip(stop: boolean, last: boolean = false): void {
    if (this.restoring || !this.live || this.options.layout !== 3 || this.transform.scale > 1) return
    const offset = this.scroller.currentOffset()
    if (!offset) return
    const top = Math.max(0, offset.yOffset)
    const n = last && top > 0 ? this.session.book.count : this.strip.pageAt(top, this.viewW, this.viewH)
    const fraction = this.strip.fraction(n, top, this.viewW, this.viewH)
    if (n !== this.current) {
      const forward = n > this.current
      this.session.travel(n, this.plan)
      this.session.fraction = fraction
      this.refresh(forward)
      if (this.session.writable()) {
        editRecord(this.session.shelf, this.session.book).fraction = fraction
        this.vm.savePosition()
      }
    } else {
      this.session.fraction = fraction
      if (stop && this.session.save()) this.vm.savePosition()
    }
    if (last && top > 0) this.suggestNext()
    else if (n < this.session.book.count) this.nextBook = undefined
    this.syncVision(top)
  }

  resetZoom(): void {
    this.transform = new Transform().at(1, 0, (this.contentH - this.viewH) / 2, this.viewW, this.viewH, this.contentH)
  }

  private startY: number = -1

  touch(e: TouchEvent): void {
    if (e.type === TouchType.Down && !this.pointerDown) {
      this.startY = e.touches[0]?.y ?? -1
      this.pointerDown = true
      this.suppressSwipe = this.transform.scale > 1.01
    }
    if (e.touches.length > 1) this.suppressSwipe = true
    if (e.type === TouchType.Cancel || e.touches.length === 0 ||
      (e.type === TouchType.Up && e.touches.length <= 1)) this.pointerDown = false
  }

  tap(e: GestureEvent, twice: boolean): void {
    const x = e.fingerList[0]?.localX ?? this.viewW / 2
    const y = e.fingerList[0]?.localY ?? this.viewH / 2
    if (twice) {
      this.suppressSwipe = true
      this.vm.ui?.animateTo({duration: 180, curve: Curve.EaseOut}, () => {
        if (this.transform.scale > 1.01) this.resetZoom()
        else this.transform = this.transform.zoom(2.25, x, y, this.viewW, this.viewH, this.contentH)
      })
      return
    }
    const delta = tapAction(x / this.viewW, this.options, this.transform.scale)
    if (!delta) this.tools = !this.tools
    else this.step(delta)
  }

  press(e: GestureEvent): void {
    if (!this.options.holdMenu) return
    this.suppressSwipe = true
    const x = e.fingerList[0]?.localX ?? 0
    if (this.options.layout === 3) {
      const offset = this.scroller.currentOffset()?.yOffset ?? 0
      const y = e.fingerList[0]?.localY ?? 0
      this.actionPage = this.strip.atOffset(offset + y, this.viewW)
    } else {
      const part = x >= this.viewW / 2 + this.transform.x && this.visiblePages.length === 2 ? 1 : 0
      this.actionPage = this.visiblePages[part] ?? this.current
    }
    this.panel = 'actions'
  }

  beginGesture(pinch: boolean): void {
    if (pinch || this.transform.scale > 1.01) this.suppressSwipe = true
    this.start = this.transform
  }

  pinch(e: GestureEvent): void {
    this.suppressSwipe = true
    this.transform = this.start.zoom(this.start.scale * e.scale, e.pinchCenterX, e.pinchCenterY,
      this.viewW, this.viewH, this.contentH)
  }

  drag(e: GestureEvent): void {
    if (this.transform.scale <= 1.01 && this.contentH <= this.viewH && this.options.layout !== 3) {
      if (!this.suppressSwipe) this.animation = clamp(e.offsetX * 0.24, -70, 70)
      return
    }
    if (this.options.layout === 3 && this.transform.scale <= 1.01) return
    this.transform = this.start.at(this.transform.scale, this.start.x + e.offsetX, this.start.y + e.offsetY,
      this.viewW, this.viewH, this.contentH)
  }

  release(e: GestureEvent): void {
    this.animation = 0
    if (this.options.layout === 3 || this.suppressSwipe) return
    if (this.startY >= 0 && this.startY <= Math.min(100,this.viewH*0.2) &&
      e.offsetY > 96 && e.offsetY > Math.abs(e.offsetX)*2 && this.contentH <= this.viewH && !this.panel) {
      this.startY = -1
      this.back()
      return
    }
    const action = swipeAction(e.offsetX, e.offsetY, 1, this.transform.scale, this.plan.rtl)
    if (action !== 0) this.step(action)
  }

  back(): boolean {
    if (this.panel) {
      if ((this.panel === 'options' || this.panel === 'translation') && this.session.writable()) this.vm.persist(false)
      this.panel = ''
    }
    else if (this.transform.scale > 1.01) this.resetZoom()
    else this.vm.closeReader()
    return true
  }
}
