import { Book, ReadingRecord, Tag, MAX_COUNT, clamp, idHash } from '../core/Models'
import { mediaPath } from '../net/Policy'
import { Settings, reader, short, intValue } from './Options'

const EPOCH:number = 978307200000
const LOCAL:RegExp = /^local-[a-f\d]{8}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{4}-[a-f\d]{12}$/i
const SITE:RegExp = /^[1-9]\d{0,10}$/

export function swiftDate(ms:number):number|undefined {
  return ms > 0 ? (ms-EPOCH)/1000 : undefined
}

export function dateMs(n:number|undefined):number {
  if (typeof n !== 'number' || !Number.isFinite(n)) return 0
  return intValue(Math.round(n*1000+EPOCH),1,Date.now()+86400000)
}

export function keyFor(id:string):string {
  if (SITE.test(id)) return 'site-' + id
  if (LOCAL.test(id)) return 'local-' + id.slice(6).toUpperCase()
  return ''
}

export function fromKey(key:string):string {
  if (typeof key !== 'string') return ''
  if (key.startsWith('site-') && SITE.test(key.slice(5))) return key.slice(5)
  return LOCAL.test(key) ? key.toLowerCase() : ''
}

class SiteID {
  _0:number
  constructor(id:string) { this._0 = Number(id) }
}

class LocalID {
  _0:string
  constructor(id:string) { this._0 = id.slice(6).toUpperCase() }
}

export class BookID {
  site?:SiteID
  local?:LocalID
  constructor(id:string) {
    if (SITE.test(id)) this.site = new SiteID(id)
    else if (LOCAL.test(id)) this.local = new LocalID(id)
    else throw new Error('不支持的作品编号')
  }
}

class Remote {
  path:string
  thumbnail:boolean = true
  constructor(path:string) { this.path = mediaPath(path) }
}

class Stored {
  _0:BookID
  _1:number
  constructor(id:BookID,page:number) {
    this._0 = id
    this._1 = page
  }
}

class Artwork {
  remote?:Remote
  stored?:Stored
  constructor(id:BookID,path:string,page:number = 1) {
    if (id.site && path) this.remote = new Remote(path)
    else this.stored = new Stored(id,page)
  }
}

export class Card {
  id:BookID
  title:string
  original?:string
  cover:Artwork
  pageCount:number
  favorites:number
  tagIDs:number[]
  tags:Tag[]
  uploadDate?:number
  scanlator?:string
  mediaID?:string
  archiveIndexed?:boolean
  sourceGalleryID?:number
  hasFavoriteCount:boolean
  harmonyAdded?:number

  constructor(book:Book) {
    this.id = new BookID(book.id)
    this.title = book.title
    if (book.original) this.original = book.original
    this.cover = new Artwork(this.id,book.cover)
    this.pageCount = book.count
    this.favorites = book.favorites
    this.tagIDs = book.tagIds.slice()
    this.tags = book.tags.map((t:Tag) => new Tag(t.id,t.type,t.name,t.count))
    this.uploadDate = swiftDate(book.upload)
    this.harmonyAdded = swiftDate(book.added)
    if (book.scanlator) this.scanlator = book.scanlator
    if (book.mediaId) this.mediaID = book.mediaId
    if (this.id.local) this.archiveIndexed = true
    if (book.sourceId > 0) this.sourceGalleryID = book.sourceId
    this.hasFavoriteCount = book.hasFavoriteCount
  }
}

function numbers(ns:number[]|undefined,max:number):number[] {
  if (!Array.isArray(ns)) return []
  return Array.from(new Set<number>(ns.slice(0,max).filter((n:number) => Number.isSafeInteger(n) && n !== 0)))
}

export function asBook(c:Card):Book|undefined {
  if (!c?.id || (c.id.local && c.id.site)) return undefined
  const b = new Book()
  if (typeof c.id.local?._0 === 'string') {
    b.id = 'local-' + c.id.local._0.toLowerCase()
    if (!LOCAL.test(b.id)) return undefined
    b.missing = true
  } else if (c.id.site && Number.isSafeInteger(c.id.site._0) && SITE.test(String(c.id.site._0))) {
    b.id = String(c.id.site._0)
    const path = c.cover?.remote?.path
    if (path) {
      try {
        b.cover = mediaPath(path)
      } catch (_) {
        // 绝不把来自备份的 URL、文件路径或任意域名交给图片组件。
        b.cover = ''
      }
    }
  } else return undefined
  b.title = short(c.title,1024)
  b.original = short(c.original,1024)
  b.count = intValue(c.pageCount,0,MAX_COUNT,-1)
  if (!b.title || b.count < 0 || (c.id.local && !b.count)) throw new Error('书名或页数无效')
  b.favorites = intValue(c.favorites,0,2147483647)
  b.hasFavoriteCount = c.hasFavoriteCount === true
  b.scanlator = short(c.scanlator,256)
  if (typeof c.mediaID === 'string' && /^[a-zA-Z0-9_-]{1,64}$/.test(c.mediaID)) b.mediaId = c.mediaID
  b.sourceId = intValue(c.sourceGalleryID,1,99999999999)
  b.upload = dateMs(c.uploadDate)
  b.added = dateMs(c.harmonyAdded)
  b.tagIds = numbers(c.tagIDs,4096)
  if (Array.isArray(c.tags)) {
    for (const t of c.tags.slice(0,2048)) {
      const name = short(t?.name,256)
      const kind = short(t?.type,32)
      if (!name || !kind) continue
      const id = Number.isSafeInteger(t.id) ? t.id : c.id.local ? -idHash(kind+'/'+name) : 0
      if (!id) continue
      b.tags.push(new Tag(id,kind,name,intValue(t.count,0,2147483647)))
    }
  }
  return b
}

