import { ActivityKind } from '../core/Activity'
import { fileIo as fs } from '@kit.CoreFileKit'
import { Book, Transfer, editRecord, isLocal, mergeBook } from '../core/Models'
import { SiteError, problem } from '../net/Policy'
import { BookImport, ImportJob } from '../storage/BookWorker'
import { discardFile, exists } from '../storage/Files'
import { marker } from '../net/Incoming'
import { errorLabel } from './FeedState'
import type { LibraryModel } from './LibraryModel'

export function transferLabel(state: string): string {
  if (state === 'queued') return '等待中'
  if (state === 'running') return '正在下载'
  if (state === 'paused') return '已暂停'
  if (state === 'checking') return '校验书页'
  if (state === 'failed') return '未完成'
  return '可离线阅读'
}

@ObservedV2
export class Downloads {
  private vm: LibraryModel
  private manual: Set<string> = new Set<string>()
  private paused: boolean = false
  private removing: boolean = false
  private processor: BookImport = new BookImport()
  private timer: number = -1
  @Trace active: string = ''
  @Trace progress: number = 0
  @Trace received: number = 0
  @Trace total: number = 0
  @Trace stage: string = ''
  @Trace rows: Transfer[] = []
  @Trace completed: Book[] = []

  constructor(vm: LibraryModel) {
    this.vm = vm
  }

  bind(): void {
    this.manual.clear()
    clearTimeout(this.timer)
    this.refresh()
    this.schedule()
  }

  refresh(): void {
    this.rows = this.vm.shelf.transfers.slice()
    this.completed = Object.values(this.vm.shelf.titles).filter((item:Book) => item.downloaded)
      .sort((a: Book,b: Book) => b.added - a.added)
  }

  queued(id: string): boolean {
    return this.rows.some((t:Transfer) => t.id === id)
  }

  queue(book: Book): void {
    if (isLocal(book) || !this.vm.web.requireAccount()) return
    if (book.downloaded || this.queued(book.id)) {
      this.vm.tab(3)
      return
    }
    const t = new Transfer()
    t.id = book.id
    this.manual.add(t.id)
    this.vm.shelf.titles[t.id] = mergeBook(this.vm.shelf.titles[t.id],book)
    this.vm.shelf.transfers.push(t)
    this.save()
    this.vm.toast('已加入下载队列')
    this.schedule()
  }

  pause(item: Transfer): void {
    this.manual.delete(item.id)
    if (this.active === item.id) {
      this.vm.live.finish(ActivityKind.Download,false)
      this.vm.live.release(false)
      this.paused = true
      if (item.state === 'checking') this.processor.cancel()
    } else {
      item.state = 'paused'
      this.save()
    }
  }

  resume(item: Transfer): void {
    if (item.id === this.active || !this.vm.web.requireAccount()) return
    this.manual.add(item.id)
    item.state = 'queued'
    item.message = ''
    this.save()
    this.schedule()
  }

  all(start: boolean): void {
    if (start && !this.vm.web.requireAccount()) return
    for (const t of this.vm.shelf.transfers) {
      if (t.id === this.active) {
        if (!start) this.pause(t)
      } else if (start || t.state === 'queued') {
        if (start) this.manual.add(t.id)
        else this.manual.delete(t.id)
        t.state = start ? 'queued' : 'paused'
        t.message = ''
      }
    }
    this.save()
    if (start) this.schedule()
  }

  async remove(item: Transfer): Promise<void> {
    if (!this.vm.ui) return
    const gen = this.vm.web.generation
    try {
      const choice = await this.vm.ui.getPromptAction().showDialog({
        title:'取消下载？',message:'本次任务的未完成文件将被移除，已下载完成的作品不受影响。',
        buttons:[{text:'保留',color:'#8A8A8D'},{text:'取消下载',color:'#ED2B50'}]
      })
      if (choice.index !== 1 || gen !== this.vm.web.generation || !this.queued(item.id)) return
      if (item.id === this.active) {
        this.removing = true
        this.pause(item)
      } else {
        this.drop(item)
        this.save()
      }
    } catch (_) {}
  }

  private path(item: Transfer): string {
    if (!/^[1-9]\d{0,10}$/.test(item.id)) throw problem(422)
    return this.vm.store.root + '/partial/' + item.id + '.partial'
  }

  private drop(item: Transfer): void {
    this.manual.delete(item.id)
    const path = this.path(item)
    this.vm.shelf.transfers = this.vm.shelf.transfers.filter((t:Transfer) => t.id !== item.id)
    for (const suffix of ['','.info','.ready','.segment']) discardFile(path + suffix)
  }

