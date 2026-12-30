// 磁盘只保存可序列化的数据。书目与页索引分离，翻页不会反复写入数万张图片的路径。
export const MAX_BOOK = 2147483648
export const MAX_PAGE = 48 * 1024 * 1024
export const MAX_COUNT = 20000
export const TAG_TYPES: string[] = ['artist', 'group', 'category', 'parody', 'character', 'language',
  'tag', 'series', 'publisher']
export const TAG_TITLES: string[] = ['作者', '组别', '类型', '原作', '角色', '语言', '标签', '系列', '出版']
export const CHARTS: string[] = ['popular-today', 'popular-week', 'popular-month', 'popular']
export const CHART_LABELS: string[] = ['日榜', '周榜', '月榜', '总榜']
export const SECTIONS: string[] = ['在读', '收藏', '待读', '本机', '书签', '历史', '读完']
export const ACCENTS: string[] = ['#ED2B50', '#3367D9', '#00876B', '#8250BA', '#BF581E']

export function clamp(n: number, min: number, max: number): number {
  return Number.isFinite(n) ? Math.max(min, Math.min(max, n)) : min
}

export function boundPage(page: number, count: number): number {
  return clamp(Math.floor(page), 1, Math.max(1, count))
}

export class Tag {
  id: number = 0
  type: string = ''
  name: string = ''
  count: number = 0

  constructor(id: number, type: string, name: string, count: number = 0) {
    this.id = id
    this.type = type
    this.name = name
    this.count = count
  }
}

export class Book {
  id: string = ''
  title: string = ''
  original: string = ''
  count: number = 0
  cover: string = ''
  mediaId: string = ''
  favorites: number = 0
  hasFavoriteCount: boolean = false
  scanlator: string = ''
  rank: number = 0
  upload: number = 0
  sourceId: number = 0
  tagIds: number[] = []
  tags: Tag[] = []
  images: boolean = false
  cloud: boolean = false
  mount: string = ''
  relative: string = ''
  stamp: string = ''
  added: number = 0
  bytes: number = 0
  missing: boolean = false
  downloaded: boolean = false
}

export class Page {
  src: string = ''
  thumb: string = ''
  fileStamp: string = ''
  offset: number = 0
  length: number = 0
  size: number = 0
  crc: number = 0
  deflate: boolean = false
  width: number = 0
  height: number = 0

  constructor(src: string, width: number, height: number, thumb: string = '') {
    this.src = src
    this.width = width
    this.height = height
    this.thumb = thumb
  }
}

export class ReaderOptions {
  layout: number = 0 // 自动、单页、双页、条漫
  rtl: boolean = false
  tone: number = 0 // 黑、纸白、暖灰
  fitWidth: boolean = false
  preload: number = 2
  cropEdges?: boolean
  nightPage?: number
  nextPrompt?: boolean
  breakMinutes?: number
  dim: number = 0
  tapRatio: number = 0.3
  rail: boolean = true
  progress: boolean = true
  counter: boolean = false
  hideOnOpen: boolean = false
  twoFingerExit?: boolean
  holdMenu: boolean = true
  turnAnimation: boolean = true
  keepAwake: boolean = false
  embeddedOCR: boolean = false
  autoTranslate: boolean = false
  showLettering: boolean = true
  sourceLang: string = 'auto'
  targetLang: string = 'zh'
}

export class Preset {
  name: string = ''
  options: ReaderOptions = new ReaderOptions()
}

export class ReadingRecord {
  furthestPage?: number
  exchangeBase?: Record<string,string>
  id: string = ''
  page: number = 0
  fraction: number = 0
  lastRead: number = 0
  seconds: number = 0
  finishedAt: number = 0
  completedRun: boolean = false
  continueState?: number // 1 固定，-1 隐藏
  marks: number[] = []
  favorite: boolean = false
  savedAt: number = 0
  laterAt: number = 0
  wasFavorite: boolean = false
  wasDownloaded: boolean = false
  groupFrom: number = 0
  coverPage: number = 0
  evidence: number[] = [] // 初版的逐页记录，读取时兼容，后续改用连续区间
  learned: number = 0
  evidenceAt: number = 0
  preset?: ReaderOptions

  constructor(id: string) {
    this.id = id
  }
}

