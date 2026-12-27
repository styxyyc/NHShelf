import { Book, Tag, localDay, isLocal, clamp } from '../core/Models'
import { Feed } from '../net/Catalog'
import type { Provider } from '../net/Catalog'
import { FeedResult } from '../net/Codec'
import { SiteError, problem } from '../net/Policy'
import { RankInput, Candidate, CANDIDATE_LIMIT, TYPES, normal, TARGETS, LANG_ID } from './Traits'
import { learnTags } from './Flow'

class Subject {
  id:number
  type:string
  amount:number = 0
  ids:Set<string> = new Set<string>()
  liked:boolean = false

  constructor(id:number,type:string) {
    this.id = id
    this.type = type
  }
}

export function topics(input:RankInput):number[] {
  if (input.mode === 0 || input.local) return []
  const choices = new Map<number,Subject>()
  const excluded = new Set<string>((input.prefs.excluded ?? []).map(normal))
  const score = (b:Book,boost:number,existing:boolean = false,liked:boolean = false):void => {
    if (isLocal(b)) return
    const ids = new Set<number>(b.tagIds.concat(b.tags.map((t:Tag) => t.id)))
    for (const id of ids) {
      const t = input.known.get(id)
      if (id <= 0 || !t) continue
      const kind = TYPES.indexOf(t.type)
      const name = normal(t.name)
      if (kind < 0 || excluded.has(name) || excluded.has(t.type + ':' + name)) continue
      if (existing && !choices.has(id)) continue
      const sp = clamp(1.5 - Math.log10(Math.max(1,t.count || 500)) / 4.5,0.32,1.25)
      const item = choices.get(id) ?? new Subject(id,t.type)
      item.amount += boost * [1.15,1.03,1.05,1,0.68][kind] * sp
      item.ids.add(b.id)
      if (liked) item.liked = true
      choices.set(id,item)
    }
  }
  if (input.mode === 2 && input.seed) score(input.seed,1)
  else {
    input.favorites.forEach((b:Book,i:number) => score(b,1 + 1.4 * Math.exp(-i / 21)))
    for (const r of input.reading) if (r.weight >= 0.5) score(r.book,0.5 * r.weight,true)
    for (const v of input.votes.slice(0,12)) if (v.weight > 0.05) score(v.book,3 * v.weight,false,v.weight >= 0.4)
  }
  const order = (a:Subject,b:Subject):number => b.amount-a.amount || a.id-b.id
  const list = Array.from(choices.values()).sort(order)
  if (!list.length) return []
  const turn = Math.max(0,input.day + input.round)
  const primary = list[input.round === 0 ? 0 : turn % Math.min(4,list.length)]
  const others = list.filter((s:Subject) => s.id !== primary.id).slice(0,24)
  for (const item of others) {
    let overlap = 0
    for (const id of item.ids) if (primary.ids.has(id)) overlap++
    item.amount *= (1 - 0.55 * overlap / Math.max(1,item.ids.size)) * (item.type === primary.type ? 0.8 : 1)
  }
  others.sort(order)
  if (!others.length) return [primary.id]
  const vote = primary.liked ? undefined : others.find((s:Subject) => s.liked)
  return [primary.id,vote?.id ?? others[turn % Math.min(3,others.length)].id]
}

export class Source {
  feed: Feed
  page: number
  code:string

  constructor(feed:Feed, page:number = 1) {
    this.feed = feed
    this.page = page
    this.code = feed.kind + '-' + feed.tag + '-' + feed.sort
  }

  cacheKey(): string { return this.code + '-' + this.page }

  fresh(stamp:number, now:number):boolean {
    const age = (now - stamp) / 3600000
    if (age < 0) return false
    if (this.feed.kind === 'chart' && this.feed.sort === 0) return age < 4 && localDay(stamp) === localDay(now)
    if ((this.feed.kind === 'chart' && this.feed.sort === 1) || (this.feed.kind === 'topic' && !this.feed.sort)) return age < 12
    return age < 24
  }

