import { diagnostic, Step } from './Lifecycle'
import { common, Want } from '@kit.AbilityKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import { Book, Tag, Page, TAG_TYPES, mergeBook, isLocal, remember, editRecord, readRecord } from '../core/Models'
import { Account } from '../core/Snapshot'
import { Catalog, Feed } from '../net/Catalog'
import { Detail } from '../net/Codec'
import { NativeWire } from '../net/NativeWire'
import { Throttle } from '../net/Throttle'
import { ORIGIN, keyValue, problem } from '../net/Policy'
import { FavoriteSync, setHeart } from '../net/Favorites'
import { loadKey, keepKey, forgetKey } from '../storage/Secrets'
import { exists, writeJson, textFile, discardFile, localUri, mkdir } from '../storage/Files'
import { FeedState, TagState, errorLabel } from './FeedState'
import type { LibraryModel } from './LibraryModel'

@ObservedV2
export class OnlineModel {
  private vm: LibraryModel
  rate: Throttle = new Throttle()
  api?: Catalog
  @Trace latest: FeedState = new FeedState()
  @Trace browse: FeedState = new FeedState()
  @Trace tags: TagState = new TagState()
  @Trace connecting: boolean = false
  @Trace syncing: boolean = false
  @Trace syncHint: string = ''
  @Trace loginIssue: string = ''
  @Trace avatar: string = ''
  @Trace related: Book[] = []
  @Trace detailLoading: boolean = false
  @Trace detailError: string = ''
  @Trace until: number = 0
  @Trace remaining: number = 0
  @Trace ready: boolean = false
  @Trace generation: number = 0
  @Trace active: Account = new Account()
  private watchTimer: number = -1
  private previous: FeedState[] = []
  private pending: Set<string> = new Set<string>()
  private favoriteRevision: number = 0
  private infoToken: number = 0
  private lastManual: number = 0
  private entered: boolean = false

  constructor(vm: LibraryModel) {
    this.vm = vm
  }

  canRestore():boolean {
    return !this.connecting && !this.syncing && this.pending.size === 0 && !this.detailLoading
  }

  prepareLocal(local: boolean): void {
    const owner = this.vm.store.shelf.owner
    this.active = this.vm.store.accounts.users.find((v:Account) => owner === v.id) ?? new Account()
    this.vm.downloads.refresh()
    this.latest.loading = !local
    this.latest.failed = local ? '本次启动暂未连接网站，可继续使用本机书架。' : ''
  }

  connectService(): void {
    if (this.ready && this.api) return
    try {
      this.initialize()
    } catch (e) {
      this.unavailable(e as Error)
    }
  }

  private unavailable(error: Error): void {
    diagnostic(Step.Web, error)
    this.ready = false
    this.entered = false
    try { this.api?.close() } catch (_) {}
    this.api = undefined
    this.vm.media.remote = undefined
    this.latest.loading = false
    this.latest.failed = '暂时无法连接网站，本机书架仍可使用。'
  }

  private initialize(): void {
    const delay = this.vm.store.base + '/wait.json'
    try {
      if (exists(delay)) this.rate.restore(Number(textFile(delay,64)))
    } catch (_) {}
    this.rate.remember = (t:number) => {
      try {
        writeJson(delay,t)
      } catch (_) {}
    }
    this.rate.changed = () => this.notice()
    this.attach()
  }

  private notice(): void {
    clearTimeout(this.watchTimer)
    this.until = this.rate.deadline()
    this.remaining = Math.max(0,Math.ceil((this.until - Date.now())/1000))
    if (this.remaining) this.watchTimer = setTimeout(() => this.notice(),1000)
  }

