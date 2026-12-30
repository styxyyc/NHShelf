import { diagnostic, Step, life } from './Lifecycle'
import { VolumeModel } from './VolumeModel'
import { ExploreModel } from './ExploreModel'
import { forget } from '../explore/Flow'
import { ReadingWindow } from './ReadingWindow'
import { readFrame } from '../core/ReadBeacon'
import { LiveTransfers } from './LiveTransfers'
import { ActivityKind, combinedProgress } from '../core/Activity'
import { Device } from './Device'
import { Downloads } from './Downloads'
import { OnlineModel } from './OnlineModel'
import { common, ConfigurationConstant } from '@kit.AbilityKit'
import { picker } from '@kit.CoreFileKit'
import { UIContext } from '@kit.ArkUI'
import { SmartRule, BookList, Book, Page, ReadingRecord, readRecord, editRecord, inSection, Shelf, ReaderOptions, Preset,
  Follow, SECTIONS, ACCENTS, setMarked, withoutId, clamp, isLocal, readableOffline } from '../core/Models'
import { ReadingSession, continueAction, markFinished } from '../core/Reading'
import { LibraryStore } from '../storage/LibraryStore'
import { MediaCache } from '../storage/MediaCache'
import { BookImport, ImportJob, exportArchive } from '../storage/BookWorker'
import { folderFor, discardDir } from '../storage/Files'

export function issue(error: Error, fallback: string): string {
  const msg = error?.message ?? ''
  // SDK 错误可能含有 URL、文件路径、请求或第三方响应，只显示应用生成的中文消息。
  return msg.length < 110 && /^[\u3400-\u9fff0-9a-zA-Z ，。/、：…（）·%+-]+$/.test(msg) &&
    /[\u3400-\u9fff]/.test(msg) && !msg.includes('/') ? msg : fallback
}

@ObservedV2
export class LibraryModel {
  web: OnlineModel = new OnlineModel(this)
  downloads: Downloads = new Downloads(this)
  device: Device = new Device()
  live: LiveTransfers = new LiveTransfers()
  bookmarkWindow: ReadingWindow = new ReadingWindow()
  explore: ExploreModel = new ExploreModel(this)
  volumes: VolumeModel = new VolumeModel(this)
  @Trace onScreen: boolean = true
  @Trace backupActive:boolean = false
  cancelBackup?:() => void
  store: LibraryStore = new LibraryStore()
  media: MediaCache = new MediaCache(this.store)
  ui?: UIContext
  context?: common.UIAbilityContext
  importer: BookImport = new BookImport()
  @Trace revision: number = 0
  @Trace activeTab: number = 0
  @Trace screen: string = 'home'
  @Trace selected: Book = new Book()
  @Trace selectedPages: Page[] = []
  onReaderBack?: () => boolean
  onReaderVisibility?: (visible: boolean) => void
  onTranslationModelChanged?: () => void
  @Trace reader?: ReadingSession
  @Trace pages: Page[] = []
  @Trace routeToken: number = 0
  @Trace busy: string = ''
  @Trace failed: string = ''
  @Trace accent: string = ACCENTS[0]
  @Trace section: number = 0
  @Trace sort: number = 0
  smartRule: SmartRule = new SmartRule()
  @Trace filter: string = ''
  @Trace grid: Book[] = []
  @Trace current: Book[] = []
  @Trace importing: boolean = false
  @Trace percent: number = 0
  @Trace incognito: boolean = false
  @Trace wide: boolean = false
  @Trace width: number = 390
  @Trace height: number = 800
  @Trace privateReader: boolean = false
  @Trace booted: boolean = false
  @Trace memoryGeneration: number = 0
  private backSteps: string[] = []
  private details: Book[] = []
  private interrupted: boolean = false

  // 白色按钮文字需要比进度条更深的底色。保留用户手选的配色。
  get primaryFill(): string { return this.accent === ACCENTS[0] ? '#C92345' : this.accent }

  @Trace sidebar: boolean = false
  get topTabs(): boolean {
    return this.wide && this.width >= 800 && this.height >= 510 && !this.sidebar && !this.shelf.settings.barOnRight
  }

  get shelf(): Shelf {
    if (this.revision < 0) throw new Error('书库不可用')
    return this.store.shelf
  }

  toast(text: string): void {
    try {
      this.ui?.getPromptAction().showToast({message: text, duration: 2300})
    } catch (_) {}
  }

