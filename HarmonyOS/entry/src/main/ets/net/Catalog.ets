import type { PictureSource } from '../storage/MediaCache'
import { CHARTS, Book, Page, Tag, MAX_PAGE, MAX_BOOK, localDay } from '../core/Models'
import { API_LIMIT, requestUrl, mediaPath, WireRequest, SiteError, problem } from './Policy'
import { ReadCache } from './ReadCache'
import { Throttle } from './Throttle'
import { Detail, Directory, FeedResult, Hosts, Login, checkHeart, decodeDetail, decodeDirectory, decodeFeed,
  decodeGrant, decodeHosts, decodeLogin, decodeTags } from './Codec'

export interface Wire {
  text(req: WireRequest): Promise<string>
  image(req: WireRequest, dest: string): Promise<void>
  download(req: WireRequest, dest: string, progress: (bytes: number, total: number) => void): Promise<void>
  abort(): void
}

export class Feed {
  kind: string
  query: string
  tag: number
  sort: number
  name: string

  constructor(kind: string = 'latest', query: string = '', tag: number = 0, sort: number = 0, name: string = '') {
    this.kind = kind
    this.query = query
    this.tag = tag
    this.sort = sort
    this.name = name
  }
}

export function listingRequest(feed: Feed, page: number, signed: boolean): WireRequest {
  if (!Number.isInteger(page) || page < 1 || page > 100000) throw problem(422)
  let path = ''
  let q: Record<string,string> = { 'page': String(page) }
  const tagged = Number.isSafeInteger(feed.tag) && feed.tag > 0
  if (feed.kind === 'latest') {
    path = 'galleries'
    q['per_page'] = '24'
  } else if (feed.kind === 'popular') {
    path = 'galleries/popular'
    q = {}
  } else if (feed.kind === 'search') {
    if (!feed.query.length || feed.query.length > 512) throw new Error('搜索词长度须在 1 至 512 个字符之间')
    path = 'search'
    q['query'] = feed.query
    q['sort'] = 'date'
  } else if (feed.kind === 'tagged' || feed.kind === 'topic') {
    if (!tagged) throw problem(422)
    path = 'galleries/tagged'
    q['tag_id'] = String(feed.tag)
    q['sort'] = feed.kind === 'topic' && feed.sort ? 'popular' : 'date'
    q['per_page'] = feed.kind === 'topic' ? '32' : '24'
  } else if (feed.kind === 'chart') {
    if (!CHARTS[feed.sort] || (feed.tag && !tagged)) throw problem(422)
    q['sort'] = CHARTS[feed.sort]
    if (tagged) {
      path = 'galleries/tagged'
      q['tag_id'] = String(feed.tag)
      q['per_page'] = '40'
    } else {
      path = 'search'
      q['query'] = 'pages:>0'
    }
  } else if (feed.kind === 'related') {
    if (!tagged) throw problem(422)
    path = 'galleries/' + feed.tag + '/related'
    q = {}
  } else if (feed.kind === 'favorites') {
    if (!signed) throw problem(401)
    path = 'favorites'
    q['sort'] = 'favorited'
  } else throw problem(422)
  return new WireRequest(requestUrl(path,q),path,'GET',signed)
}

function gallery(id: string): string {
  if (!/^[1-9]\d{0,10}$/.test(id)) throw problem(422)
  return 'galleries/' + id
}

export interface Provider {
  list(feed:Feed,page:number):Promise<FeedResult>
  tags(ids:number[]):Promise<Tag[]>
}

export class Catalog implements PictureSource, Provider {
  signed: boolean
  rate: Throttle
  private transport: Wire
  private disposed: boolean = false
  private lists: ReadCache<FeedResult> = new ReadCache<FeedResult>(36,1800)
  private details: ReadCache<Detail> = new ReadCache<Detail>(48,24000)
  private directories: ReadCache<Directory> = new ReadCache<Directory>(24,1000)
  private hostCache: ReadCache<Hosts> = new ReadCache<Hosts>(1,1)
  private tagGroups: ReadCache<Tag[]> = new ReadCache<Tag[]>(36,3600)
  private known: Map<number,Tag> = new Map<number,Tag>()

  constructor(transport: Wire, rate: Throttle, signed: boolean = false) {
    this.transport = transport
    this.rate = rate
    this.signed = signed
  }

  close(): void {
    this.disposed = true
    this.transport.abort()
    this.clear()
  }

  clear(): void {
    this.lists.clear()
    this.details.clear()
    this.directories.clear()
    this.hostCache.clear()
    this.tagGroups.clear()
    this.known.clear()
  }

  private call(path: string, query: Record<string,string> = {}, method: string = 'GET',
    anonymous: boolean = false): Promise<string> {
    return this.send(new WireRequest(requestUrl(path,query),path,method,!anonymous && this.signed))
  }

  private handle(error: Error): void {
    if (error instanceof SiteError && error.status === 429) this.rate.hold(error.delay)
  }

  private async send(req: WireRequest): Promise<string> {
    const cancel = req.canceled
    req.canceled = () => this.disposed || cancel()
    req.check()
    await this.rate.acquire(req)
    req.check()
    try {
      const data = await this.transport.text(req)
      if (this.disposed) throw problem(499)
      return data
    } catch (error) {
      this.handle(error as Error)
      throw error as Error
    }
  }

  async verify(expected: string = ''): Promise<Login> {
    if (!this.signed) throw problem(401)
    const login = decodeLogin(await this.call('user'))
    if (expected && login.account.id !== expected) throw problem(401)
    return login
  }

