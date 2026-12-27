import { dialogueRun, rememberDialogue, validReply } from './Dialogue'
import { ReaderOptions } from '../core/Models'
import { Scan, Line } from './Lettering'
import { language, blockLanguages, sourceLabel, chinese } from './Language'

export interface VisionIO {
  contextual?: boolean
  scan(page: number, active: () => boolean, embedded: boolean): Promise<Scan>
  available(): boolean
  convert(target: string, text: string, active: () => boolean): Promise<string>
  translate(target: string, text: string, active: () => boolean): Promise<string>
  interrupt(): void
  release(): void
}

export class PageText {
  page: number
  phase: string
  source: string = ''
  needsModel: boolean = false
  target: string = ''
  scan?: Scan
  replies: Map<number, string> = new Map<number, string>()
  done: number = 0
  failed: number = 0
  issue: string = ''
  key: string = ''

  constructor(page: number, phase: string) {
    this.page = page
    this.phase = phase
  }
  busy(): boolean {
    return this.phase === 'queued' || this.phase === 'scan' || this.phase === 'translating'
  }
  snapshot(): PageText {
    const p = new PageText(this.page, this.phase)
    p.source = this.source
    p.needsModel = this.needsModel
    p.target = this.target
    p.scan = this.scan
    p.replies = new Map<number,string>(this.replies)
    p.done = this.done
    p.failed = this.failed
    p.issue = this.issue
    p.key = this.key
    return p
  }
}

export function stateText(p: PageText): string {
  const count = p.scan?.blocks.length ?? 0
  if (p.phase === 'queued') return '等待识别'
  if (p.phase === 'scan') return '正在提取文字'
  if (p.phase === 'empty') return '未识别到可用文字'
  if (p.phase === 'text') return '已提取 ' + count + ' 处文字'
  if (p.phase === 'missing') return p.replies.size ? '部分原文需要离线模型' : '需要导入离线模型'
  if (p.phase === 'same') return '原文与目标语言相同'
  if (p.phase === 'translating') return '翻译中  ' + p.done + ' / ' + count
  if (p.phase === 'paused') return '已停止翻译'
  if (p.phase === 'partial') return '已翻译 ' + p.replies.size + ' 处，' + p.failed + ' 处未完成'
  if (p.phase === 'done') return p.replies.size > 0 ? '译文对照 · ' + p.replies.size + ' 处' : '译文与原文相同'
  if (p.phase === 'error') return p.issue || '本页处理失败'
  return ''
}

function reason(message: string, scanning: boolean): string {
  if (message === 'unsupported') return '当前系统的文字识别不可用'
  if (message === 'imageSize') return '图片尺寸不适合识别'
  if (message === 'page') return '无法读取原图，请检查下载状态'
  if (message === 'model' || message === 'digest') return '离线模型不可用，请重新导入'
  if (message === 'timeout') return '本次翻译超时'
  if (message === 'length') return '部分文字过长，已保留原文'
  return scanning ? '无法识别本页，请重试' : '离线翻译失败，请重试'
}

class Request {
  page: number
  translate: boolean
  fresh: boolean
  constructor(page: number, translate: boolean, fresh: boolean = false) {
    this.page = page
    this.translate = translate
    this.fresh = fresh
  }
}

// One queue per open book. Only the selected pages are admitted. No disk persistence.
export class TextQueue {
  private io: VisionIO
  private output: (items: PageText[]) => void
  private hint: string
  private pages: number[] = []
  private selected: string = 'auto'
  private target: string = 'zh'
  private embedded: boolean = false
  private automatic: boolean = false
  private token: number = 0
  private timer: number = -1
  private tail: Promise<void> = Promise.resolve()
  private cache: Map<number,PageText> = new Map<number,PageText>()
  private current: Map<number,PageText> = new Map<number,PageText>()
  private dormant: boolean = false
  private disposed: boolean = false

  constructor(io: VisionIO, hint: string, output: (items: PageText[]) => void) {
    this.io = io
    this.hint = hint
    this.output = output
  }

  private key(): string { return this.selected + '|' + this.target }
  private emit(): void {
    if (this.disposed || this.dormant) return
    const list: PageText[] = []
    for (const n of this.pages) {
      const p = this.current.get(n)
      if (p) list.push(p.snapshot())
    }
    this.output(list)
  }
  private keep(p: PageText): void {
    if (!p.scan) return
    this.cache.delete(p.page)
    this.cache.set(p.page, p.snapshot())
    if (this.cache.size > 24) this.cache.delete(Array.from(this.cache.keys())[0])
  }
  private stop(): void {
    clearTimeout(this.timer)
    this.timer = -1
    this.token++
    this.io.interrupt()
  }
  private start(requests: Request[], delay: number): void {
    if (this.disposed || this.dormant) return
    this.stop()
    const expected = this.token
    this.current.clear()
    for (const r of requests) {
      if (r.fresh) this.cache.delete(r.page)
      const old = this.cache.get(r.page)
      let p = new PageText(r.page,'queued')
      if (old && old.key === this.key() && !r.fresh && (!r.translate ||
        old.phase === 'done' || old.phase === 'same' || old.phase === 'empty')) {
        p = old.snapshot()
        this.keep(p)
      } else if (old?.scan) {
        p.scan = old.scan
      }
      this.current.set(r.page,p)
    }
    this.emit()
    if (requests.length === 0) return
    const run = (): void => {
      this.timer = -1
      this.tail = this.tail.then(async () => {
        for (const request of requests) {
          if (this.token !== expected || this.disposed || this.dormant) break
          const p = this.current.get(request.page)
          if (p?.phase === 'queued') await this.perform(request, p, expected)
        }
      }).catch(() => {})
    }
    if (delay) this.timer = setTimeout(run, delay)
    else run()
  }