  private starting: boolean = false
  private afterMount: number = -1
  private serviceStarted: boolean = false
  private pendingResume: string = ''
  private localStart: boolean = false

  start(ui: UIContext, token: string = '', local: boolean = false): void {
    if (this.booted || this.starting) return
    this.starting = true
    this.failed = ''
    this.localStart = local
    let step = Step.Context
    try {
      life().mark(step)
      const host = life().host
      const context = host?.filesDir && host.cacheDir ? host :
        ui.getHostContext() as common.UIAbilityContext | undefined
      if (!context || !context.filesDir || !context.cacheDir) throw new Error('暂时无法访问应用目录')
      this.ui = ui
      this.context = context
      step = Step.Store
      life().mark(step)
      this.store.initialize(context.filesDir, context.cacheDir)
      step = Step.Bind
      life().mark(step)
      this.bindShelf(false)
      this.web.prepareLocal(local)
      if (local) {
        this.activeTab = 2
        this.section = 3
        this.update()
      }
      this.pendingResume = local ? '' : token
      life().mark(Step.Home)
      // 所有构建页面必需的本机数据都已就绪。可选服务等到主界面挂载后再连接。
      this.booted = true
    } catch (e) {
      this.booted = false
      this.failed = issue(e as Error, '本机书库暂时无法打开，原始数据已保留') +
        '  ·  ' + diagnostic(step, e as Error)
      life().clear()
    } finally {
      this.starting = false
    }
  }

  mounted(): void {
    if (!this.booted || !this.context || this.serviceStarted || this.afterMount >= 0) return
    this.afterMount = setTimeout(() => {
      this.afterMount = -1
      if (!this.booted || !this.onScreen || this.serviceStarted) return
      this.serviceStarted = true
      if (!this.localStart) {
        life().mark(Step.Web)
        try {
          this.web.connectService()
        } catch (e) {
          diagnostic(Step.Web, e as Error)
          this.web.latest.loading = false
          this.web.latest.failed = '网站连接失败，可重试或打开本机书架。'
        }
        life().mark(Step.Resume)
        try {
          const resume = this.bookmarkWindow.take(this.store.root, this.shelf, this.pendingResume)
          if (resume && this.shelf.titles[resume] && this.shelf.records[resume]) {
            this.read(this.shelf.titles[resume], this.shelf.records[resume].page)
          }
        } catch (e) {
          diagnostic(Step.Resume, e as Error)
          this.toast('未能恢复上次阅读，可以从书架重新打开')
        }
        this.pendingResume = ''
        this.media.trim().catch(() => {})
      }
      if (this.store.recovered) this.toast('已使用上一份可读取的快照恢复书库')
      life().settled()
    }, 48)
  }

  bindShelf(maintenance: boolean = true): void {
    this.sidebar = false
    this.listBook = undefined
    this.batchBooks = []
    this.sectionQueries.clear()
    this.sectionOrders.clear()
    this.explore.bind()
    this.volumes.hint = ''
    this.activeTab = clamp(this.shelf.settings.startup >= 0 ? this.shelf.settings.startup : this.shelf.tab, 0, 4)
    this.sort = this.shelf.settings.shelfSort ?? 0
    this.bookmarkWindow.status = ''
    this.section = clamp(this.shelf.section, 0, SECTIONS.length - 1)
    this.accent = ACCENTS[this.shelf.settings.accent] ?? ACCENTS[0]
    this.incognito = false
    this.screen = 'home'
    this.backSteps = []
    this.details = []
    this.selected = new Book()
    this.selectedPages = []
    this.smartRule = new SmartRule()
    this.filter = ''
    if (maintenance || (!this.localStart && this.shelf.settings.theme > 0)) this.applyTheme()
    this.update()
    if (maintenance) this.media.trim().catch(() => {})
  }

  applyTheme(): void {
    const mode = this.shelf.settings.theme
    try {
      this.context?.getApplicationContext().setColorMode(mode === 1 ?
        ConfigurationConstant.ColorMode.COLOR_MODE_LIGHT : mode === 2 ?
        ConfigurationConstant.ColorMode.COLOR_MODE_DARK : ConfigurationConstant.ColorMode.COLOR_MODE_NOT_SET)
    } catch (_) {
      this.toast('当前系统未能更改主题')
    }
  }

