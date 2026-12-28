import type { common } from '@kit.AbilityKit'
import { hilog } from '@kit.PerformanceAnalysisKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import { BusinessError } from '@kit.BasicServicesKit'

// Ability 早于首个 UI 实例创建。这里不能使用 @ObservedV2、AppStorage 或构造任何页面。
export enum Step {
  Window = '01',
  Launch = '02',
  Page = '03',
  Model = '04',
  Context = '05',
  Store = '06',
  Bind = '07',
  Home = '08',
  Web = '09',
  Device = '10',
  Resume = '11',
  Ready = '12'
}

function log(value: string, failure: boolean = false): void {
  try {
    if (failure) hilog.error(0x1011, 'NHBoot', '%{public}s', value)
    else hilog.info(0x1011, 'NHBoot', '%{public}s', value)
  } catch (_) {}
}

// 反馈仅含枚举和系统错误号。禁止拼入异常消息、路径、Want 或账号内容。
export function diagnostic(step: Step, error?: Error): string {
  const code = (error as BusinessError | undefined)?.code
  let part = ''
  if (typeof code === 'number' && Number.isInteger(code) && Math.abs(code) <= 2147483647) {
    part = '-E' + code
  } else if (error instanceof TypeError) part = '-TYPE'
  else if (error instanceof RangeError) part = '-RANGE'
  else if (error instanceof ReferenceError) part = '-REF'
  const result = 'B10-' + step + part
  log(result, true)
  return result
}

export class Life {
  host?: common.UIAbilityContext
  foreground: boolean = true
  resumeToken: string = ''
  visibility?: (visible: boolean) => void
  downloadsRequested: boolean = false
  onDownload?: () => void
  memoryWarning?: () => void
  localStart: boolean = false
  report: string = ''
  private path: string = ''
  private timer: number = -1
  private writing: boolean = false
  private ready: boolean = false
  private exit: number = 0

  create(reason: number): void {
    this.exit = Number.isInteger(reason) && reason >= 0 && reason <= 10 ? reason : 0
    this.host = undefined
    this.foreground = true
    this.resumeToken = ''
    this.downloadsRequested = false
    this.localStart = false
    this.report = ''
    this.visibility = undefined
    this.onDownload = undefined
    this.memoryWarning = undefined
    this.stopTimer()
    this.path = ''
    this.writing = false
    this.ready = false
    log('B10-create-X' + this.exit)
  }

  // 仅在应用缓存写 2 位阶段编号。不能写入时也允许正常启动。
  begin(cache: string): void {
    this.stopTimer()
    this.path = cache ? cache + '/nhshelf-boot-10.step' : ''
    let previous = ''
    if (this.path) {
      try {
        if (fs.accessSync(this.path) && fs.statSync(this.path).size === 2) {
          const value = fs.readTextSync(this.path)
          if (/^(0[1-9]|1[0-2])$/.test(value)) previous = value
        }
      } catch (_) {}
    }
    // 正常结束、升级和用户主动停止不判为启动中断。
    if (previous && this.exit !== 2 && this.exit !== 8 && this.exit !== 9) {
      this.report = 'B10-' + previous + '-X' + this.exit
    } else if (!previous && (this.exit === 3 || this.exit === 4 || this.exit === 5)) {
      this.report = 'B10-X' + this.exit
    }
    this.exit = 0
    this.writing = true
    this.ready = false
    if (!this.report) this.mark(Step.Window)
    else log(this.report, true)
  }

  mark(step: Step): void {
    if (!this.writing) return
    log('B10-' + step)
    if (!this.path) return
    try {
      const file = fs.openSync(this.path, fs.OpenMode.WRITE_ONLY | fs.OpenMode.CREATE | fs.OpenMode.TRUNC)
      try { fs.writeSync(file.fd, step) }
      finally { fs.closeSync(file) }
    } catch (_) {}
  }

  attempt(local: boolean): void {
    this.stopTimer()
    this.report = ''
    this.localStart = local
    this.ready = false
    this.writing = true
    this.mark(Step.Page)
  }

  private stopTimer(): void {
    if (this.timer >= 0) clearTimeout(this.timer)
    this.timer = -1
  }

  clear(): void {
    this.stopTimer()
    if (this.writing && this.path) {
      try { if (fs.accessSync(this.path)) fs.unlinkSync(this.path) } catch (_) {}
    }
    this.writing = false
  }

  settled(): void {
    if (!this.writing || this.ready) return
    this.ready = true
    this.mark(Step.Ready)
    this.stopTimer()
    this.timer = setTimeout(() => this.clear(), 4000)
  }

  visible(value: boolean): void {
    if (this.foreground === value) return
    this.foreground = value
    if (!value && this.ready) this.clear()
    try { this.visibility?.(value) } catch (e) { diagnostic(Step.Home, e as Error) }
  }

  detached(): void {
    this.host = undefined
    this.clear()
    this.report = ''
    this.visibility = undefined
    this.onDownload = undefined
    this.memoryWarning = undefined
    this.localStart = false
  }
}

const session: Life = new Life()
export function life(): Life {
  return session
}
