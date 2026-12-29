import { Book, Tag, isLocal, localDay, normalize, clamp, Preferences, TAG_TYPES, TAG_TITLES } from '../core/Models'
import { languages } from '../net/Codec'

export const MODES: string[] = ['daily','favorites','similar']
export const MODE_NAMES: string[] = ['每日推荐','根据收藏','相似作品']
export const TYPES: string[] = ['tag','character','parody','artist','group']
export const TARGETS: string[] = ['自动','不限','中文','日文','英文']
export const LANG_ID: number[] = [0,0,29963,6346,12227]
const BUILTIN_LANGUAGES: number[] = [6346,168289,29963,12227,165194,165826,145695,160067,141693,171739,163209,158626,156976,145530,142066]
export const CANDIDATE_LIMIT: number = 420

export function key(id:string): string {
  return /^[1-9]\d*$/.test(id) ? 'site-' + id : id
}

export function compare(a:string,b:string): number {
  return a === b ? 0 : a < b ? -1 : 1
}

export function label(tag:Tag): string {
  return TAG_TITLES[TAG_TYPES.indexOf(tag.type)] ?? '标签'
}

export function normal(text:string): string {
  return text.trim().toLowerCase()
}

export function shares(a:Set<string>,b:Set<string>): boolean {
  if (!a.size || !b.size) return false
  for (const item of a) if (b.has(item)) return true
  return false
}

export function add(map:Map<string,number>,name:string,amount:number): void {
  map.set(name,(map.get(name) ?? 0) + amount)
}

export function maximum(map: Map<string,number>,terms:Set<string>): number {
  let result = 0
  for (const v of terms) result = Math.max(result,map.get(v) ?? 0)
  return result
}

export function allMaps(): Map<string,number>[] {
  const result:Map<string,number>[] = []
  for (let i = 0; i < TYPES.length; i++) result.push(new Map<string,number>())
  return result
}

export class Candidate {
  book: Book
  today: number = 0
  week: number = 0
  total: number = 0
  related: boolean = false

  constructor(book:Book) { this.book = book }

  merge(other:Candidate): void {
    if (!this.today || other.today > 0 && other.today < this.today) this.today = other.today
    if (!this.week || other.week > 0 && other.week < this.week) this.week = other.week
    if (!this.total || other.total > 0 && other.total < this.total) this.total = other.total
    this.related = this.related || other.related
    const more = other.book
    if (more.tags.length > this.book.tags.length) this.book.tags = more.tags
    if (!this.book.tagIds.length) this.book.tagIds = more.tagIds
    if (!this.book.mediaId) this.book.mediaId = more.mediaId
    if (!this.book.cover) this.book.cover = more.cover
    if (!this.book.count) this.book.count = more.count
    if (!this.book.hasFavoriteCount && !this.book.favorites) {
      this.book.favorites = more.favorites
      this.book.hasFavoriteCount = more.hasFavoriteCount
    }
  }
}

export class Signal {
  book: Book
  weight: number
  explicit: boolean

  constructor(book:Book, weight:number, explicit:boolean = false) {
    this.book = book
    this.weight = weight
    this.explicit = explicit
  }
}

export class RankInput {
  mode: number
  seed?: Book
  favorites: Book[]
  reading: Signal[] = []
  votes: Signal[] = []
  prefs: Preferences = new Preferences()
  round: number = 0
  day: number = localDay()
  local: boolean = false
  omitted: Set<string> = new Set<string>()
  yesterday: Set<string> = new Set<string>()
  editions: Book[] = []
  known: Map<number,Tag> = new Map<number,Tag>()

  constructor(mode:number, favorites:Book[], seed?:Book) {
    this.mode = mode
    this.favorites = favorites
    this.seed = seed
  }

  diversity(): number { return clamp(this.prefs.discovery,0,50) / 100 }

  language(): string {
    const requested = this.prefs.languages[0]
    if (requested && requested !== '自动') return requested === '不限' ? '' : requested
    if (this.mode === 2 && this.seed) {
      const first = languages(this.seed)[0]
      if (first) return first
    }
    const counts = new Map<string,number>()
    this.favorites.forEach((b:Book,i:number) => {
      for (const lang of languages(b)) if (TARGETS.indexOf(lang) >= 2) add(counts,lang,1 + 0.5 * Math.exp(-i / 45))
    })
    return Array.from(counts.keys()).sort((a:string,b:string) =>
      ((counts.get(b) ?? 0) - (counts.get(a) ?? 0)) || compare(a,b))[0] ?? ''
  }
}

export function opaque(term:string): boolean { return term.startsWith('\u001f') }

export class Traits {
  terms: Set<string>[] = []
  subjects: Set<string> = new Set<string>()
  creators: Set<string> = new Set<string>()

  constructor(book:Book, known:Map<number,Tag>) {
    this.terms = [this.subjects,new Set<string>(),new Set<string>(),this.creators,new Set<string>()]
    const seen = new Set<number>()
    const local = isLocal(book)
    for (const t of book.tags) {
      if (t.id !== 0 && seen.has(t.id)) continue
      seen.add(t.id)
      this.insert(t,local)
    }
    for (const n of book.tagIds) {
      if (seen.has(n) || n <= 0 || BUILTIN_LANGUAGES.includes(n)) continue
      const t = known.get(n)
      if (t) this.insert(t,local)
      else if (!local) this.subjects.add('\u001f' + n)
    }
  }