  private coreSearch?: (fields:string, query:string, language:boolean) => boolean
  private loadingSearch:boolean = false

  update(): void {
    if (this.filter && !this.coreSearch && !this.loadingSearch) {
      this.loadingSearch = true
      import('../core/NativeShelf').then(core => {
        this.coreSearch = core.search
        if (this.filter) this.update()
      }).catch(() => { this.loadingSearch = false })
    }
    this.revision++
    this.visibleLists = this.lists().slice()
    this.grid = inSection(this.store.shelf, this.section, this.filter, this.sort, this.coreSearch)
    const active = inSection(this.store.shelf, 0)
    this.current = active.filter(b => this.record(b).continueState === 1)
      .concat(active.filter(b => !this.record(b).continueState).slice(0,8))
  }

  setContinue(book: Book, mode: number): void {
    const r = this.shelf.records[book.id]
    if (!r || this.incognito || !this.shelf.settings.history) return
    r.continueState = mode
    this.persist()
  }

  persist(refresh: boolean = true): boolean {
    if (refresh) this.update()
    else this.revision++
    try {
      this.store.save()
      return true
    } catch (_) {
      this.toast('未能保存书库，请检查剩余空间')
      return false
    }
  }

  record(book: Book): ReadingRecord {
    return readRecord(this.shelf, book.id)
  }

  navigate(screen: string): void {
    this.explore.suspend()
    if (this.screen === 'detail') this.details.push(this.selected)
    this.backSteps.push(this.screen)
    this.screen = screen
    this.routeToken++
  }

  back(): boolean {
    if (this.busy) return true
    if (this.reader) {
      if (this.onReaderBack) return this.onReaderBack()
      this.closeReader()
      return true
    }
    if (this.screen === 'home') return false
    this.routeToken++
    if (this.screen === 'browse') this.web.leaveFeed()
    if (this.screen === 'smart') this.smartRule = new SmartRule()
    if (this.screen === 'book-lists') this.batchBooks = []
    this.screen = this.backSteps.pop() ?? 'home'
    if (this.screen === 'detail') {
      const book = this.details.pop()
      if (book) this.setDetail(this.shelf.titles[book.id] ?? book)
    } else {
      this.selected = new Book()
      this.selectedPages = []
    }
    this.explore.resume()
    return true
  }

  tap(event: string): void {
    this.device.pulse(this.shelf.settings,event)
  }

  tab(index: number): void {
    if (this.activeTab !== index) this.tap('tab')
    this.backSteps = []
    this.details = []
    this.screen = 'home'
    this.selected = new Book()
    this.selectedPages = []
    this.web.resetStack()
    this.explore.suspend()
    this.activeTab = index
    this.web.onTab(index)
    this.shelf.tab = index
    this.routeToken++
    this.update()
  }

  @Trace visibleLists: BookList[] = []
  @Trace listBook: Book | undefined = undefined

  @Trace batchBooks: Book[] = []

  moveTitle(list:BookList,id:string,delta:number): void {
    const start = list.ids.indexOf(id)
    if (start < 0 || !this.lists().includes(list)) return
    const target = clamp(start+Math.round(delta),0,list.ids.length-1)
    if (target === start) return
    list.ids.splice(start,1)
    list.ids.splice(target,0,id)
    this.persist()
  }

  addBatch(list:BookList): void {
    if (!this.lists().includes(list)) return
    const ids = new Set<string>(list.ids)
    const before = ids.size
    for (const b of this.batchBooks) {
      if (this.shelf.titles[b.id]) ids.add(b.id)
    }
    list.ids = Array.from(ids)
    if (this.persist()) {
      this.toast('已加入 ' + (ids.size-before) + ' 本，跳过重复作品')
      this.batchBooks = []
      this.back()
    }
  }

  openLists(book?: Book, batch:Book[] = []): void {
    this.batchBooks = batch
    this.listBook = book
    this.navigate('book-lists')
  }

  lists(): BookList[] {
    return this.shelf.bookLists ?? []
  }

  nameList(text: string, previous: string = ''): boolean {
    const name = text.trim()
    if (!name || name.length > 36 || this.lists().some(v => v.name === name)) {
      this.toast('请输入不重复的书单名')
      return false
    }
    const item = this.lists().find(v => v.name === previous)
    if (item) item.name = name
    else {
      const list = new BookList(name)
      if (this.listBook) {
        editRecord(this.shelf,this.listBook)
        list.ids.push(this.listBook.id)
      }
      if (this.batchBooks.length) list.ids = this.batchBooks.map(b => b.id)
      this.shelf.bookLists = [list].concat(this.lists())
    }
    return this.persist()
  }