  wrap(book:Book,i:number,stale:boolean):Candidate {
    const c = new Candidate(book)
    if (this.feed.kind === 'related') c.related = true
    if (this.feed.kind === 'chart' && !stale) {
      const pos = book.rank || (this.page - 1) * (this.feed.tag ? 40 : 25) + i + 1
      if (this.feed.sort === 0) c.today = pos
      if (this.feed.sort === 1) c.week = pos
      if (this.feed.sort === 3) c.total = pos
    }
    return c
  }
}

export function planSources(input:RankInput,counts:Map<string,number>,needsRelated:boolean):Source[] {
  const sources:Source[] = []
  if (input.local) return sources
  const round = input.round
  if (needsRelated && input.mode === 2 && input.seed && !isLocal(input.seed)) {
    sources.push(new Source(new Feed('related','',Number(input.seed.id))))
  }
  topics(input).forEach((id:number,i:number) => {
    const source = new Source(new Feed('topic','',id,(i+round) % 2 ? 0 : 1))
    source.page = Math.floor(round/2) % clamp(counts.get(source.code) ?? 1,1,5) + 1
    sources.push(source)
  })
  const preferred = LANG_ID[TARGETS.indexOf(input.language())] ?? 0
  const automatic = !input.prefs.languages[0] || input.prefs.languages[0] === '自动'
  for (const sort of [0,1,3]) {
    const tag = automatic && sort === 3 ? 0 : preferred
    const source = new Source(new Feed('chart','',tag,sort))
    source.page = round % clamp(counts.get(source.code) ?? 10,1,10) + 1
    sources.push(source)
  }
  return sources
}

export class ResultPage {
  result:FeedResult
  stored:number

  constructor(page:FeedResult,now:number) {
    this.result = page
    this.stored = now
  }
}

export interface Memory {
  get(source: Source):ResultPage | undefined
  put(source:Source, result:ResultPage):void
}


class Reply {
  source:Source
  page?:FeedResult
  stale:boolean = false
  error?:Error

  constructor(source:Source) { this.source = source }
}

export class Pool {
  items:Candidate[] = []
  fetched:number = Date.now()
  stale:boolean = false
  fault?:Error
  round:number = 0
  seed:string = ''
  mode:number = 0
  day:number = 0
  local:boolean = false
  private index:Map<string,number> = new Map<string,number>()

  constructor(input:RankInput,now:number) {
    this.seed = input.seed?.id ?? ''
    this.mode = input.mode
    this.local = input.local
    this.day = input.day
    this.round = input.round
    this.fetched = now
  }

  add(item:Candidate):void {
    const index = this.index.get(item.book.id)
    if (index !== undefined) this.items[index].merge(item)
    else if (this.items.length < CANDIDATE_LIMIT || this.local) {
      this.index.set(item.book.id,this.items.length)
      this.items.push(item)
    }
  }

  has(id:string):boolean { return this.index.has(id) }

  fits(input:RankInput,now:number):boolean {
    return this.seed === (input.seed?.id ?? '') && this.mode === input.mode &&
      this.local === input.local && this.day === input.day && now >= this.fetched && now - this.fetched < 14400000
  }
}

export function fillTags(b:Book,known:Map<number,Tag>):void {
  if (isLocal(b) || !b.tagIds.length) return
  const have = new Set<number>(b.tags.map((t:Tag) => t.id))
  const tags = b.tags.slice()
  for (const id of b.tagIds) {
    if (have.has(id)) continue
    const t = known.get(id)
    if (t) {
      have.add(id)
      tags.push(t)
    }
  }
  b.tags = tags
}


function staleAllowed(error:Error):boolean {
  return error instanceof SiteError && (error.status === 0 || error.status === 408 ||
    error.status === 429 || error.status >= 500)
}

export class Collector {
  private api:Provider
  private memory:Memory
  private pages:Map<string,number> = new Map<string,number>()
  private valid: () => boolean
  private stop:boolean = false

  constructor(api:Provider,memory:Memory,valid:() => boolean,counts:Map<string,number>) {
    this.api = api
    this.memory = memory
    this.valid = valid
    this.pages = counts
  }

