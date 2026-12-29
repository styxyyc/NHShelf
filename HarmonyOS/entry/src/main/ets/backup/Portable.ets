import { Book, ReadingRecord, Shelf, QueueItem, SECTIONS, Vote, Deck, readRecord, isLocal } from '../core/Models'
import { decodeShelf, validOwner } from '../core/Snapshot'
import { Settings, AppOptions, NamedSettings, reader, presets, preferences, strings, intValue } from './Options'
import { Entry, keyFor, fromKey, asBook, recordFor, dateMs, swiftDate } from './Entries'
import { ExploreData, restoreExplore } from './ExploreData'

export function profile(owner:string):string {
  if (!validOwner(owner)) throw new Error('无效的书库归属')
  return owner === 'guest' ? owner : 'account-' + owner.substring(5)
}

class Library {
  version:number = 1
  entries:Record<string,Entry> = {}
  explore:ExploreData
  settings:Settings
  transfers:string[] = []
  lastTab:number
  lastFavoriteSync?:number
  favoriteOrder:string[]
  recentSearches:string[]
  savedProfiles:NamedSettings[]
  shelfSection?:string
  harmonySection?:number

  constructor(s:Shelf) {
    for (const id of Object.keys(s.titles)) {
      const b = s.titles[id]
      const key = keyFor(id)
      if (!key || (!isLocal(b) && !b.downloaded && !s.records[id])) continue
      this.entries[key] = new Entry(b,readRecord(s,id))
    }
    this.explore = new ExploreData(s)
    this.settings = new Settings(s.settings.reader)
    this.lastFavoriteSync = swiftDate(s.lastSync)
    this.favoriteOrder = s.favoriteOrder.map((v:string) => keyFor(v)).filter((v:string) => v.length > 0)
    this.recentSearches = s.settings.rememberSearch ? s.searches.slice() : []
    this.savedProfiles = s.settings.presets.map(p => new NamedSettings(p))
    this.lastTab = s.tab
    if (s.section < 6) this.shelfSection = SECTIONS[s.section]
    this.harmonySection = s.section
  }
}

// 白名单构造可移植书库。不序列化整个运行时状态，不导出 Asset、恢复码、授权 URI、挂载句柄和下载会话。
export class Portable {
  profile:string
  exchange?:string
  library:Library
  options:AppOptions
  constructor(s:Shelf) {
    this.profile = profile(s.owner)
    this.library = new Library(s)
    this.options = new AppOptions(s.settings)
  }
}

export class Incoming {
  packetOnly:boolean = false
  exchange?:string
  shelf:Shelf = new Shelf()
  digests:Record<string,string> = {}
  skipped:number = 0
  entries:number = 0
}

export function parseBackup(text:string,owner:string):Incoming {
  let backup:Portable
  try {
    backup = JSON.parse(text) as Portable
  } catch (_) {
    throw new Error('索引中的数据格式不正确')
  }
  const lib = backup?.library
  if (!lib && backup?.profile === profile(owner)) {
    const packet = new Incoming()
    packet.packetOnly = true
    packet.exchange = text
    return packet
  }
  if (!lib || lib.version !== 1 || !lib.entries || typeof lib.entries !== 'object' ||
    Array.isArray(lib.entries) || !lib.settings || !lib.explore || !backup.options) throw new Error('不支持此书库版本')
  if (backup.profile !== profile(owner)) throw new Error('当前书库与备份不属于同一账号，请切到原账号或访客')
  const result = new Incoming()
  result.exchange = backup.exchange
  const s = result.shelf
  s.owner = owner
  s.settings = preferences(backup.options)
  s.settings.reader = reader(lib.settings)
  s.settings.presets = presets(lib.savedProfiles)
  s.lastSync = dateMs(lib.lastFavoriteSync)
  s.tab = intValue(lib.lastTab,0,4)
  s.section = intValue(lib.harmonySection,0,6,Math.max(0,SECTIONS.indexOf(lib.shelfSection ?? '')))
  const keys = Object.keys(lib.entries)
  if (keys.length > 50000) throw new Error('单次最多恢复 5 万个书目')
  for (const key of keys) {
    if (/^(?:mounted|sample)-/.test(key)) {
      result.skipped++
      continue
    }
    const e = lib.entries[key]
    const b = asBook(e?.card)
    if (!b || fromKey(key) !== b.id || s.titles[b.id]) throw new Error('书目标识重复或不一致')
    s.titles[b.id] = b
    s.records[b.id] = recordFor(b,e)
    if (e.harmonyDigest !== undefined) {
      if (typeof e.harmonyDigest !== 'string' || !/^[0-9a-f]{64}$/.test(e.harmonyDigest)) throw new Error('漫画校验值无效')
      result.digests[b.id] = e.harmonyDigest
    }
    result.entries++
  }
  restoreExplore(s,lib.explore)
  s.searches = s.settings.rememberSearch ? strings(lib.recentSearches,20,512) : []
  s.favoriteOrder = strings(lib.favoriteOrder,50000,96).map((key:string) => fromKey(key))
    .filter((id:string) => s.records[id]?.favorite === true)
  return result
}