  changeList(list: BookList, book: Book): void {
    if (!this.lists().includes(list)) return
    if (list.ids.includes(book.id)) list.ids = list.ids.filter(id => id !== book.id)
    else {
      editRecord(this.shelf,book)
      list.ids.unshift(book.id)
    }
    this.persist()
  }

  private sectionQueries: Map<number,string> = new Map<number,string>()
  private sectionOrders: Map<number,number> = new Map<number,number>()

  chooseSection(index: number): void {
    this.sectionQueries.set(this.section,this.filter)
    this.sectionOrders.set(this.section,this.sort)
    this.section = index
    this.shelf.section = index
    this.filter = this.sectionQueries.get(index) ?? ''
    this.sort = this.sectionOrders.get(index) ?? this.shelf.settings.shelfSort ?? 0
    this.update()
  }

  detail(book: Book): void {
    if (this.screen === 'detail' && book.id === this.selected.id) return
    this.navigate('detail')
    this.setDetail(book)
  }

  private setDetail(book: Book): void {
    this.selected = book
    this.selectedPages = this.store.index(book)
    this.web.detailsFor(book)
  }

  continueBook(book: Book, button: boolean, distance: number): void {
    const action = continueAction(button, distance)
    if (action === 'resume') this.read(book)
    else if (action === 'detail') this.detail(book)
  }

  read(book: Book, start: number = 0, preview: boolean = false, hidden: boolean = false): void {
    const local = this.shelf.titles[book.id]
    if (local?.downloaded && !book.downloaded) book = local
    if (book.missing) {
      this.toast('挂载不可用，请重新扫描')
      return
    }
    if (book.mount && book.cloud) {
      this.volumes.openCloud(book,start,preview,hidden)
      return
    }
    const pages = this.selected.id === book.id && this.selected.downloaded === book.downloaded && this.selectedPages.length ? this.selectedPages : this.store.index(book)
    if (!pages.length) {
      if (!isLocal(book) && !book.downloaded) this.web.openOnline(book,start,preview,hidden)
      else this.toast('未能读取页索引，请重新导入或扫描作品')
      return
    }
    this.startReader(book,pages,start,preview,hidden)
  }

  startReader(book: Book,pages: Page[],start: number,preview: boolean,hidden: boolean): void {
    if (this.reader || !pages.length) return
    this.explore.suspend()
    this.pages = pages
    this.reader = new ReadingSession(this.shelf, book, start, preview, hidden || this.incognito)
    this.privateReader = this.reader.privateMode
    if (this.reader.save()) {
      this.savePosition()
      this.readingDisplay()
    }
  }

  async readingDisplay(): Promise<void> {
    const session = this.reader
    if (!session?.writable() || this.incognito || !this.ui) return
    if (!(this.shelf.settings.readWindow >= 0)) {
      try {
        const answer = await this.ui.getPromptAction().showDialog({
          title:'切到后台时显示阅读进度？',
          message:'实况窗可能出现在锁屏上。选“封面和进度”会同时显示书名、作者及语言，可在阅读设置中隐藏。无痕和预览始终隐藏。',
          buttons:[{text:'封面和进度',color:this.accent},{text:'仅进度',color:this.accent},{text:'不显示',color:'#86868B'}]
        })
        if (this.reader !== session) return
        this.shelf.settings.readWindow = [2,1,0][answer.index] ?? 0
      } catch (_) {
        if (this.reader !== session) return
        this.shelf.settings.readWindow = 0
      }
      this.persist(false)
    }
    this.prepareCover()
  }

  prepareCover(): void {
    const session = this.reader
    if (this.onScreen && session?.writable() && this.shelf.settings.readWindow === 2) {
      const page = this.record(session.book).coverPage
      this.bookmarkWindow.prepare(() => this.media.cover(session.book,page))
    } else this.bookmarkWindow.prepare()
  }

