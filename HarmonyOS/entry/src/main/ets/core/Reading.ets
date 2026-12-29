import { Book, Page, ReaderOptions, ReadingRecord, Shelf, editRecord, readRecord, boundPage, clamp } from './Models'

export function continueAction(bookButton: boolean, distance: number): string {
  return Math.abs(distance) > 9 ? 'ignore' : bookButton ? 'resume' : 'detail'
}

export function tapAction(fraction: number, options: ReaderOptions, zoom: number): number {
  if (zoom > 1.01 || options.tapRatio <= 0 || (fraction >= options.tapRatio && fraction <= 1 - options.tapRatio)) return 0
  const rtl = options.layout !== 3 && options.rtl
  return (fraction > 0.5) !== rtl ? 1 : -1
}

export function swipeAction(dx: number, dy: number, fingers: number, zoom: number, rtl: boolean): number {
  if (fingers !== 1 || zoom > 1.01 || Math.abs(dx) < 40 || Math.abs(dx) < Math.abs(dy) * 1.5) return 0
  return (dx < 0) !== rtl ? 1 : -1
}

export function usePairs(options: ReaderOptions, width: number, height: number): boolean {
  return options.layout === 2 || (options.layout === 0 && width >= 560 && width > height)
}

export class PagePlan {
  groups: number[][] = []
  positions: number[] = [0]
  rtl: boolean = false

  constructor(pages: Page[], pair: boolean, rtl: boolean, from: number = 0) {
    this.rtl = rtl
    let i = 0
    while (i < pages.length) {
      const p = pages[i]
      const next = pages[i + 1]
      const join = pair && (i !== 0 || from === 1) && i + 2 !== from &&
        p.width <= p.height && next !== undefined && next.width <= next.height
      this.positions.push(this.groups.length)
      if (join) this.positions.push(this.groups.length)
      this.groups.push(join ? [i + 1, i + 2] : [i + 1])
      i += join ? 2 : 1
    }
  }

  visible(page: number): number[] {
    const items = this.groups[this.positions[page]] ?? []
    return this.rtl ? items.slice().reverse() : items
  }

  neighbor(page: number, delta: number): number {
    const items = this.groups[this.positions[page] + delta]
    return items ? items[0] : 0
  }

  prefetch(page: number, distance: number, forward: boolean): number[] {
    const group = this.groups[this.positions[page]]
    const targets: number[] = []
    if (!group) return targets
    for (let i = 1; i <= clamp(distance, 0, 3); i++) {
      const prev = group[0] - i
      const next = group[group.length - 1] + i
      for (const n of forward ? [next, prev] : [prev, next]) {
        if (n > 0 && n < this.positions.length) targets.push(n)
      }
    }
    return targets
  }
}

export class ReadingSession {
  shelf: Shelf
  book: Book
  page: number
  preview: boolean
  privateMode: boolean
  backPage: number = 0
  looking: boolean = false
  private originFraction: number = 0

  inspect(page: number): void {
    const target = boundPage(page, this.book.count)
    if (target === this.page) return
    if (!this.looking) {
      this.backPage = this.page
      this.originFraction = this.fraction
    }
    this.looking = target !== this.backPage
    this.page = target
    this.fraction = this.looking ? 0 : this.originFraction
    if (!this.looking) this.backPage = 0
    this.lastSequential = 0
    this.runStart = 0
    this.runEnd = 0
  }
  fraction: number = 0
  lastTick: number = 0
  private lastSequential: number = 0
  private pendingNewRun: boolean = false
  private runStart: number = 0
  private runEnd: number = 0

  constructor(shelf: Shelf, book: Book, page: number = 0, preview: boolean = false, incognito: boolean = false) {
    this.shelf = shelf
    this.book = book
    const old = readRecord(shelf, book.id)
    this.preview = preview
    this.privateMode = incognito || !shelf.settings.history
    this.pendingNewRun = old.completedRun
    this.page = boundPage(page || (old.completedRun ? 1 : old.page), book.count)
    this.fraction = this.page === old.page && !preview ? old.fraction : 0
  }