  prioritize(item: Transfer): void {
    const queue = this.vm.shelf.transfers
    const index = queue.findIndex((t:Transfer) => t.id === item.id && t.state === 'queued')
    const first = queue.findIndex((t:Transfer) => t.state === 'queued')
    if (index <= first || first < 0) return
    queue.splice(first,0,queue.splice(index,1)[0])
    this.save()
    this.schedule()
  }

  private save(): void {
    this.refresh()
    this.vm.persist()
  }

  schedule(): void {
    clearTimeout(this.timer)
    if (!this.active && this.vm.web.api?.signed && this.vm.shelf.transfers.some((t:Transfer) => t.state === 'queued')) {
      const wait = Math.max(100,this.vm.web.rate.until - Date.now() + 50)
      this.timer = setTimeout(() => { this.next() },wait)
    }
  }

  private async next(): Promise<void> {
    const api = this.vm.web.api
    if (!api?.signed || this.active) return
    const item = this.vm.shelf.transfers.find((t:Transfer) => t.state === 'queued')
    if (!item) return
    const book = this.vm.shelf.titles[item.id]
    const generation = this.vm.web.generation
    this.paused = false
    this.removing = false
    this.active = item.id
    this.stage = 'running'
    this.received = item.bytes
    this.total = item.size
    this.progress = 0
    item.state = 'running'
    this.save()
    let path = ''
    let activated = false
    let success = false
    try {
      if (!book || book.downloaded) throw new Error('请检查书目状态')
      path = this.path(item)
      const ready = path + '.ready'
      if (!exists(ready)) {
        const data = marker(path)
        await api.download(book.id,path,data.offset,data.validator,
          () => this.paused || this.vm.web.generation !== generation,
          (bytes:number,total:number) => {
            if (generation !== this.vm.web.generation || this.paused) return
            if (!activated && this.manual.has(item.id) && !this.vm.incognito) {
              activated = true
              this.vm.live.network(this.vm.context,this.vm.shelf.settings.backgroundDownloads !== false)
              this.vm.live.begin(ActivityKind.Download,this.vm.shelf.settings.liveTransfers !== false,true,false)
            }
            this.received = bytes
            this.total = total
            this.progress = total > 0 ? Math.min(100,Math.floor(100 * bytes / total)) : 0
            if (activated) {
              this.vm.live.transferred(this.progress)
              if (total > 0) this.vm.live.progress(ActivityKind.Download,Math.floor(this.progress * 0.9))
            }
            item.bytes = bytes
            item.size = total
          })
        if (this.paused || this.vm.web.generation !== generation) throw problem(499)
        this.vm.live.release(true)
        this.publishPartial(path,ready)
      }
      item.state = 'checking'
      this.stage = 'checking'
      this.progress = 0
      this.save()
      const job = new ImportJob()
      job.root = this.vm.store.root
      job.source = ready
      job.site = book
      const installed = await this.processor.run(job,(n:number,total:number) => {
        this.progress = Math.floor(100 * n / total)
        if (activated) this.vm.live.progress(ActivityKind.Download,90 + Math.floor(this.progress / 10))
      })
      if (generation !== this.vm.web.generation) return
      this.vm.shelf.titles[book.id] = installed
      editRecord(this.vm.shelf,installed).wasDownloaded = true
      if (this.vm.selected.id === installed.id) {
        this.vm.selected = installed
        this.vm.selectedPages = this.vm.store.index(installed)
      }
      this.drop(item)
      success = true
      this.vm.toast('已下载，可离线阅读')
    } catch (error) {
      if (generation !== this.vm.web.generation) return
      const e = error as Error
      if (this.removing) {
        this.drop(item)
      } else {
        item.state = this.paused ? 'paused' : 'failed'
        item.message = this.paused ? '' : errorLabel(e)
        if (error instanceof SiteError && error.status === 416 && path) {
          discardFile(path + '.info')
          item.message = '续传内容有变化，重试时将重新下载'
          item.bytes = 0
        }
        if (this.stage === 'checking' && path && !this.paused && !item.message.includes('空间')) {
          discardFile(path + '.ready')
        }
      }
    } finally {
      this.manual.delete(item.id)
      this.vm.live.release(false)
      this.vm.live.finish(ActivityKind.Download,success)
      this.active = ''
      this.stage = ''
      if (generation === this.vm.web.generation) {
        this.save()
        this.schedule()
      }
    }
  }

  private publishPartial(path:string,ready:string): void {
    fs.renameSync(path,ready)
  }
}