function mergeRecord(a:ReadingRecord|undefined,b:ReadingRecord,count:number):ReadingRecord {
  if (!a) return b
  const out = a.lastRead >= b.lastRead ? a : b
  out.marks = Array.from(new Set<number>(a.marks.concat(b.marks))).filter((n:number) => n <= count)
    .sort((x:number,y:number) => x-y)
  out.furthestPage = Math.min(count,Math.max(a.furthestPage ?? a.page,b.furthestPage ?? b.page))
  out.page = Math.min(count,out.page)
  out.favorite = a.favorite || b.favorite
  out.savedAt = Math.max(a.savedAt,b.savedAt)
  out.laterAt = Math.max(a.laterAt,b.laterAt)
  out.seconds = Math.max(a.seconds,b.seconds)
  out.finishedAt = Math.max(a.finishedAt,b.finishedAt)
  out.wasFavorite = a.wasFavorite || b.wasFavorite
  out.wasDownloaded = a.wasDownloaded || b.wasDownloaded
  out.preset = a.preset ?? b.preset
  out.coverPage = Math.min(count,a.coverPage || b.coverPage)
  const evidence = a.evidenceAt >= b.evidenceAt ? a : b
  out.learned = evidence.learned
  out.evidenceAt = evidence.evidenceAt
  return out
}

function filterDeck(d:Deck,s:Shelf,blocked:Set<string>):void {
  const before = d.cards
  const ok = (v:QueueItem):boolean => !!s.titles[v.id] && !s.titles[v.id].missing && !blocked.has(v.id)
  d.cards = before.filter(ok)
  d.index = Math.max(0,Math.min(d.cards.length - 1,before.slice(0,d.index).filter(ok).length))
  d.furthest = before.slice(0,d.furthest+1).filter(ok).length-1
}

// 发生冲突时保留本机漫画、较新的进度、两侧书签和已有的挂载。不会向服务端提交收藏变更。
export function mergeShelves(current:Shelf,imported:Shelf,restoreSettings:boolean):Shelf {
  if (current.owner !== imported.owner) throw new Error('账号已切换，恢复中止')
  const s = decodeShelf(JSON.stringify(current),current.owner)
  const p = s.settings
  if (restoreSettings) {
    const restored = imported.settings
    restored.readWindow = p.readWindow
    restored.readIdentity = p.readIdentity
    restored.readFallback = p.readFallback
    restored.liveTransfers = p.liveTransfers
    restored.backgroundDownloads = p.backgroundDownloads
    restored.autoSync = p.autoSync && restored.autoSync
    restored.refreshFolders = p.refreshFolders && restored.refreshFolders
    restored.history = p.history && restored.history
    restored.rememberSearch = p.rememberSearch && restored.rememberSearch
    restored.learn = p.learn && restored.learn
    s.settings = restored
    s.section = imported.section
    s.tab = imported.tab
  }
  for (const id of Object.keys(imported.titles)) {
    const a = s.titles[id]
    const b = imported.titles[id]
    if (!a || a.missing && !b.missing || !a.downloaded && b.downloaded) s.titles[id] = b
    const incoming = imported.records[id]
    if (!incoming) continue
    const record = mergeRecord(s.records[id],incoming,s.titles[id].count)
    if (!s.settings.learn) {
      record.learned = 0
      record.evidenceAt = 0
      record.evidence = []
    }
    s.records[id] = record
  }
  s.searches = s.settings.rememberSearch ? strings(s.searches.concat(imported.searches),20,512) : []
  s.favoriteOrder = Array.from(new Set<string>(s.favoriteOrder.concat(imported.favoriteOrder)))
  s.lastSync = Math.max(s.lastSync,imported.lastSync)
  const x = s.explore
  const incoming = imported.explore
  const votes = new Map<string,Vote>()
  for (const v of x.feedback.concat(incoming.feedback)) {
    if (!votes.has(v.id) || votes.get(v.id)!.time < v.time) votes.set(v.id,v)
  }
  x.feedback = Array.from(votes.values()).sort((a:Vote,b:Vote) => b.time-a.time)
  const blocked = new Set<string>(x.feedback.filter((v:Vote) => v.action === 'block').map((v:Vote) => v.id))
  for (const id of Object.keys(incoming.seen)) x.seen[id] = Math.max(incoming.seen[id],x.seen[id] ?? 0)
  if (restoreSettings || x.queues.every(q => !q.current.cards.length)) x.mode = incoming.mode
  for (let i = 0; i < 3; i++) {
    if (!x.queues[i].current.cards.length) x.queues[i] = incoming.queues[i]
    const q = x.queues[i]
    filterDeck(q.current,s,blocked)
    filterDeck(q.previous,s,blocked)
    if (q.seed && s.titles[q.seed]?.missing) q.seed = ''
  }
  return s
}