export class Preferences {
  theme: number = 0
  accent: number = 0
  history: boolean = true
  rememberSearch: boolean = true
  learn: boolean = true
  gesturesSeen?: boolean
  tagsExpanded: boolean = false
  showLanguages: boolean = true
  showMetadata: boolean = true
  showHeart: boolean = true
  showProgress: boolean = true
  twoLineTitles: boolean = true
  coverOpensReader: boolean = false
  showDownloadBadge: boolean = true
  refreshFolders: boolean = false
  autoPage: boolean = true
  shelfSort: number = 0
  startup: number = -1
  showNextBook: boolean = true
  pullToExit: boolean = true
  toolbarSwipe: boolean = true
  showContinue: boolean = true
  autoSync: boolean = true
  list: boolean = false
  density: number = 1
  doubleTapExit: boolean = false
  collapseBar: boolean = false
  barOnRight: boolean = false
  feedback: boolean = true
  intensity: number = 100
  muted: string[] = []
  readWindow: number = -1 // 未选择 / 关闭 / 仅页码 / 封面与页码
  readIdentity: boolean = true
  readFallback: boolean = false
  liveTransfers: boolean = true
  backgroundDownloads: boolean = true
  cacheMiB: number = 384
  preloadExplore: boolean = true
  batch: number = 12
  discovery: number = 20
  languages: string[] = []
  ignore: string[] = []
  excluded: string[] = []
  filterEditions: boolean = true
  reader: ReaderOptions = new ReaderOptions()
  presets: Preset[] = []
}

export class QueueItem {
  id: string = ''
  reason: string = ''
  score: number = 0
  today: number = 0
  week: number = 0
  total: number = 0
  related: boolean = false
}

export class Deck {
  cards: QueueItem[] = []
  index: number = 0
  furthest: number = -1
  day: number = 0
  batch: number = 0
  fetched: number = 0
  round: number = 0
}

export class QueueState {
  current: Deck = new Deck()
  previous: Deck = new Deck()
  seed: string = ''
  round: number = 0
}

export class Vote {
  id: string = ''
  action: string = ''
  time: number = 0
  scope: string = ''
  tagIds: number[] = []
}

export class Exploration {
  mode: number = 0
  queues: QueueState[] = [new QueueState(), new QueueState(), new QueueState()]
  feedback: Vote[] = []
  seen: Record<string, number> = {}
}

export class Mount {
  id: string = ''
  uri: string = ''
  title: string = ''
  scanned: number = 0
  persistent: boolean = false
  single: boolean = false
  inactive: boolean = false
  skipped: number = 0
}

export class Transfer {
  id: string = ''
  state: string = 'queued'
  message: string = ''
  bytes: number = 0
  size: number = 0
  validator: string = ''
}

export class BookList {
  name: string
  ids: string[] = []
  constructor(name: string) { this.name = name }
}

export class Follow {
  tag: number
  name: string
  seen: number = Date.now()
  constructor(tag:number,name:string) {
    this.tag = tag
    this.name = name
  }
}

export class SmartRule {
  state: string = 'all'
  query: string = ''
  language: string = ''
  minPages: number = 0
}

export interface SavedRule {
  name: string
  rule: SmartRule
}

export class Shelf {
  smartRules?: SavedRule[]
  follows?: Follow[]
  bookLists?: BookList[]
  schema: number = 1
  revision: number = 0
  owner: string = 'guest'
  titles: Record<string, Book> = {}
  records: Record<string, ReadingRecord> = {}
  settings: Preferences = new Preferences()
  explore: Exploration = new Exploration()
  favoriteOrder: string[] = []
  searches: string[] = []
  mounts: Mount[] = []
  transfers: Transfer[] = []
  lastSync: number = 0
  tab: number = 0
  section: number = 0
}

export function readRecord(shelf: Shelf, id: string): ReadingRecord {
  return shelf.records[id] ?? new ReadingRecord(id)
}

export function editRecord(shelf: Shelf, book: Book): ReadingRecord {
  if (!shelf.titles[book.id]) {
    shelf.titles[book.id] = book
  }
  if (!shelf.records[book.id]) {
    shelf.records[book.id] = new ReadingRecord(book.id)
  }
  return shelf.records[book.id]
}

export function mergeBook(old: Book | undefined, fresh: Book): Book {
  if (old === undefined || old.id !== fresh.id) return fresh
  if (fresh.tags.length < old.tags.length) fresh.tags = old.tags
  if (fresh.tagIds.length === 0) fresh.tagIds = old.tagIds
  if (!fresh.original) fresh.original = old.original
  if (!fresh.mediaId) fresh.mediaId = old.mediaId
  if (!fresh.scanlator) fresh.scanlator = old.scanlator
  if (!fresh.upload) fresh.upload = old.upload
  if (!fresh.hasFavoriteCount && old.hasFavoriteCount) {
    fresh.favorites = old.favorites
    fresh.hasFavoriteCount = true
  }
  if (old.downloaded) {
    fresh.downloaded = true
    fresh.stamp = old.stamp
    fresh.bytes = old.bytes
    fresh.count = old.count
    fresh.added = old.added
  } else if (fresh.count < 1) {
    fresh.count = old.count
  }
  return fresh
}

