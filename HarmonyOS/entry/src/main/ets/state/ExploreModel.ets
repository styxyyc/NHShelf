import { ahead } from '../core/DiscoveryCore'
import type { LibraryModel } from './LibraryModel'
import { Book, Deck, QueueState, QueueItem, Vote, Shelf, localDay, isLocal, clamp, inSection, mergeBook } from '../core/Models'
import { RankInput, Candidate } from '../explore/Traits'
import { changeMode, profileFor, publish, queue, prune, react, shown, switchDeck, undo, learnTags } from '../explore/Flow'
import { shelfCandidates, lastFixed, adjustment, replaceTail, unseenFavorites } from '../explore/Adapt'
import { Pool, Collector } from '../explore/Sources'
import { RankingJob } from '../explore/RankingJob'
import { runRanking } from '../explore/Worker'
import { RecommendationCache } from '../storage/RecommendationCache'
import { problem, SiteError } from '../net/Policy'
import { errorLabel } from './FeedState'

class Batch {
  choices:QueueItem[]
  pool:Pool
  round:number
  nextRound:number
  message:string
  constructor(choices:QueueItem[],pool:Pool,round:number,nextRound:number,message:string) {
    this.choices = choices
    this.pool = pool
    this.round = round
    this.nextRound = nextRound
    this.message = message
  }
}

@ObservedV2
export class ExploreModel {
  @Trace busy:boolean = false
  @Trace message:string = ''
  private vm:LibraryModel
  private generation:number = 0
  private adaptation:number = 0
  private pending:boolean = false
  private ready?:Batch
  private pools:Map<number,Pool> = new Map<number,Pool>()
  private dirty:Set<number> = new Set<number>()
  private counts:Map<string,number> = new Map<string,number>()
  private related:Book[] = []
  private exposed:string = ''
  private exposureTimer:number = -1

  constructor(vm:LibraryModel) { this.vm = vm }

  get state():QueueState { return queue(this.vm.shelf) }
  get deck():Deck { return this.state.current }
  get mode():number { return this.vm.shelf.explore.mode }
  get review():boolean { return this.state.previous.batch > this.deck.batch }
  get seed():Book | undefined { return this.vm.shelf.titles[this.state.seed] }
  get item():QueueItem | undefined { return this.deck.cards[this.deck.index] }
  get book():Book | undefined { return this.vm.shelf.titles[this.item?.id ?? ''] }
  get privateMode():boolean { return this.vm.incognito || !this.vm.shelf.settings.history }
  get active():boolean {
    return this.vm.onScreen && this.vm.activeTab === 1 && !this.vm.reader && this.vm.screen === 'home'
  }

  reaction(id:string):string {
    return this.vm.shelf.explore.feedback.find((v:Vote) => v.id === id)?.action ?? ''
  }

  suspend():void {
    ++this.generation
    ++this.adaptation
    this.pending = false
    this.busy = false
    this.exposed = ''
    clearTimeout(this.exposureTimer)
  }

  bind():void {
    this.suspend()
    this.message = ''
    this.ready = undefined
    this.related = []
    this.pools.clear()
    this.counts.clear()
    this.dirty.clear()
  }

  clearCache():void {
    this.bind()
    new RecommendationCache(this.vm.store.cache).clear()
  }

  select(mode:number,seed?:Book,related:Book[] = []):void {
    if (seed && this.privateMode) {
      this.vm.toast('无痕期间不保存探索起点')
      return
    }
    this.suspend()
    this.ready = undefined
    if (seed && this.vm.shelf.explore.queues[2].seed !== seed.id) {
      this.related = related.slice()
      this.pools.delete(2)
    }
    changeMode(this.vm.shelf,mode,seed)
    this.message = ''
    this.vm.tab(1)
    this.vm.persist(false)
  }

  resume():void {
    if (!this.active || this.pending) return
    const day = localDay()
    if (!this.privateMode) prune(this.vm.shelf,day)
    if ((this.mode === 2 && !this.seed) || (this.mode === 1 && !this.deck.cards.length &&
      !inSection(this.vm.shelf,1).length)) return
    if (!this.book || (this.mode === 0 && this.deck.day !== day && !this.review)) {
      this.request()
    } else if (this.dirty.has(this.mode)) this.adjust()
    if (this.item && this.exposed === this.item.id) this.display(this.item.id,true)
  }

