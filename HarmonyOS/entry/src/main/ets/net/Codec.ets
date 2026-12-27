import { Book, Page, Tag, MAX_COUNT, TAG_TYPES } from '../core/Models'
import { Account } from '../core/Snapshot'
import { mediaPath, cdnList, problem, publicLink, avatarLink } from './Policy'

const LANG_IDS: number[] = [6346,168289,29963,12227,165194,165826,145695,160067,141693,171739,163209,158626,156976,145530,142066]
const LANG_NAMES: string[] = ['japanese','japanese','chinese','english','textless','textless narrative','ukrainian',
  'hebrew','arabic','sanskrit','khmer','romanian','greek','turkish','czech']
const LANG_LABELS: string[] = ['日文','日文','中文','英文','无字','无字','乌克兰语','希伯来语','阿拉伯语','梵文','高棉语','罗马尼亚语',
  '希腊语','土耳其语','捷克语']

export function languages(book: Book): string[] {
  const found: string[] = []
  for (const id of book.tagIds) {
    const label = LANG_LABELS[LANG_IDS.indexOf(id)]
    if (label && !found.includes(label)) found.push(label)
  }
  for (const tag of book.tags) {
    if (tag.type !== 'language') continue
    const val = tag.name.toLowerCase()
    if (val === 'translated' || val === 'translation') continue
    const name = ['zh','zh-cn','zh-tw','zh-hans','zh-hant','中文'].includes(val) ? '中文' :
      ['ja','jp','日文'].includes(val) ? '日文' : ['en','英文'].includes(val) ? '英文' :
      LANG_LABELS[LANG_NAMES.indexOf(val)] ?? tag.name
    if (name && !found.includes(name)) found.push(name)
  }
  return found
}

interface RowData {
  id: number | string
  english_title: string
  japanese_title?: string
  thumbnail: string
  num_pages?: number
  num_favorites?: number
  media_id?: number | string
  tag_ids?: number[]
  blacklisted?: boolean
}

interface PageData {
  number: number
  width: number
  height: number
  path: string
  thumbnail?: string
}

interface ListingData {
  num_pages?: number
  total?: number
  per_page?: number
  result: RowData[]
}

interface DirectoryData {
  num_pages: number
  per_page?: number
  result: Tag[]
}

interface Titles {
  english?: string
  pretty?: string
  japanese?: string
}

interface ImageData {
  path: string
}

interface DetailData {
  id: number | string
  title: Titles
  thumbnail?: ImageData
  cover: ImageData
  num_pages: number
  num_favorites?: number
  media_id?: number | string
  pages: PageData[]
  related?: RowData[]
  tags: Tag[]
  is_favorited?: boolean
  upload_date?: number
  scanlator?: string
}

interface HostData {
  image_servers: string[]
  thumb_servers: string[]
}

interface GrantData {
  expires_at: number
  url: string
}

interface AccountData {
  id: number | string
  username: string
  avatar_url?: string
}

interface HeartData {
  favorited?: boolean
  is_favorited?: boolean
  success?: boolean
  error?: string
}

export class FeedResult {
  books: Book[] = []
  count: number = 1
  total?: number
}

export class Directory {
  items: Tag[] = []
  count: number = 0
}

export class Detail {
  book: Book = new Book()
  pages: Page[] = []
  related: Book[] = []
  favorite?: boolean
}

export class Hosts {
  images: string[] = []
  thumbs: string[] = []
}

export class Login {
  account: Account = new Account()
  avatar: string = ''
}

function positive(n: number): boolean {
  return Number.isSafeInteger(n) && n > 0
}

function numberId(n: number | string): string {
  const value = String(n)
  if (!/^[1-9]\d{0,10}$/.test(value)) throw problem(422)
  return value
}

function count(n: number): number {
  if (!Number.isSafeInteger(n) || n < 0 || n > 100000) throw problem(422)
  return n
}

function label(text?: string, size: number = 1024): string {
  return typeof text === 'string' ? text.trim().substring(0,size) : ''
}

function toBook(row: RowData): Book {
  const b = new Book()
  b.id = numberId(row.id)
  b.sourceId = Number(b.id)
  b.count = count(row.num_pages ?? 0)
  if (b.count > MAX_COUNT || typeof row.english_title !== 'string') throw problem(422)
  b.original = label(row.japanese_title)
  b.title = label(row.english_title) || b.original || '#' + b.id
  b.mediaId = row.media_id === undefined || row.media_id === null ? '' : String(row.media_id).substring(0,100)
  b.cover = mediaPath(row.thumbnail)
  b.favorites = positive(row.num_favorites ?? 0) ? row.num_favorites ?? 0 : 0
  b.hasFavoriteCount = Number.isInteger(row.num_favorites)
  if (Array.isArray(row.tag_ids)) b.tagIds = row.tag_ids.filter(positive).slice(0,1024)
  return b
}

function books(rows: RowData[], offset: number = -1): Book[] {
  if (!Array.isArray(rows) || rows.length > 1000) throw problem(422)
  const seen = new Set<string>()
  const result: Book[] = []
  rows.forEach((row: RowData,i:number) => {
    if (row.blacklisted || seen.has(String(row.id))) return
    const b = toBook(row)
    if (offset >= 0) b.rank = offset + i + 1
    seen.add(b.id)
    result.push(b)
  })
  return result
}