export function author(book: Book): string {
  return book.tags.find((item: Tag) => item.type === 'artist')?.name ??
    book.tags.find((item: Tag) => item.type === 'group')?.name ?? ''
}

export function details(book: Book): string {
  const credit = author(book)
  const pages = book.count > 0 ? book.count + ' 页' : ''
  return [credit, pages].filter((s: string) => s.length > 0).join(' · ')
}

export function isLocal(b: Book): boolean {
  return b.id.startsWith('local-') || b.id.startsWith('mounted-')
}

export function readableOffline(b: Book): boolean {
  return b.downloaded || b.id.startsWith('local-')
}

export function formatBytes(bytes: number): string {
  if (bytes >= 1073741824) return (bytes / 1073741824).toFixed(2) + ' GB'
  if (bytes >= 1048576) return (bytes / 1048576).toFixed(1) + ' MB'
  return Math.ceil(bytes / 1024) + ' KB'
}

export function normalize(text: string): string {
  return text.toLowerCase().trim().replace(/\s+/g, ' ')
}

export function idHash(text: string): number {
  let a = 2166136261
  let b = 5381
  for (let i = 0; i < text.length; i++) {
    a = Math.imul(a ^ text.charCodeAt(i), 16777619)
    b = (Math.imul(b, 33) ^ text.charCodeAt(i)) >>> 0
  }
  return (a >>> 0) * 1048576 + (b & 1048575)
}

export function localDay(when: number = Date.now()): number {
  const date = new Date(when)
  return Math.floor(Date.UTC(date.getFullYear(), date.getMonth(), date.getDate()) / 86400000) + 719163
}

export function setMarked(record: ReadingRecord, page: number): void {
  const index = record.marks.indexOf(page)
  if (index >= 0) record.marks.splice(index, 1)
  else {
    record.marks.push(page)
    record.marks.sort((a: number, b: number) => a - b)
  }
}

export function remember(shelf: Shelf, phrase: string): void {
  if (!shelf.settings.rememberSearch || !phrase.trim()) return
  shelf.searches = [phrase.trim()].concat(shelf.searches.filter((s: string) => s !== phrase.trim())).slice(0, 20)
}

export function inSection(shelf: Shelf, section: number, query: string = '', sort: number = 0,
  search?: (fields:string, query:string, language:boolean) => boolean): Book[] {
  const term = normalize(query)
  const list: Book[] = []
  const records = shelf.records
  const ids = Object.keys(shelf.titles)
  const order = new Map<string, number>()
  if (section === 1) {
    shelf.favoriteOrder.forEach((s: string, i: number) => order.set(s, i))
  }
  for (const id of ids) {
    const b = shelf.titles[id]
    const r = records[id]
    if (b.missing || !(section === 3 ? (isLocal(b) || b.downloaded) :
      r && (section === 0 ? r.page > 0 && !r.completedRun :
      section === 1 ? r.favorite : section === 2 ? r.laterAt > 0 :
      section === 4 ? r.marks.length > 0 : section === 5 ? r.lastRead > 0 : r.finishedAt > 0))) continue
    if (term && !normalize(b.title + ' ' + b.original + ' ' + id).includes(term) &&
      !b.tags.some((tag: Tag) => normalize(tag.name).includes(term)) &&
      !(search && (search([b.title,b.original].concat(b.tags.map((t:Tag) => t.name)).join('\n'),term,false) ||
        b.tags.some((tag:Tag) => tag.type === 'language' && search(tag.name,term,true))))) continue
    list.push(b)
  }
  return list.sort((a: Book, b: Book): number => {
    const ra = records[a.id]
    const rb = records[b.id]
    let delta = 0
    if (sort === 1) delta = a.title.localeCompare(b.title)
    else if (sort === 2) delta = b.count - a.count
    else if (sort === 3) delta = (rb?.page ?? 0) / Math.max(1, b.count) - (ra?.page ?? 0) / Math.max(1, a.count)
    else if (section === 1) delta = (order.get(a.id) ?? 9999999) - (order.get(b.id) ?? 9999999) ||
      (rb?.savedAt ?? 0) - (ra?.savedAt ?? 0)
    else if (section === 2) delta = rb.laterAt - ra.laterAt
    else if (section === 3) delta = b.added - a.added
    else if (section === 6) delta = rb.finishedAt - ra.finishedAt
    else delta = (rb?.lastRead ?? 0) - (ra?.lastRead ?? 0)
    return delta || a.id.localeCompare(b.id)
  })
}

export function withoutId<T>(values: Record<string, T>, id: string): Record<string, T> {
  const result: Record<string, T> = {}
  for (const key of Object.keys(values)) {
    if (key !== id) result[key] = values[key]
  }
  return result
}