  private insert(tag:Tag, local:boolean): void {
    let type = tag.type
    if (local) {
      if (type === 'publisher') type = 'group'
      else if (type === 'series') type = 'parody'
      else if (type === 'category') type = 'tag'
    }
    const index = TYPES.indexOf(type)
    const term = normal(tag.name)
    if (index >= 0 && term) this.terms[index].add(term)
  }

  linked(seed:Traits): boolean {
    for (let i=1;i<5;i++) if (shares(this.terms[i],seed.terms[i])) return true
    let n = 0
    let overlap = 0
    for (const t of seed.subjects) {
      if (opaque(t)) continue
      n++
      if (this.subjects.has(t)) overlap++
    }
    return n > 0 && overlap >= Math.min(2,n)
  }
}

function cleanTitle(raw:string): string {
  return normalize(raw.normalize('NFKC').replace(/\s*[\[(【](?:english|chinese|japanese|translated|digital|中文|汉化|漢化|日文|英文|翻譯|翻译)[\])】]\s*/gi,' '))
}

export class Edition {
  names:Set<string> = new Set<string>()
  authors:Set<string> = new Set<string>()
  groups:Set<string> = new Set<string>()
  count:number
  volume:string
  media:string

  constructor(book:Book) {
    const title = cleanTitle(book.title)
    for (const name of [title,cleanTitle(book.original)]) if (name.length >= 2 && !name.startsWith('#')) this.names.add(name)
    for (const t of book.tags) {
      if (t.type === 'artist') this.authors.add(normal(t.name))
      if (t.type === 'group') this.groups.add(normal(t.name))
    }
    this.volume = title.match(/(?:vol\.?|chapter|ch\.?|part|第)\s*[0-9一二三四五六七八九十]+|\d+\s*(?:巻|卷|话|話|冊|册)|\b\d+\s*$/)?.[0] ?? ''
    this.count = book.count
    this.media = book.mediaId === '0' ? '' : book.mediaId
  }

  match(other:Edition): boolean {
    if (this.volume && other.volume && this.volume !== other.volume) return false
    if (this.authors.size && other.authors.size && !shares(this.authors,other.authors)) return false
    if (this.media && this.media === other.media) return true
    return shares(this.names,other.names) && this.count > 0 && this.count === other.count && this.volume === other.volume &&
      (shares(this.authors,other.authors) || !this.authors.size && !other.authors.size && shares(this.groups,other.groups))
  }
}

export class Editions {
  private byName: Map<string,Edition[]> = new Map<string,Edition[]>()

  constructor(books:Book[] = []) { for (const b of books) this.insert(b) }

  private keys(k:Edition): string[] {
    const keys = Array.from(k.names)
    if (k.media) keys.push('\u001emedia' + k.media)
    return keys
  }

  insert(b:Book): void {
    const edition = new Edition(b)
    for (const name of this.keys(edition)) {
      const prior = this.byName.get(name)
      if (prior) prior.push(edition)
      else this.byName.set(name,[edition])
    }
  }

  contains(b:Book): boolean {
    const k = new Edition(b)
    return this.keys(k).some((name:string) => this.byName.get(name)?.some((old:Edition) => k.match(old)) === true)
  }
}

export function eligible(input:RankInput, pool:Candidate[], prefix:Book[] = []): Candidate[] {
  const seen = new Set<string>(input.omitted)
  const seed = input.seed ? new Traits(input.seed,input.known) : undefined
  if (input.seed) seen.add(input.seed.id)
  for (const b of prefix) seen.add(b.id)
  const selected = input.editions.concat(prefix)
  if (input.seed) selected.push(input.seed)
  const editions = input.prefs.filterEditions ? new Editions(selected) : undefined
  const language = input.prefs.languages[0]
  const blocked = new Set<string>((input.prefs.excluded ?? []).map(normal).filter((s:string) => !!s))
  return pool.filter((item:Candidate) => {
    const b = item.book
    if (seen.has(b.id) || b.missing) return false
    seen.add(b.id)
    if (language && TARGETS.indexOf(language) >= 2 && !languages(b).includes(language)) return false
    if (input.prefs.ignore.length > 0) {
      const text = normalize(b.title + ' ' + b.original)
      if (input.prefs.ignore.some((v:string) => text.includes(v))) return false
    }
    if (blocked.size) {
      const known = new Set<number>(b.tags.map((t:Tag) => t.id))
      if (!b.tags.length || !b.tagIds.every((n:number) => known.has(n))) return false
      for (const t of b.tags) {
        const name = normal(t.name)
        if (blocked.has(name) || blocked.has(t.type + ':' + name)) return false
      }
      if (languages(b).some((s:string) => blocked.has(normal(s)))) return false
    }
    if (input.mode === 2 && (!seed || !item.related && !new Traits(b,input.known).linked(seed))) return false
    return !editions?.contains(b)
  })
}