  check():void {
    if (!this.valid()) throw problem(499)
  }

  async resolve(input:RankInput,books:Book[],budget:number):Promise<void> {
    if (input.local || this.stop) return
    const needs = new Map<number,number>()
    books.forEach((b:Book,i:number) => {
      if (isLocal(b)) return
      learnTags(input,b)
      for (const id of b.tagIds) {
        if (id > 0 && !input.known.has(id)) needs.set(id,(needs.get(id) ?? 0) + (b.id === input.seed?.id ? 10000 : i < 12 ? 3 : 1))
      }
    })
    const ids = Array.from(needs.keys()).filter((n:number) => !input.known.has(n))
      .sort((a:number,b:number) => ((needs.get(b) ?? 0) - (needs.get(a) ?? 0)) || a-b).slice(0,budget)
    for (let i=0;i<ids.length;i+=100) {
      this.check()
      try {
        const tags = await this.api.tags(ids.slice(i,i+100))
        this.check()
        for (const tag of tags) input.known.set(tag.id,tag)
      } catch (e) {
        this.check()
        if (e instanceof SiteError && e.status === 429) this.stop = true
        break
      }
    }
  }

  private async fetch(source:Source,now:number):Promise<Reply> {
    this.check()
    const reply = new Reply(source)
    const old = this.memory.get(source)
    if (old && source.fresh(old.stored,now)) {
      reply.page = old.result
      return reply
    }
    try {
      if (this.stop) throw problem(429)
      reply.page = await this.api.list(source.feed,source.page)
      this.check()
      this.memory.put(source,new ResultPage(reply.page,now))
    } catch (e) {
      this.check()
      if (e instanceof SiteError && e.status === 429) this.stop = true
      if (staleAllowed(e as Error) && old && now >= old.stored && now-old.stored < 604800000) {
        reply.page = old.result
        reply.stale = true
      } else reply.error = e as Error
    }
    return reply
  }

  private async collect(sources:Source[],pool:Pool,now:number):Promise<void> {
    for (let i=0;i<sources.length;i+=2) {
      const replies = await Promise.all(sources.slice(i,i+2).map((s:Source) => this.fetch(s,now)))
      this.check()
      for (const reply of replies) {
        if (reply.page) {
          this.pages.set(reply.source.code,reply.page.count)
          pool.stale = pool.stale || reply.stale
          reply.page.books.forEach((b:Book,pos:number) => {
            const copy = JSON.parse(JSON.stringify(b)) as Book
            pool.add(reply.source.wrap(copy,pos,reply.stale))
          })
        } else if (!pool.fault) pool.fault = reply.error
      }
    }
  }

  async build(input:RankInput,now:number,related:Book[],old?:Pool):Promise<Pool> {
    const pool = new Pool(input,now)
    if (input.local) return pool
    if (input.mode !== 0) {
      let seeds = input.seed ? [input.seed] : [] as Book[]
      for (const v of input.votes.slice(0,10)) seeds.push(v.book)
      seeds = seeds.concat(input.favorites.slice(0,240))
      await this.resolve(input,seeds,100)
    }
    for (const book of related) {
      const item = new Candidate(JSON.parse(JSON.stringify(book)) as Book)
      item.related = true
      pool.add(item)
    }
    const plan = planSources(input,this.pages,!related.length)
    await this.collect(plan,pool,now)
    if (!pool.fault && !pool.stale && !pool.items.some((c:Candidate) => !input.omitted.has(c.book.id))) {
      const more = plan.find((s:Source) => (this.pages.get(s.code) ?? 1) > s.page)
      if (more) await this.collect([new Source(more.feed,more.page+1)],pool,now)
    }
    if (old?.fits(input,now)) {
      for (const prior of old.items) if (!pool.has(prior.book.id)) pool.add(prior)
    }
    if (!pool.items.length && pool.fault) throw pool.fault
    const all = pool.items.map((c:Candidate) => c.book)
    await this.resolve(input,all.concat(input.favorites.slice(0,120)),200)
    for (const b of all) fillTags(b,input.known)
    return pool
  }
}