  writable(): boolean {
    return !this.privateMode && !this.preview && this.shelf.settings.history
  }

  // 在详情中打开页面始终是临时预览。明确开始后，隐私开关仍优先。
  confirm(now: number = Date.now()): boolean {
    this.looking = false
    this.preview = false
    this.backPage = 0
    this.lastSequential = 0
    this.runStart = 0
    this.runEnd = 0
    return this.save(now)
  }

  save(now: number = Date.now()): boolean {
    if (this.looking || !this.writable()) return false
    const r = editRecord(this.shelf, this.book)
    r.furthestPage = Math.max(r.furthestPage ?? 0, r.page, this.page)
    r.page = this.page
    r.fraction = this.fraction
    r.lastRead = now
    if (this.pendingNewRun) {
      r.completedRun = false
      this.pendingNewRun = false
    }
    if (this.lastTick > 0) r.seconds += clamp((now - this.lastTick) / 1000, 0, 90)
    this.lastTick = now
    return true
  }

  jump(page: number, now: number = Date.now()): boolean {
    const target = boundPage(page, this.book.count)
    if (target !== this.page) this.backPage = this.page
    this.page = target
    this.fraction = 0
    this.lastSequential = 0
    this.runStart = 0
    this.runEnd = 0
    return this.save(now)
  }

  travel(target: number, plan: PagePlan, now: number = Date.now()): boolean {
    if (target === this.page || target < 1 || target > this.book.count) return false
    this.looking = false
    this.backPage = 0
    const prior = this.page
    const forward = plan.neighbor(prior, 1) === target
    const backward = plan.neighbor(prior, -1) === target
    if (!forward && !backward) return this.jump(target, now)
    this.page = target
    this.fraction = 0
    this.lastSequential = forward ? target : 0
    if (!this.save(now)) return false
    const r = editRecord(this.shelf, this.book)
    if (this.shelf.settings.learn) {
      const observed = plan.visible(prior).concat(plan.visible(target))
      const low = Math.min(...observed)
      const high = Math.max(...observed)
      if (!this.runStart || low > this.runEnd + 1 || high < this.runStart - 1) {
        this.runStart = low
        this.runEnd = high
        this.learnRange(r,now)
      } else if (low < this.runStart || high > this.runEnd) {
        this.runStart = Math.min(this.runStart,low)
        this.runEnd = Math.max(this.runEnd,high)
        this.learnRange(r,now)
      }
    }
    // 末页只是双页中的另一半时，继续向前翻或手动标记才算读完。
    if (forward && target === this.book.count && plan.visible(target).length === 1) {
      r.finishedAt = now
      r.completedRun = true
    }
    return true
  }

  private learnRange(r:ReadingRecord,now:number):void {
    const count = this.book.count
    if (count < 2) return
    const share = Math.min(1,(this.runEnd - this.runStart + 1) / count)
    if (share >= 0.25 && share >= (r.learned ?? 0)) {
      r.learned = share
      r.evidenceAt = now
    }
  }

  reachEnd(plan: PagePlan, now: number = Date.now()): boolean {
    if (!this.writable() || this.lastSequential !== this.page || !plan.visible(this.page).includes(this.book.count)) return false
    const r = editRecord(this.shelf, this.book)
    if (r.completedRun) return false
    r.completedRun = true
    r.finishedAt = now
    return true
  }
}

export function markFinished(record: ReadingRecord, flag: boolean, now: number = Date.now()): void {
  record.finishedAt = flag ? now : 0
  record.completedRun = flag
}

export function readingSignal(r: ReadingRecord, count: number, now: number): number {
  if (count < 2 || r.evidenceAt <= 0) return 0
  const share = r.learned ?? r.evidence.length / count
  if (!(share >= 0.25)) return 0
  return Math.min(1,share) * Math.pow(0.5, Math.max(0, now - r.evidenceAt) / (14 * 86400000))
}