  async list(feed: Feed, page: number = 1, refresh: boolean = false): Promise<FeedResult> {
    const req = listingRequest(feed,page,this.signed)
    const kind = feed.kind
    if (kind === 'favorites') return decodeFeed(await this.send(req),page,kind)
    const size = kind === 'chart' ? (feed.tag > 0 ? 40 : 25) : 0
    const key = req.url + (size ? ':' + localDay() : '')
    const age = kind === 'popular' ? 300000 : kind === 'latest' ? 60000 : 180000
    return this.lists.get(key,age,refresh,async () => decodeFeed(await this.send(req),page,kind,size),
      (feed: FeedResult) => feed.books.length)
  }

  async detail(id: string, refresh: boolean = false): Promise<Detail> {
    return this.details.get(id,600000,refresh, async () => {
      const data = await this.call(gallery(id),{'include':this.signed ? 'related,favorite' : 'related'})
      const result = decodeDetail(data,id)
      this.register(result.book.tags)
      return result
    }, (d:Detail) => d.pages.length, (d:Detail) => {
      const copy = new Detail()
      copy.book = d.book
      copy.pages = d.pages
      copy.related = d.related
      return copy
    })
  }

  private register(values: Tag[]): void {
    if (this.known.size > 16384) this.known.clear()
    for (const tag of values) this.known.set(tag.id,tag)
  }

  async directory(group: string, page: number): Promise<Directory> {
    if (!['tag','artist','group','category','parody','character','language'].includes(group) ||
        !Number.isInteger(page) || page < 1 || page > 100000) throw problem(422)
    return this.directories.get(group + ':' + page,900000,false, async () => {
      const data = await this.call('tags/' + group,{'sort':'popular','page':String(page),'per_page':'36'},'GET',true)
      const d = decodeDirectory(data)
      this.register(d.items)
      return d
    },(d:Directory) => d.items.length)
  }

  async tags(ids: number[]): Promise<Tag[]> {
    const all = Array.from(new Set<number>(ids)).filter((n:number) => n > 0 && Number.isSafeInteger(n))
      .sort((a:number,b:number) => a-b)
    const missing = all.filter((n:number) => !this.known.has(n))
    for (let i = 0; i < missing.length; i += 100) {
      const batch = missing.slice(i,i+100).filter((n:number) => !this.known.has(n))
      if (!batch.length) continue
      const key = batch.join(',')
      const values = await this.tagGroups.get(key,900000,false,async () => {
        const raw = await this.call('tags/ids',{'ids':key},'GET',true)
        return decodeTags(JSON.parse(raw) as Tag[]).filter((t:Tag) => batch.includes(t.id))
      }, (a:Tag[]) => a.length)
      this.register(values)
    }
    const list: Tag[] = []
    for (const n of all) {
      const tag = this.known.get(n)
      if (tag) list.push(tag)
    }
    return list
  }

  async favorite(id: string, desired?: boolean): Promise<boolean> {
    if (!this.signed) throw problem(401)
    const method = desired === undefined ? 'GET' : desired ? 'POST' : 'DELETE'
    const value = checkHeart(await this.call(gallery(id) + '/favorite',{},method),desired)
    if (value !== undefined) return value
    if (desired === undefined) throw problem(422)
    const confirmed = await this.favorite(id)
    if (confirmed !== desired) throw new Error('收藏状态未确认，请稍后查询')
    return confirmed
  }

  private async cdn(): Promise<Hosts> {
    return this.hostCache.get('cdn',7200000,false,async () => decodeHosts(await this.call('cdn',{},'GET',true)),
      () => 1)
  }

  private async fetchImage(url: string, path: string, limit: number, priority: number): Promise<void> {
    const req = new WireRequest(url,'media','GET',false,limit)
    req.accept = 'image/*'
    req.priority = priority
    req.canceled = () => this.disposed
    req.check()
    await this.rate.acquire(req)
    req.check()
    try {
      await this.transport.image(req,path)
    } catch (error) {
      this.handle(error as Error)
      throw error as Error
    }
  }

  async avatar(id: string, dest: string): Promise<boolean> {
    const value = await this.verify(id)
    if (!value.avatar) return false
    await this.fetchImage(value.avatar,dest,2097152,0)
    return true
  }

  async loadImage(value: string, thumb: boolean, dest: string, eager: boolean = true): Promise<void> {
    const path = mediaPath(value)
    const hosts = await this.cdn()
    const pool = thumb ? hosts.thumbs : hosts.images
    let index = 0
    for (let i = 0; i < path.length; i++) index = (index + path.charCodeAt(i)) % pool.length
    for (let attempt = 0; attempt < Math.min(2,pool.length); attempt++) {
      try {
        await this.fetchImage(pool[(index + attempt) % pool.length] + '/' + path,dest,MAX_PAGE,thumb ? 0 : eager ? 2 : 1)
        return
      } catch (error) {
        if (!(error instanceof SiteError && error.status === 0 && attempt === 0 && pool.length > 1)) throw error as Error
      }
    }
    throw problem(0)
  }

  async download(id: string, dest: string, offset: number, validator: string, canceled: () => boolean,
    progress: (bytes: number,total: number) => void): Promise<void> {
    if (!this.signed) throw problem(401)
    const path = gallery(id) + '/download'
    const grant = new WireRequest(requestUrl(path,{'format':'cbz'}),path,'POST',true)
    grant.canceled = canceled
    const url = decodeGrant(await this.send(grant))
    const req = new WireRequest(url,'media','GET',false,MAX_BOOK)
    req.accept = 'application/octet-stream, application/zip, application/vnd.comicbook+zip, */*'
    req.offset = offset
    req.validator = validator
    req.canceled = () => this.disposed || canceled()
    req.priority = 1
    req.check()
    await this.rate.acquire(req)
    req.check()
    try {
      await this.transport.download(req,dest,progress)
    } catch (error) {
      this.handle(error as Error)
      throw error as Error
    }
  }
}
