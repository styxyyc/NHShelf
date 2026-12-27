import { ReaderOptions } from '../core/Models'
import type { LibraryModel } from '../state/LibraryModel'
import type { ReadingSession } from '../core/Reading'
import { PageText, TextQueue } from './Workflow'
import { hintFor } from './Language'
import { DeviceVision } from './DeviceVision'

@ObservedV2
export class ReaderVision {
  @Trace items: PageText[] = []
  @Trace original: boolean = false
  @Trace focus: number = 0
  @Trace extractOnly: boolean = false
  @Trace visible: number[] = []
  private queue: TextQueue
  private paused: boolean = false
  private memoryPause: boolean = false
  private released: boolean = false

  constructor(vm: LibraryModel, session: ReadingSession) {
    this.queue = new TextQueue(new DeviceVision(vm, session), hintFor(session.book),
      (items: PageText[]) => { this.items = items })
    if (!vm.onScreen) this.visibility(false)
  }

  change(pages: number[], options: ReaderOptions): void {
    if (this.released) return
    if (this.visible.join(',') !== pages.join(',')) {
      this.original = false
      this.visible = pages.slice()
      this.focus = 0
      if (this.memoryPause) this.wake()
    }
    this.queue.show(this.visible, options)
  }

  select(page: number, extract: boolean, options: ReaderOptions, retry: boolean = false): void {
    if (this.released) return
    this.focus = page
    this.extractOnly = extract
    // A long press on the filmstrip is independent from the reading position.
    if (!this.visible.includes(page)) {
      this.queue.show([page].concat(this.visible).slice(0,6), options, 0)
    }
    this.queue.request(page, !extract, retry)
  }

  refresh(options: ReaderOptions): void {
    this.original = false
    const pages = this.focus && !this.visible.includes(this.focus) ? [this.focus].concat(this.visible) : this.visible
    this.queue.show(pages, options, 0, true)
    if (this.focus && !options.autoTranslate) this.queue.request(this.focus, !this.extractOnly)
  }

  item(n: number): PageText | undefined {
    return this.items.find((p: PageText) => p.page === n)
  }
  shown(): PageText[] {
    return this.items.filter((p: PageText) => this.visible.includes(p.page))
  }
  summary(n: number): PageText | undefined {
    const pages = this.shown()
    return pages.find((p: PageText) => p.needsModel) ?? pages.find((p: PageText) => p.busy()) ??
      pages.find((p: PageText) => p.page === n && p.replies.size > 0) ??
      pages.find((p: PageText) => p.replies.size > 0) ?? pages.find((p: PageText) => p.page === n) ?? pages[0]
  }
  cancel(): void { this.queue.cancel() }

  visibility(active: boolean): void {
    if (this.released) return
    this.memoryPause = false
    this.paused = !active
    if (active) this.queue.resume()
    else this.queue.suspend()
  }

  lowMemory(): void {
    if (this.released || this.paused) return
    this.queue.suspend()
    // Leave the current page readable and never reload the model during a memory warning.
    this.paused = true
    this.memoryPause = true
  }

  wake(): void {
    if (this.paused) this.visibility(true)
  }

  dispose(): void {
    this.released = true
    this.queue.dispose()
    this.items = []
  }
}