  display(id:string,visible:boolean):void {
    if (!visible && id !== this.exposed) return
    clearTimeout(this.exposureTimer)
    this.exposed = visible ? id : ''
    if (!visible) return
    this.exposureTimer = setTimeout(() => {
      if (this.item?.id !== id || !this.active || this.vm.busy || this.busy || this.privateMode) return
      if (shown(this.vm.shelf,id,localDay(),false)) this.vm.persist(false)
      if (this.vm.shelf.settings.preloadExplore !== false && !this.message && !this.review) {
        const plan=ahead(this.deck.index,this.deck.index,this.deck.cards.length,false,true)
        this.warm(id,plan.indices)
        if (plan.more) this.request(true)
      }
    },180)
  }

  private async warm(id:string,indices:number[]):Promise<void> {
    for (const i of indices) {
      if (!this.active || this.privateMode || this.exposed!==id || this.item?.id!==id ||
        !this.vm.shelf.settings.preloadExplore || this.vm.shelf.settings.cacheMiB<=0) return
      const b=this.vm.shelf.titles[this.deck.cards[i]?.id ?? '']
      if (b && !isLocal(b)) {
        try { await this.vm.media.cover(b,0) } catch (_) {}
      }
    }
  }

  private commit(batch:Batch):void {
    const shelf = this.vm.shelf
    this.ready = undefined
    this.message = batch.message
    if (batch.choices.length) {
      publish(shelf,batch.choices,batch.pool.items,batch.pool.day,batch.round,batch.nextRound,batch.pool.fetched)
      this.pools.set(this.mode,batch.pool)
      this.dirty.delete(this.mode)
    } else this.state.round = batch.nextRound
    this.vm.persist(false)
  }

  async request(preload:boolean = false):Promise<void> {
    if (!this.active || (this.mode === 2 && !this.seed)) return
    if (this.review) {
      if (!preload) this.swap()
      return
    }
    if (this.busy) return
    if (!preload) this.message = ''
    if (this.pending) {
      if (!preload) this.busy = true
      return
    }
    const shelf = this.vm.shelf
    const now = Date.now()
    if (this.ready && this.ready.pool.fits(profileFor(shelf,true,now),now) &&
      !this.ready.choices.some((card:QueueItem) => shelf.records[card.id]?.favorite)) {
      if (!preload) this.commit(this.ready)
      return
    }
    this.ready = undefined
    this.pending = true
    this.busy = !preload
    this.adaptation++
    const token = ++this.generation
    const valid = ():boolean => this.generation === token && shelf === this.vm.shelf && this.active
    try {
      const api = this.vm.web.api
      const seed = this.seed
      if (api && seed && !isLocal(seed) && !seed.tags.length && !seed.tagIds.length) {
        try {
          const full = await api.detail(seed.id)
          if (!valid()) return
          shelf.titles[seed.id] = mergeBook(seed,JSON.parse(JSON.stringify(full.book)) as Book)
          if (!this.related.length) this.related = full.related.slice()
        } catch (e) {
          if (!valid()) return
          if (e instanceof SiteError && e.status === 429) throw e
        }
      }
      const input = profileFor(shelf,true,now)
      if (input.mode === 1 && !input.favorites.length) throw new Error('还没有可用于推荐的收藏')
      const old = this.pools.get(input.mode)
      const limit = clamp(shelf.settings.batch,6,24)
      const reuse = !input.local && old?.fits(input,now) && !old.stale && !old.fault && this.deck.batch % 3 !== 0
      let pool:Pool
      let cards:QueueItem[] = []
      if (input.local) {
        pool = shelfCandidates(shelf,input,now)
      } else if (reuse && old) {
        pool = old
        for (const c of pool.items) learnTags(input,c.book)
        cards = await runRanking(new RankingJob(input,pool.items,limit))
        if (!valid()) return
      } else pool = new Pool(input,now)
      let next = input.round
      if (!input.local && cards.length < limit) {
        if (!api) throw problem(0)
        const collector = new Collector(api,new RecommendationCache(this.vm.store.cache),valid,this.counts)
        pool = await collector.build(input,now,input.mode === 2 ? this.related : [],old)
        next++
        if (!valid()) return
        cards = []
      }
      if (input.local) next++
      if (!cards.length) cards = await runRanking(new RankingJob(input,pool.items,limit))
      if (!valid()) return
      if (input.day !== localDay() || cards.some((c:QueueItem) => shelf.records[c.id]?.favorite)) {
        this.suspend()
        this.request(preload)
        return
      }
      const msg = !cards.length ? (pool.fault ? errorLabel(pool.fault) : input.local ?
        '没有更多匹配的本机漫画，可更换起点或导入同作者作品' : '本批没有符合条件的新作品，可调整探索偏好或再换一批') :
        pool.stale ? '暂时无法更新，正在使用缓存的作品' : pool.fault ? '部分来源不可用，已展示其余作品' : ''
      const batch = new Batch(cards,pool,input.round,next,msg)
      if (this.busy) this.commit(batch)
      else if (cards.length && !pool.stale) this.ready = batch
    } catch (e) {
      if (valid() && this.busy) this.message = errorLabel(e as Error)
    } finally {
      if (this.generation === token) {
        this.busy = false
        this.pending = false
      }
    }
  }


