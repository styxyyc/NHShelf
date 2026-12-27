import { Book, Deck, QueueState, QueueItem, Shelf, Vote, Preferences, clamp } from '../core/Models'
import { Card, BookID, keyFor, fromKey, asBook, swiftDate, dateMs } from './Entries'
import { intValue, strings } from './Options'

const MODES:string[] = ['daily','favorites','similar']
const LANGS:string[] = ['自动','不限','中文','日文','英文']

class Row {
  today:number = 0
  week:number = 0
  total:number = 0
  related:boolean = false

  constructor(item:QueueItem) {
    this.today = item.today
    this.week = item.week
    this.total = item.total
    this.related = item.related
  }
}

class Origins {
  seed?:BookID
  fetched:number = 0
  rows:Record<string,Row> = {}
}

class Pack {
  cards:Card[] = []
  index:number = 0
  batch:number = 0
  furthest:number = -1
  issuedDay:number = 0
  reasons:Record<string,string[]> = {}
  origins?:Origins
  harmonyRound?:number

  constructor(shelf:Shelf,d:Deck,seed:string) {
    const origins = new Origins()
    origins.fetched = swiftDate(d.fetched) ?? 0
    if (keyFor(seed)) origins.seed = new BookID(seed)
    this.batch = d.batch
    this.issuedDay = d.day
    this.harmonyRound = d.round
    for (let i = 0; i < d.cards.length; i++) {
      const item = d.cards[i]
      const b = shelf.titles[item.id]
      const key = keyFor(item.id)
      if (!b || !key) continue
      if (i <= d.index) this.index = this.cards.length
      if (i <= d.furthest) this.furthest = this.cards.length
      this.cards.push(new Card(b))
      this.reasons[key] = item.reason.split('  /  ')
      origins.rows[key] = new Row(item)
    }
    if (d.fetched > 0) this.origins = origins
  }
}

class Saved {
  deck:Pack
  previous?:Pack
  seed?:Card
  round:number
  constructor(s:Shelf,q:QueueState) {
    this.deck = new Pack(s,q.current,q.seed)
    if (q.previous.cards.length) this.previous = new Pack(s,q.previous,q.seed)
    if (keyFor(q.seed) && s.titles[q.seed]) this.seed = new Card(s.titles[q.seed])
    this.round = q.round
  }
}

class Config {
  size:number
  variety:number
  language:string = '自动'
  learnReading:boolean
  filterEditions:boolean
  excluded:string[]

  constructor(p:Preferences) {
    this.size = p.batch
    this.variety = p.discovery
    const language = p.languages[0] ?? '自动'
    this.language = LANGS.indexOf(language) >= 2 ? '仅'+language : language
    this.learnReading = p.learn
    this.filterEditions = p.filterEditions
    this.excluded = p.excluded
  }
}

class Reaction {
  card:Card
  time:number
  lessTagIDs?:number[]
  constructor(b:Book,v:Vote) {
    this.card = new Card(b)
    this.time = swiftDate(v.time) ?? 0
    if (v.action === 'skip' && v.scope !== 'similar') this.lessTagIDs = v.tagIds.slice()
  }
}

export class ExploreData {
  deck:Pack
  previous?:Pack
  seed?:Card
  issuedRound:number
  selected:string = 'daily'
  feedback:Record<string,string> = {}
  reactions:Record<string,Reaction> = {}
  exposures:Record<string,number> = {}
  configuration:Config
  saved:Record<string,Saved> = {}

  constructor(s:Shelf) {
    const e = s.explore
    const active = new Saved(s,e.queues[e.mode])
    this.selected = MODES[e.mode]
    this.deck = active.deck
    this.previous = active.previous
    this.seed = active.seed
    this.issuedRound = active.round
    this.configuration = new Config(s.settings)
    for (let i = 0; i < MODES.length; i++) {
      if (i !== e.mode) this.saved[MODES[i]] = new Saved(s,e.queues[i])
    }
    for (const v of e.feedback) {
      const key = keyFor(v.id)
      if (!key) continue
      this.feedback[key] = v.action
      if (s.titles[v.id]) this.reactions[key] = new Reaction(s.titles[v.id],v)
    }
    for (const id of Object.keys(e.seen)) {
      const key = keyFor(id)
      if (key) this.exposures[key] = e.seen[id]
    }
  }
}