  attach(): void {
    this.generation++
    this.api?.close()
    this.api = undefined
    this.vm.media.reset()
    this.previous = []
    this.pending.clear()
    this.syncing = false
    this.lastManual = 0
    this.ready = false
    this.syncHint = ''
    this.favoriteRevision++
    this.infoToken++
    this.detailLoading = false
    this.detailError = ''
    this.related = []
    this.loginIssue = ''
    this.avatar = ''
    this.entered = false
    this.latest = new FeedState()
    this.browse = new FeedState()
    this.tags = new TagState()
    this.notice()
    const accounts = this.vm.store.accounts
    const owner = this.vm.store.shelf.owner
    this.active = accounts.users.find((v:Account) => owner === v.id) ?? new Account()
    const avatar = this.vm.store.cache + '/avatar.img'
    if (owner !== 'guest' && exists(avatar)) this.avatar = localUri(avatar)
    try {
      const api = new Catalog(new NativeWire(() => loadKey(owner)),this.rate,owner !== 'guest')
      this.api = api
      this.vm.media.remote = api
      this.latest.bind(api,new Feed(),this.vm.shelf.settings.ignore)
      this.ready = true
      this.vm.downloads.bind()
      this.onTab(this.vm.activeTab)
      if (owner !== 'guest' && this.vm.shelf.settings.autoSync) this.sync(false)
    } catch (e) {
      this.unavailable(e as Error)
      this.vm.downloads.refresh()
    }
  }

  resetStack(): void {
    this.previous = []
    this.infoToken++
    this.related = []
    this.detailLoading = false
  }

  onTab(tab: number): void {
    if (tab === 1) this.vm.explore.resume()
    if (tab === 0 && !this.entered && this.api) {
      this.entered = true
      this.latest.fetch()
    }
  }

  openFeed(feed: Feed): void {
    if (!this.api) {
      this.vm.toast('系统网络服务不可用')
      return
    }
    this.previous.push(this.browse)
    this.browse = new FeedState()
    this.browse.bind(this.api,feed,this.vm.shelf.settings.ignore)
    this.vm.navigate('browse')
    this.browse.fetch()
  }

  leaveFeed(): void {
    this.browse = this.previous.pop() ?? new FeedState()
  }

  resetFeed(feed: Feed): void {
    this.browse.reset(feed)
    this.browse.fetch()
  }

  search(phrase: string): void {
    if (!phrase.trim().length || phrase.length > 512) {
      this.vm.toast('请输入 1 至 512 个字符')
      return
    }
    if (!this.vm.incognito) {
      remember(this.vm.shelf,phrase)
      this.vm.persist(false)
    }
    if (/^#[1-9]\d{0,10}$/.test(phrase.trim())) {
      const b = new Book()
      b.id = phrase.trim().slice(1)
      b.title = '#' + b.id
      b.sourceId = Number(b.id)
      this.vm.detail(b)
    } else this.resetFeed(new Feed('search',phrase))
  }

  directory(index: number = 6,page: number = 1): void {
    if (!this.api) return
    if (this.vm.screen !== 'tags') this.vm.navigate('tags')
    this.tags.load(this.api,TAG_TYPES,index,page)
  }

  async openOfficial(): Promise<void> {
    if (!this.vm.context) return
    try {
      const want: Want = {action: 'ohos.want.action.viewData',entities:['entity.system.browsable'],
        uri: ORIGIN + '/user/settings#apikeys'}
      await this.vm.context.startAbility(want)
    } catch (_) {
      this.vm.toast('未能打开浏览器，请前往官网账号设置')
    }
  }

  async connect(input: string): Promise<void> {
    if (this.connecting || this.vm.importing) return
    this.connecting = true
    this.loginIssue = ''
    let key = ''
    let attempt: Catalog | undefined = undefined
    try {
      key = keyValue(input)
      input = ''
      attempt = new Catalog(new NativeWire(async () => key),this.rate,true)
      const profile = await attempt.verify()
      await keepKey(profile.account.id,key)
      const accounts = this.vm.store.accounts
      accounts.users = accounts.users.filter((a: Account) => a.id !== profile.account.id)
      accounts.users.push(profile.account)
      this.vm.store.saveAccounts()
      if (this.switchTo(profile.account)) this.vm.toast('已连接账号')
    } catch (e) {
      this.loginIssue = errorLabel(e as Error)
    } finally {
      key = ''
      attempt?.close()
      this.connecting = false
    }
  }