  swap():void {
    if (!this.active || !this.state.previous.cards.length) return
    this.suspend()
    this.ready = undefined
    this.message = ''
    if (switchDeck(this.vm.shelf)) {
      this.vm.persist(false)
      if (!this.review && this.dirty.has(this.mode)) this.adjust()
    }
  }

  move(step:number):void {
    if (!this.active || this.busy || !this.item || !step) return
    const deck = this.deck
    shown(this.vm.shelf,this.item.id,localDay(),this.privateMode)
    if (step > 0) unseenFavorites(this.vm.shelf)
    if (step < 0 && !deck.index) {
      if (!this.review) this.swap()
      return
    }
    if (step > 0 && deck.index+1 >= deck.cards.length) {
      this.request()
      return
    }
    this.message = ''
    deck.index = clamp(deck.index+step,0,deck.cards.length-1)
    this.vm.persist(false)
  }

  vote(id:string,action:string,scope:string = 'similar',tags:number[] = []):void {
    if (!this.active || this.busy || this.item?.id !== id) return
    if (this.privateMode) {
      this.vm.toast('无痕期间不记录推荐反馈')
      return
    }
    shown(this.vm.shelf,id,localDay(),false)
    if (action !== 'like') unseenFavorites(this.vm.shelf)
    const last = this.deck.index+1 === this.deck.cards.length
    if (!react(this.vm.shelf,id,action,scope,tags)) return
    this.vm.tap('explore')
    if (!last && action === 'skip') this.deck.index++
    this.vm.persist(false)
    this.vm.toast(action === 'like' ? (this.reaction(id) === 'like' ? '将推荐更多相似作品' : '已撤销偏好') :
      action === 'block' ? '已屏蔽，可从探索偏好撤销' : '已减少推荐，可从探索偏好撤销')
    this.changed()
    if (action !== 'like' && last) this.request()
  }

  unvote(id:string):void {
    undo(this.vm.shelf,id)
    this.vm.persist(false)
    this.changed()
  }

  changed(reset:boolean = false):void {
    const retry = this.busy
    this.ready = undefined
    if (reset) this.pools.clear()
    this.dirty = new Set<number>([0,1,2])
    this.generation++
    this.pending = false
    this.busy = false
    this.adaptation++
    if (!this.active) return
    if (retry || !this.item) this.resume()
    else this.adjust()
  }

  private async adjust():Promise<void> {
    if (this.review || this.busy || !this.active || this.privateMode) return
    const rev = ++this.adaptation
    const deck = this.deck
    const shelf = this.vm.shelf
    try {
      while (rev === this.adaptation && this.active && deck === this.deck && !this.review) {
        const end = lastFixed(deck)+1
        if (end >= deck.cards.length) return
        const now = Date.now()
        const input = profileFor(shelf,false,now)
        const job = adjustment(shelf,input,now,this.pools.get(input.mode))
        const result = await runRanking(job)
        if (!this.active || this.adaptation !== rev || shelf !== this.vm.shelf || deck !== this.deck) return
        if (!replaceTail(shelf,deck,end,result,job.pool)) continue
        this.dirty.delete(input.mode)
        this.vm.persist(false)
        return
      }
    } catch (_) {
      // 排序取消或内存压力不会丢失已经排好的批次。
    }
  }
}