export function decodeFeed(json: string, page: number, kind: string, fallbackSize: number = 0): FeedResult {
  const out = new FeedResult()
  if (kind === 'popular') {
    out.books = books(JSON.parse(json) as RowData[])
    return out
  }
  const data = JSON.parse(json) as ListingData
  out.count = count(data.num_pages ?? 1)
  if (!Array.isArray(data.result) || (out.count === 0 && data.result.length)) throw problem(422)
  const per = data.per_page ?? fallbackSize
  if (fallbackSize && (!positive(per) || per > 1000 || per < data.result.length || !positive(page))) throw problem(422)
  out.books = books(data.result,fallbackSize ? per * (page - 1) : -1)
  if (data.total !== undefined && data.total !== null) {
    if (!Number.isSafeInteger(data.total) || data.total < 0) throw problem(422)
    out.total = data.total
  }
  if (kind === 'favorites') {
    if (!Number.isInteger(data.num_pages) || page > Math.max(1,out.count) || data.result.length !== out.books.length ||
      (out.count > 1 && out.books.length < 1) ||
      (out.total !== undefined && (out.count <= 1 ? out.total !== out.books.length : out.total < out.books.length))) {
      throw problem(422)
    }
  }
  return out
}

export function decodeTags(items: Tag[]): Tag[] {
  if (!Array.isArray(items) || items.length > 1024) throw problem(422)
  const out: Tag[] = []
  const seen = new Set<number>()
  for (const t of items) {
    if (!positive(t.id) || !label(t.name) || !label(t.type)) throw problem(422)
    if (seen.has(t.id)) continue
    seen.add(t.id)
    out.push(new Tag(t.id,label(t.type,40),label(t.name,256),positive(t.count) ? t.count : 0))
  }
  return out
}

export function decodeDirectory(json: string): Directory {
  const page = new Directory()
  const d = JSON.parse(json) as DirectoryData
  const size = d.per_page ?? 1000
  page.count = count(d.num_pages)
  if (!positive(size) || size > 1000 || !Array.isArray(d.result) || d.result.length > size ||
    (d.result.length > 0 && page.count === 0)) throw problem(422)
  page.items = decodeTags(d.result)
  return page
}

export function decodeDetail(text: string, expected: string): Detail {
  const row = JSON.parse(text) as DetailData
  if (numberId(row.id) !== expected || !row.title || !Array.isArray(row.pages) || !positive(row.num_pages) ||
    row.num_pages > MAX_COUNT || row.num_pages !== row.pages.length || !row.cover) throw problem(422)
  const detail = new Detail()
  const b = toBook({id:row.id, english_title:label(row.title.pretty) || label(row.title.english),
    japanese_title:row.title.japanese,thumbnail:row.thumbnail?.path ?? row.cover.path,
    num_pages:row.num_pages,num_favorites:row.num_favorites,media_id:row.media_id})
  b.tags = decodeTags(row.tags)
  b.tagIds = b.tags.map((tag:Tag) => tag.id)
  b.tags.sort((a:Tag,b:Tag) => {
    const left = TAG_TYPES.indexOf(a.type)
    const right = TAG_TYPES.indexOf(b.type)
    return (left < 0 ? 99 : left) - (right < 0 ? 99 : right)
  })
  b.upload = row.upload_date && row.upload_date > 0 && row.upload_date <= 4102444800 ? row.upload_date * 1000 : 0
  b.scanlator = label(row.scanlator,160)
  detail.book = b
  detail.pages = row.pages.sort((a:PageData,b:PageData) => a.number - b.number).map((p:PageData,i:number) => {
    if (p.number !== i + 1 || !positive(p.width) || !positive(p.height) ||
      p.width > 65535 || p.height > 65535 || p.width * p.height > 100000000) throw problem(422)
    let thumb = ''
    if (p.thumbnail) {
      try {
        thumb = mediaPath(p.thumbnail)
      } catch (_) {}
    }
    return new Page(mediaPath(p.path),p.width,p.height,thumb)
  })
  detail.related = books(row.related ?? [])
  detail.favorite = typeof row.is_favorited === 'boolean' ? row.is_favorited : undefined
  return detail
}

export function decodeHosts(json: string): Hosts {
  const out = new Hosts()
  try {
    const data = JSON.parse(json) as HostData
    out.images = cdnList(data.image_servers,false)
    out.thumbs = cdnList(data.thumb_servers,true)
  } catch (_) {
    out.images = cdnList([],false)
    out.thumbs = cdnList([],true)
  }
  return out
}

export function decodeGrant(json: string): string {
  const data = JSON.parse(json) as GrantData
  if (!positive(data.expires_at) || data.expires_at <= Date.now()/1000) throw new Error('下载授权已失效，请重新获取')
  return publicLink(data.url)
}

export function decodeLogin(json: string): Login {
  const value = JSON.parse(json) as AccountData
  const out = new Login()
  out.account.id = 'user-' + numberId(value.id)
  out.account.name = label(value.username,128)
  if (!out.account.name) throw problem(401)
  if (value.avatar_url) {
    try {
      out.avatar = avatarLink(value.avatar_url)
    } catch (_) {}
  }
  return out
}

export function checkHeart(json: string, desired?: boolean): boolean | undefined {
  const error = new Error('收藏状态未确认，请稍后查询')
  const data: HeartData = json.trim().length ? JSON.parse(json) as HeartData : {}
  if (data.success === false || data.error) throw error
  const value = data.favorited ?? data.is_favorited
  if (typeof value === 'boolean') {
    if (desired !== undefined && value !== desired) throw error
    return value
  }
  if (desired !== undefined && (!json.trim() || data.success)) return undefined
  throw error
}