  switchTo(user: Account): boolean {
    if (this.vm.downloads.active) {
      this.vm.toast('请先暂停下载再切换书库')
      return false
    }
    if (!this.vm.context || this.vm.importing || this.vm.busy || this.pending.size || this.vm.reader) {
      this.vm.toast('请等待当前操作结束后再切换')
      return false
    }
    const store = this.vm.store
    if (!store.accounts.users.some((v:Account) => user.id === v.id)) return false
    try {
      store.save()
      store.open(user.id,this.vm.context.cacheDir)
      this.vm.bindShelf()
      this.attach()
      store.saveAccounts()
      this.vm.tab(4)
      return true
    } catch (error) {
      this.vm.toast('切换未能完整保存，请检查本机书库与剩余空间')
      return false
    }
  }

  async signOut(user: Account): Promise<void> {
    if (user.id === 'guest' || !this.vm.ui || this.connecting) return
    try {
      const result = await this.vm.ui.getPromptAction().showDialog({
        title:'移除登录信息？',message:user.name + ' 的 API Key 将从这台设备移除。本机书库、挂载和下载文件保留。',
        buttons:[{text:'取消',color:'#848487'},{text:'移除',color:'#E82F53'}]
      })
      if (result.index !== 1) return
      if (this.active.id === user.id && !this.switchTo(new Account())) return
      await forgetKey(user.id)
      this.vm.store.accounts.users = this.vm.store.accounts.users.filter((a:Account) => a.id !== user.id)
      this.vm.store.saveAccounts()
      this.vm.revision++
      this.vm.toast('已移除登录信息')
    } catch (_) {
      this.vm.toast('未能移除登录，请检查系统安全存储')
    }
  }

  async refreshAvatar(): Promise<void> {
    const gen = this.generation
    const target = this.vm.store.cache + '/avatar.img'
    if (!this.api?.signed) return
    try {
      mkdir(this.vm.store.cache)
      const ok = await this.api.avatar(this.active.id,target)
      if (gen !== this.generation) return
      if (!ok) discardFile(target)
      this.avatar = ok ? localUri(target) : ''
      this.vm.toast(ok ? '已同步网站头像' : '未设置网站头像')
    } catch (error) {
      if (gen === this.generation) this.vm.toast(errorLabel(error as Error))
    }
  }

  requireAccount(): boolean {
    if (this.api?.signed) return true
    this.vm.toast('请先连接网站账号')
    if (this.vm.screen !== 'accounts') this.vm.navigate('accounts')
    return false
  }

  async heart(book: Book): Promise<void> {
    if (!isLocal(book) && !this.requireAccount()) return
    if (this.pending.has(book.id)) return
    const current = readRecord(this.vm.shelf,book.id).favorite
    const generation = this.generation
    if (current && this.vm.ui) {
      try {
        const result = await this.vm.ui.getPromptAction().showDialog({
          title:'取消收藏？',message:book.title,
          buttons:[{text:'保留',color:'#828285'},{text:'取消收藏',color:'#E82F53'}]
        })
        if (result.index !== 1 || generation !== this.generation || this.pending.has(book.id)) return
      } catch (_) {
        return
      }
    }
    this.pending.add(book.id)
    this.favoriteRevision++
    try {
      if (!isLocal(book)) {
        if (!this.api) throw problem(0)
        await this.api.favorite(book.id,!current)
      }
      if (generation !== this.generation) return
      this.vm.tap('heart')
      setHeart(this.vm.shelf,book,!current)
      this.vm.persist()
      this.vm.explore.changed()
      this.vm.toast(current ? '已取消收藏' : '已收藏')
    } catch (error) {
      if (generation === this.generation) this.vm.toast(errorLabel(error as Error))
    } finally {
      if (generation === this.generation) {
        this.pending.delete(book.id)
        this.favoriteRevision++
      }
    }
  }