  async fallback(enabled:boolean): Promise<void> {
    const shelf = this.shelf
    const active = enabled && this.context ? await this.bookmarkWindow.authorize(this.context) : false
    if (shelf !== this.shelf) return
    if (enabled && !active) this.toast('未获得通知权限，可在系统设置中开启通知')
    this.shelf.settings.readFallback = active
    this.persist(false)
  }

  savePosition(): void {
    const session = this.reader
    if (!session || !session.writable()) return
    const record = this.shelf.records[session.book.id]
    if (!record) return
    try {
      this.store.saveReading(record, session.book)
    } catch (_) {
      this.toast('进度未能保存，请检查设备空间')
    }
  }

  followed(tag:number,name:string): boolean {
    return !!this.shelf.follows?.some(f => f.tag === tag && (tag > 0 || f.name === name))
  }

  toggleFollow(tag:number,name:string): void {
    if (this.incognito || !name.trim()) return
    const follows = this.shelf.follows ?? []
    if (this.followed(tag,name)) {
      this.shelf.follows = follows.filter(f => f.tag !== tag || (tag === 0 && f.name !== name))
    } else {
      this.shelf.follows = [new Follow(tag,name)].concat(follows)
    }
    this.persist(false)
  }

  nextTitle(book:Book): Book | undefined {
    const orders = this.lists().filter(l => l.ids.includes(book.id)).map(l => l.ids)
    if (this.activeTab === 2 && this.section !== 0 && this.section !== 5) orders.push(this.grid.map(b => b.id))
    for (const order of orders) {
      const index = order.indexOf(book.id)
      if (index < 0) continue
      for (let i=index+1;i<order.length;i++) {
        const b = this.shelf.titles[order[i]]
        if (b && !b.missing && !this.record(b).completedRun) return b
      }
    }
    return inSection(this.shelf,2).find(b => b.id !== book.id && !b.missing && !this.record(b).completedRun)
  }

  closeReader(): void {
    if (this.reader?.save()) this.savePosition()
    this.bookmarkWindow.dismiss(this.store.root)
    this.bookmarkWindow.prepare()
    const learned = this.reader?.writable() && this.shelf.settings.learn
    this.reader = undefined
    if (learned) this.explore.changed()
    this.explore.resume()
    this.pages = []
    this.update()
    this.media.trim().catch(() => {})
  }

  private notifyReader(visible: boolean): void {
    try { this.onReaderVisibility?.(visible) }
    catch (e) { diagnostic(Step.Home, e as Error) }
  }

  foreground(): void {
    if (!this.booted) return
    this.onScreen = true
    this.notifyReader(true)
    this.mounted()
    this.explore.resume()
    // 挂载后的定时任务可能尚未消费冷启动票据。不要在短暂切后台时清掉它。
    if (!this.pendingResume) this.bookmarkWindow.dismiss(this.store.root)
    if (this.reader?.writable()) this.reader.lastTick = Date.now()
  }

  release(): void {
    this.notifyReader(false)
    if (this.afterMount >= 0) clearTimeout(this.afterMount)
    this.afterMount = -1
    this.bookmarkWindow.dismiss(this.store.root)
    this.bookmarkWindow.prepare()
    this.live.dismiss()
    this.live.release(false)
    this.explore.suspend()
  }

  background(): void {
    if (!this.booted || !this.onScreen) return
    this.onScreen = false
    if (this.reader?.save()) {
      this.savePosition()
      this.reader.lastTick = 0
    }
    this.notifyReader(false)
    this.explore.suspend()
    try {
      this.store.save()
      const frame = readFrame(this.reader,this.incognito)
      if (frame && this.reader && !this.busy) {
        this.bookmarkWindow.show(this.store.root,this.reader.book.id,frame)
      }
    } catch (_) {
      this.toast('书库保存失败')
    }
  }

  readerSettings(book: Book): ReaderOptions {
    return this.record(book).preset ?? this.shelf.settings.reader
  }

  toggleFavorite(book: Book): void {
    this.web.heart(book)
  }

  toggleLater(book: Book): void {
    this.tap('later')
    const r = editRecord(this.shelf, book)
    r.laterAt = r.laterAt ? 0 : Date.now()
    this.persist()
    this.explore.changed()
  }

  markRead(book: Book): void {
    const r = editRecord(this.shelf, book)
    markFinished(r, !r.finishedAt)
    this.persist()
    this.explore.changed()
  }

