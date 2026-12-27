// 实况只接受本地定义的三种文件操作，不允许传入书名、URI、封面和账号。
export enum ActivityKind {
  Download = 0,
  Import = 1,
  Export = 2
}

export interface Indicator {
  open(percent: number): Promise<boolean>
  change(percent: number): Promise<void>
  close(percent: number): Promise<void>
}

export function permittedActivity(kind: number, enabled: boolean, manual: boolean, privateMode: boolean): boolean {
  return enabled && manual && !privateMode &&
    (kind === ActivityKind.Download || kind === ActivityKind.Import || kind === ActivityKind.Export)
}

export function combinedProgress(index: number, count: number, n: number, total: number): number {
  if (!Number.isSafeInteger(index) || !Number.isSafeInteger(count) || index < 0 || index >= count ||
    !(total > 0) || !(n >= 0) || !Number.isFinite(n) || !Number.isFinite(total)) return -1
  return Math.min(100,Math.floor(100 * (index + Math.min(1,n / total)) / count))
}

export class ProgressLane {
  private adapter?: Indicator
  private active: boolean = false
  private last: number = -1
  private latest: number = -1
  private timer: number = -1
  private inflight: Promise<void> = Promise.resolve()
  private due: number = 0
  private openingDelay: number
  private interval: number
  private sent: number = -1
  private exhausted: boolean = false

  constructor(openingDelay: number = 1500, interval: number = 2000) {
    this.openingDelay = openingDelay
    this.interval = interval
  }

  begin(record: Indicator): void {
    this.end(false)
    this.adapter = record
    this.due = Date.now() + this.openingDelay
    this.latest = -1
    this.last = -1
    this.sent = -1
    this.active = false
    this.exhausted = false
  }

  report(percent: number): void {
    if (!this.adapter || this.exhausted || !Number.isFinite(percent) || percent < 0) return
    const value = Math.min(99,Math.floor(percent))
    if (value <= this.latest) return
    this.latest = value
    this.schedule()
  }

  private schedule(): void {
    if (this.timer >= 0 || this.exhausted || !this.adapter || this.latest === this.sent) return
    this.timer = setTimeout(() => {
      this.timer = -1
      const record = this.adapter
      if (!record) return
      this.sent = this.latest
      this.due = Date.now() + this.interval
      this.inflight = this.inflight.then(async () => {
        if (record !== this.adapter || this.exhausted || this.last === this.latest) return
        const pct = this.latest
        this.last = pct
        try {
          if (!this.active) {
            const opened = await record.open(pct)
            if (this.adapter !== record) {
              if (opened) await record.close(pct)
              return
            }
            this.active = opened
            this.exhausted = !opened
          } else {
            await record.change(pct)
          }
        } catch (_) {
          if (this.adapter === record) this.exhausted = true
        }
      })
    },Math.max(0,this.due - Date.now()))
  }

  end(success: boolean): Promise<void> {
    clearTimeout(this.timer)
    this.timer = -1
    const record = this.adapter
    const wasOpen = this.active
    const value = success ? 100 : Math.max(0,this.latest)
    this.adapter = undefined
    this.active = false
    if (record && wasOpen) {
      this.inflight = this.inflight.then(async () => {
        try { await record.close(value) } catch (_) {}
      })
    }
    return this.inflight
  }
}