  async sync(manual: boolean = true): Promise<void> {
    if (!this.api?.signed || this.syncing || this.pending.size) return
    const now = Date.now()
    if (now - (manual ? this.lastManual : this.vm.shelf.lastSync) < (manual ? 12000 : 600000)) {
      if (manual) this.vm.toast('刚刚同步过，请稍等片刻')
      return
    }
    if (manual) this.lastManual = now
    const gen = this.generation
    const rev = ++this.favoriteRevision
    this.syncing = true
    const sync = new FavoriteSync()
    try {
      do {
        this.syncHint = '正在同步第 ' + sync.next + ' 页'
        const data = await this.api.list(new Feed('favorites'),sync.next)
        if (gen !== this.generation) return
        if (rev !== this.favoriteRevision || this.pending.size) {
          this.syncHint = '收藏刚发生变化，已停止本轮同步'
          return
        }
        sync.receive(this.vm.shelf,sync.next,data)
        if (!this.vm.persist()) throw new Error('书库写入失败')
      } while (sync.next <= sync.pages)
      sync.finish(this.vm.shelf)
      this.favoriteRevision++
      this.vm.persist()
      this.vm.explore.changed()
      this.syncHint = '收藏同步完成'
      if (manual) this.vm.toast(this.syncHint)
    } catch (e) {
      if (gen === this.generation) {
        this.syncHint = errorLabel(e as Error)
        if (manual) this.vm.toast(this.syncHint)
      }
    } finally {
      if (gen === this.generation) this.syncing = false
    }
  }

  async detailsFor(book: Book, refresh: boolean = false): Promise<void> {
    if (refresh && !this.api && !isLocal(book)) this.connectService()
    const token = ++this.infoToken
    const rev = this.favoriteRevision
    this.detailLoading = false
    this.detailError = ''
    this.related = []
    if (isLocal(book)) return
    if (!this.api) {
      if (!book.downloaded) this.detailError = '尚未连接网站，点重试重新连接'
      return
    }
    this.detailLoading = true
    try {
      const data = await this.api.detail(book.id,refresh)
      if (token !== this.infoToken || this.vm.selected.id !== book.id) return
      const stored = this.vm.shelf.titles[book.id] ?? book
      const full = mergeBook(stored,JSON.parse(JSON.stringify(data.book)) as Book)
      this.vm.selected = full
      this.related = data.related
      if (!full.downloaded) {
        this.vm.selectedPages = data.pages
        if (!this.vm.incognito && this.vm.shelf.settings.history) {
          try { this.vm.store.saveOnline(full,data.pages) } catch (_) {}
        }
      }
      if (this.vm.shelf.titles[full.id]) this.vm.shelf.titles[full.id] = full
      if (this.api.signed && !this.syncing && rev === this.favoriteRevision && data.favorite !== undefined &&
          !this.pending.has(full.id) && !this.vm.incognito && readRecord(this.vm.shelf,full.id).favorite !== data.favorite) {
        setHeart(this.vm.shelf,full,data.favorite)
        this.vm.explore.changed()
        this.vm.persist()
      }
      if (!this.related.length && this.api) {
        try {
          const value = await this.api.list(new Feed('related','',Number(full.id)))
          if (this.infoToken === token && this.vm.selected.id === full.id) this.related = value.books
        } catch (_) {}
      }
    } catch (error) {
      if (this.infoToken === token) this.detailError = errorLabel(error as Error)
    } finally {
      if (this.infoToken === token) this.detailLoading = false
    }
  }

  async openOnline(book:Book, start:number, preview:boolean, hidden:boolean): Promise<void> {
    if (this.vm.busy) return
    if (!this.api) {
      this.vm.toast('尚未连接网站，请在详情中点重试')
      if (this.vm.screen !== 'detail' || this.vm.selected.id !== book.id) this.vm.detail(book)
      return
    }
    const token = this.vm.routeToken
    const gen = this.generation
    this.vm.busy = '载入书页'
    this.vm.percent = 0
    try {
      const result = await this.api.detail(book.id)
      if (this.vm.routeToken !== token || this.generation !== gen) return
      if (!hidden && !preview && !this.vm.incognito && this.vm.shelf.settings.history) {
        try { this.vm.store.saveOnline(result.book,result.pages) } catch (_) {}
      }
      this.vm.startReader(result.book,result.pages,start,preview,hidden)
    } catch (e) {
      if (gen === this.generation && this.vm.routeToken === token) {
        if (this.vm.screen === 'detail' && this.vm.selected.id === book.id) this.detailError = errorLabel(e as Error)
        this.vm.toast(errorLabel(e as Error))
      }
    } finally {
      this.vm.busy = ''
    }
  }
}