  mark(book: Book, page: number): void {
    if (this.reader && !this.reader.writable()) {
      this.toast('预览或无痕阅读时不保存书签')
      return
    }
    this.tap('mark')
    setMarked(editRecord(this.shelf, book), page)
    this.persist()
  }

  async pick(): Promise<void> {
    if (!this.context || this.importing) return
    let uris: string[]
    try {
      const dialog = new picker.DocumentViewPicker(this.context)
      uris = await dialog.select({ maxSelectNumber: 20, fileSuffixFilters: ['漫画|.cbz,.zip'] })
    } catch (_) {
      this.toast('未选择漫画文件')
      return
    }
    if (!uris.length) return
    this.importing = true
    this.interrupted = false
    this.live.begin(ActivityKind.Import,this.shelf.settings.liveTransfers !== false,true,this.incognito)
    this.live.progress(ActivityKind.Import,0)
    let added = 0
    let failures = 0
    let reason = ''
    try {
      for (let i = 0; i < uris.length; i++) {
        if (this.interrupted) break
        const job = new ImportJob()
        job.root = this.store.root
        job.source = uris[i]
        this.busy = '导入漫画 ' + (i + 1) + ' / ' + uris.length
        this.percent = 0
        try {
          const book = await this.importer.run(job, (n: number, total: number) => {
            this.percent = Math.floor(n / total * 100)
            this.live.progress(ActivityKind.Import,combinedProgress(i,uris.length,n,total))
          })
          this.shelf.titles[book.id] = book
          added++
          this.persist()
        } catch (error) {
          failures++
          reason = issue(error as Error, '无法读取文件，请检查格式、访问权限和空间')
        }
      }
    } finally {
      this.live.finish(ActivityKind.Import,added === uris.length)
      this.importing = false
      this.busy = ''
    }
    if (added) {
      this.explore.changed(true)
      this.tab(2)
      this.chooseSection(3)
    }
    this.toast(this.interrupted ? '操作已停止，已导入 ' + added + ' 本' :
      failures ? '已导入 ' + added + ' 本，失败 ' + failures + ' 本。' + reason : '已导入 ' + added + ' 本漫画')
  }

  cancelImport(): void {
    this.interrupted = true
    this.importer.cancel()
  }

  async exportBook(book: Book): Promise<void> {
    if (!this.context || !readableOffline(book)) return
    try {
      const dialog = new picker.DocumentViewPicker(this.context)
      const dest = await dialog.save({ newFileNames: [book.title.replace(/[\\/:*?"<>|]/g, '_').slice(0, 80) + '.cbz'] })
      if (dest.length === 0) return
      this.busy = '导出漫画'
      this.percent = 0
      this.live.begin(ActivityKind.Export,this.shelf.settings.liveTransfers !== false,true,this.incognito)
      this.live.progress(ActivityKind.Export,0)
      let done = false
      try {
        await exportArchive(this.media.archive(book),dest[0],(n:number,total:number) => {
          this.percent = combinedProgress(0,1,n,total)
          this.live.progress(ActivityKind.Export,this.percent)
        })
        done = true
        this.toast('已导出漫画副本')
      } finally {
        this.live.finish(ActivityKind.Export,done)
        this.busy = ''
      }
    } catch (_) {
      this.toast('导出未完成，请检查文件授权和空间')
    }
  }

  async removeCopy(book: Book): Promise<void> {
    if (!this.ui || !readableOffline(book)) return
    const choice = await this.ui.getPromptAction().showDialog({
      title: '移除本机副本？',
      message: book.title + '\n不会删除所选的外部原文件。' + (isLocal(book) ? '这本书在应用中的记录也会移除。' : '保留阅读记录。'),
      buttons: [{ text: '取消', color: '#86868B' }, { text: '移除', color: '#E52D4D' }]
    })
    if (choice.index !== 1) return
    if (isLocal(book)) {
      forget(this.shelf,book.id,true)
      this.shelf.titles = withoutId(this.shelf.titles, book.id)
      this.shelf.records = withoutId(this.shelf.records, book.id)
      this.shelf.favoriteOrder = this.shelf.favoriteOrder.filter((id: string) => id !== book.id)
    } else {
      book.downloaded = false
      book.bytes = 0
      book.stamp = ''
    }
    if (!this.persist()) return
    this.explore.changed(true)
    discardDir(folderFor(this.store.root, book.id))
    this.downloads.refresh()
    this.back()
  }
}