class ComicPage {
  number:number
  width:number = 0
  height:number = 0
  image:Artwork
  thumbnail:Artwork
  constructor(id:BookID,page:number) {
    this.number = page
    this.image = new Artwork(id,'',page)
    this.thumbnail = this.image
  }
}

class Evidence {
  start:number = 0
  end:number = 0
  progress:number = 0
  time?:number
  constructor(r:ReadingRecord) {
    this.progress = r.learned ?? 0
    this.time = swiftDate(r.evidenceAt)
  }
}

export class Entry {
  card:Card
  favorite:boolean
  page:number
  lastVisible?:number
  lastRead?:number
  savedAt?:number
  bookmarks:number[]
  groupFrom?:number
  preset?:Settings
  coverPage?:ComicPage
  laterAt?:number
  readingSeconds:number
  readingEvidence?:Evidence
  wasFavorite:boolean
  wasDownloaded:boolean
  downloaded:boolean
  harmonyCompletion?:boolean
  harmonyFinished?:number
  harmonyFraction?:number
  harmonyDigest?:string

  constructor(b:Book,r:ReadingRecord) {
    this.card = new Card(b)
    this.favorite = r.favorite
    this.page = r.page
    if (r.completedRun) this.lastVisible = b.count
    this.lastRead = swiftDate(r.lastRead)
    this.savedAt = swiftDate(r.savedAt)
    this.bookmarks = r.marks.slice()
    if (r.groupFrom) this.groupFrom = r.groupFrom
    if (r.preset) this.preset = new Settings(r.preset)
    if (r.coverPage) this.coverPage = new ComicPage(this.card.id,r.coverPage)
    this.laterAt = swiftDate(r.laterAt)
    this.readingSeconds = r.seconds
    if (r.learned > 0) this.readingEvidence = new Evidence(r)
    this.wasFavorite = r.wasFavorite
    this.wasDownloaded = r.wasDownloaded || b.downloaded
    this.downloaded = b.id.startsWith('local-') && !b.missing
    this.harmonyCompletion = r.completedRun
    this.harmonyFinished = swiftDate(r.finishedAt)
    this.harmonyFraction = r.fraction
  }
}

export function recordFor(b:Book,e:Entry):ReadingRecord {
  const r = new ReadingRecord(b.id)
  r.favorite = e.favorite === true
  r.page = intValue(e.page,0,b.count)
  r.lastRead = dateMs(e.lastRead)
  r.savedAt = dateMs(e.savedAt)
  r.laterAt = dateMs(e.laterAt)
  r.seconds = clamp(e.readingSeconds,0,3155760000)
  r.fraction = clamp(e.harmonyFraction ?? 0,0,1)
  r.marks = numbers(e.bookmarks,MAX_COUNT).filter((n:number) => n > 0 && n <= b.count)
    .sort((a:number,c:number) => a-c)
  r.groupFrom = intValue(e.groupFrom,1,b.count)
  r.coverPage = intValue(e.coverPage?.number,1,b.count)
  r.wasFavorite = e.wasFavorite === true
  r.wasDownloaded = e.wasDownloaded === true || e.downloaded === true
  if (e.preset) r.preset = reader(e.preset)
  const progress = e.readingEvidence
  if (progress) {
    r.learned = clamp(progress.progress,0,1)
    r.evidenceAt = dateMs(progress.time)
  }
  // 旧格式没有区分跳末页和完整阅读，只沿用它已有的历史语义。新格式保留两个独立字段。
  const oldComplete = b.count > 0 && Math.max(r.page,intValue(e.lastVisible,0,b.count)) === b.count
  r.completedRun = typeof e.harmonyCompletion === 'boolean' ? e.harmonyCompletion : oldComplete
  r.finishedAt = dateMs(e.harmonyFinished) || (r.completedRun ? r.lastRead : 0)
  return r
}