function rememberCard(s:Shelf,c:Card):string {
  const b = asBook(c)
  if (!b) return ''
  if (!s.titles[b.id] && !b.missing) s.titles[b.id] = b
  return s.titles[b.id] ? b.id : ''
}

function readPack(s:Shelf,pack?:Pack):Deck {
  const d = new Deck()
  if (!pack || !Array.isArray(pack.cards)) return d
  const known = new Set<string>()
  const i = intValue(pack.index,0,pack.cards.length)
  const far = intValue(pack.furthest,-1,pack.cards.length,i)
  for (let k = 0; k < Math.min(pack.cards.length,200); k++) {
    const id = rememberCard(s,pack.cards[k])
    if (!id || known.has(id)) continue
    known.add(id)
    const item = new QueueItem()
    const key = keyFor(id)
    item.id = id
    item.reason = strings(pack.reasons?.[key],3,120).join('  /  ')
    const r = pack.origins?.rows?.[key]
    if (r) {
      item.today = intValue(r.today,0,100000)
      item.week = intValue(r.week,0,100000)
      item.total = intValue(r.total,0,100000)
      item.related = r.related === true
    }
    if (k <= i) d.index = d.cards.length
    if (k <= far) d.furthest = d.cards.length
    d.cards.push(item)
  }
  d.day = intValue(pack.issuedDay,0,5000000)
  d.fetched = dateMs(pack.origins?.fetched)
  d.batch = intValue(pack.batch,0,2147483647)
  d.round = intValue(pack.harmonyRound,0,1000000)
  return d
}

export function restoreExplore(s:Shelf,e:ExploreData):void {
  if (!e || typeof e !== 'object') return
  const cfg = e.configuration
  const p = s.settings
  if (cfg) {
    p.batch = intValue(cfg.size,1,24,12)
    p.discovery = intValue(cfg.variety,0,50,20)
    const lang = typeof cfg.language === 'string' ? cfg.language.replace(/^仅/,'') : ''
    p.languages = [LANGS.includes(lang) ? lang : '自动']
    p.learn = cfg.learnReading !== false
    p.filterEditions = cfg.filterEditions !== false
    p.excluded = strings(cfg.excluded,200,160)
  }
  const log = s.explore
  log.mode = Math.max(0,MODES.indexOf(e.selected))
  for (let i = 0; i < MODES.length; i++) {
    const q = log.queues[i]
    const saved = e.saved?.[MODES[i]]
    const active = i === log.mode
    if (!active && !saved) continue
    q.current = readPack(s,active ? e.deck : saved?.deck)
    q.previous = readPack(s,active ? e.previous : saved?.previous)
    const seed = active ? e.seed : saved?.seed
    if (seed) q.seed = rememberCard(s,seed)
    q.round = intValue(active ? e.issuedRound : saved?.round,0,1000000,Math.max(q.current.batch,q.previous.batch))
  }
  if (e.exposures) {
    for (const key of Object.keys(e.exposures).slice(0,50000)) {
      const id = fromKey(key)
      if (id) log.seen[id] = intValue(e.exposures[key],0,5000000)
    }
  }
  if (!e.feedback) return
  for (const key of Object.keys(e.feedback).slice(0,50000)) {
    const id = fromKey(key)
    const action = e.feedback[key]
    if (!id || !['like','skip','block'].includes(action)) continue
    const vote = new Vote()
    vote.id = id
    vote.action = action
    vote.scope = 'similar'
    const r = e.reactions?.[key]
    if (r?.card && rememberCard(s,r.card) === id) {
      vote.time = dateMs(r.time)
      if (action === 'skip' && Array.isArray(r.lessTagIDs)) {
        vote.tagIds = r.lessTagIDs.slice(0,2048).filter((n:number) => Number.isSafeInteger(n))
        vote.scope = vote.tagIds.length ? 'tags' : 'only'
      }
    }
    log.feedback.push(vote)
  }
  log.feedback.sort((a:Vote,b:Vote) => b.time-a.time)
}