  private async perform(r: Request, p: PageText, expected: number): Promise<void> {
    const active = (): boolean => this.token === expected && !this.disposed && !this.dormant
    p.key = this.key()
    try {
      if (!p.scan) {
        p.phase = 'scan'
        this.emit()
        const scan = await this.io.scan(p.page, active, this.embedded)
        if (!active()) return
        p.scan = scan
      }
      const blocks = p.scan.blocks
      const sources = blockLanguages(blocks,this.selected,this.hint)
      p.source = sourceLabel(sources)
      p.target = this.target
      p.phase = blocks.length ? 'text' : 'empty'
      this.keep(p)
      if (blocks.length === 0 || !r.translate) return
      // A mixed page may contain unchanged, script-converted and fully translated lines.
      const operations = sources.map((source: string): string => {
        if (chinese(source) && chinese(p.target) && this.selected === 'auto') return 'convert'
        if (source === p.target) return 'keep'
        return chinese(source) && chinese(p.target) ? 'convert' : 'translate'
      })
      if (operations.every((op: string) => op === 'keep')) {
        p.phase = 'same'
        return
      }
      const needsInference = operations.includes('translate')
      p.needsModel = needsInference && !this.io.available()
      if (p.needsModel && !operations.includes('convert')) {
        p.phase = 'missing'
        return
      }
      p.phase = 'translating'
      this.emit()
      const known = new Map<string,string>()
      let attempted = 0
      for (let i = 0; i < blocks.length; i++) {
        if (!active()) return
        const text = blocks[i].text
        if (operations[i] === 'keep' || (operations[i] === 'translate' && p.needsModel)) {
          p.done++
          continue
        }
        const script = operations[i] === 'convert'
        try {
          if (!script && this.io.contextual && i >= attempted && !known.has(text)) {
            const run = dialogueRun(i,blocks,sources,known)
            attempted = i + run.length
            if (run.length > 1) {
              try {
                const result = await this.io.translate(p.target,run.join('\n'),active)
                if (!active()) return
                rememberDialogue(run,result,p.target,known)
              } catch (e) {
                if (!active()) return
                const code = (e as Error).message
                if (!['length','invalid'].includes(code)) throw new Error(code)
              }
            }
          }
          let reply = known.get(text)
          if (reply === undefined) {
            reply = script ? await this.io.convert(p.target, text, active) :
              await this.io.translate(p.target, text, active)
            if (!active()) return
            reply = reply.trim()
            if (!validReply(reply)) throw new Error('invalid')
            known.set(text, reply)
          }
          if (reply !== text) p.replies.set(i, reply)
        } catch (e) {
          if (!active()) return
          const msg = (e as Error).message
          p.failed++
          p.issue = reason(msg, false)
          if (!['length','timeout','invalid'].includes(msg) || p.failed >= 3) {
            p.failed += blocks.length - i - 1
            break
          }
        }
        p.done++
        if (!script && i + 1 < blocks.length) this.emit()
      }
      if (p.failed) p.phase = p.replies.size ? 'partial' : 'error'
      else if (p.needsModel) p.phase = 'missing'
      else p.phase = !needsInference && !p.replies.size ? 'same' : 'done'
    } catch (e) {
      if (!active()) return
      p.issue = reason((e as Error).message, !p.scan)
      p.phase = 'error'
    } finally {
      if (active()) {
        this.keep(p)
        this.emit()
      }
    }
  }

  show(pages: number[], options: ReaderOptions, delay: number = 300, force: boolean = false): void {
    const next = Array.from(new Set<number>(pages.filter((p: number) => Number.isInteger(p) && p > 0))).slice(0,6)
    const selected = language(options.sourceLang)
    const target = language(options.targetLang, 'zh')
    const automatic = options.autoTranslate === true
    const embedded = options.embeddedOCR === true
    if (this.embedded !== embedded) {
      this.embedded = embedded
      this.cache.clear()
      force = true
    }
    if (!force && this.pages.join(',') === next.join(',') && this.selected === selected &&
      this.target === target && this.automatic === automatic) return
    this.pages = next
    this.selected = selected
    this.target = target
    this.automatic = automatic
    this.start(automatic ? this.pages.map((n: number) => new Request(n, true)) : [], delay)
    if (!automatic) this.io.release()
  }

  request(page: number, translate: boolean, fresh: boolean = false): void {
    if (!this.pages.includes(page)) return
    const p = this.current.get(page)
    if (!fresh && p && ((!translate && (p.scan || p.busy())) ||
      (translate && ['done','translating','same','empty'].includes(p.phase)))) return
    const requests = [new Request(page, translate, fresh)]
    for (const n of this.pages) {
      if (n !== page && (this.automatic || this.current.has(n))) requests.push(new Request(n, this.automatic || !!this.current.get(n)?.replies.size))
    }
    this.start(requests, 0)
  }

  cancel(): void {
    this.stop()
    this.current.forEach((p: PageText) => {
      if (p.busy()) p.phase = 'paused'
    })
    this.emit()
  }

  suspend(): void {
    this.dormant = true
    this.stop()
    this.current.clear()
    this.cache.clear()
    this.io.release()
    if (!this.disposed) this.output([])
  }

  resume(): void {
    if (!this.dormant || this.disposed) return
    this.dormant = false
    this.start(this.automatic ? this.pages.map((n: number) => new Request(n, true)) : [], 300)
  }

  dispose(): void {
    this.disposed = true
    this.suspend()
  }

  async settled(): Promise<void> { await this.tail }
  cachedPages(): number { return this.cache.size }
}
