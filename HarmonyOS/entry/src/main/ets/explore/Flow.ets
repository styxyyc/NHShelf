import { Book, Deck, QueueItem, QueueState, Shelf, Vote, Tag, ReadingRecord, isLocal, clamp,
  inSection, localDay, mergeBook } from '../core/Models'
import { readingSignal } from '../core/Reading'
import { RankInput, Candidate, Signal, key, compare, TYPES } from './Traits'

export function queue(shelf:Shelf):QueueState {
  return shelf.explore.queues[shelf.explore.mode]
}

export function changeMode(shelf:Shelf,mode:number,seed?:Book):void {
  if (![0,1,2].includes(mode)) return
  shelf.explore.mode = mode
  if (mode === 2 && seed) {
    const fresh = queue(shelf)
    if (fresh.seed !== seed.id) {
      shelf.explore.queues[2] = new QueueState()
      shelf.explore.queues[2].seed = seed.id
    }
    if (!shelf.titles[seed.id] || shelf.titles[seed.id].tags.length <= seed.tags.length) {
      shelf.titles[seed.id] = mergeBook(shelf.titles[seed.id],seed)
    }
  }
}

export function shown(shelf:Shelf,id:string,day:number,hidden:boolean):boolean {
  const deck = queue(shelf).current
  if (hidden || !shelf.settings.history || deck.cards[deck.index]?.id !== id) return false
  if (shelf.explore.seen[id] === day && deck.furthest >= deck.index) return false
  shelf.explore.seen[id] = day
  deck.furthest = Math.max(deck.index,deck.furthest)
  return true
}

export function prune(shelf:Shelf,today:number):void {
  const seen:Record<string,number> = {}
  for (const id of Object.keys(shelf.explore.seen)) {
    const date = shelf.explore.seen[id]
    if (today-date < 14 && today >= date) seen[id] = date
  }
  shelf.explore.seen = seen
}

export function switchDeck(shelf:Shelf):boolean {
  const q = queue(shelf)
  if (!q.previous.cards.length) return false
  const old = q.current
  q.current = q.previous
  q.previous = old
  return true
}

export function publish(shelf:Shelf,choices:QueueItem[],pool:Candidate[],day:number,round:number,
  nextRound:number,fetched:number):void {
  if (!choices.length) return
  const byId = new Map<string,Candidate>()
  for (const c of pool) byId.set(c.book.id,c)
  const q = queue(shelf)
  const latest = new Deck()
  latest.batch = Math.max(q.current.batch,q.previous.batch) + 1
  latest.day = day
  latest.round = round
  latest.fetched = fetched
  for (const choice of choices) {
    const candidate = byId.get(choice.id)
    if (!candidate) continue
    const old = shelf.titles[choice.id]
    if (!old || !isLocal(old)) shelf.titles[choice.id] = mergeBook(old,candidate.book)
    latest.cards.push(choice)
  }
  if (!latest.cards.length) return
  if (q.current.cards.length && q.previous.batch <= q.current.batch) q.previous = q.current
  q.current = latest
  q.round = nextRound
}

function removeCard(deck:Deck,id:string):void {
  const i = deck.cards.findIndex((v:QueueItem) => v.id === id)
  if (i < 0) return
  deck.cards.splice(i,1)
  if (deck.index > i) deck.index--
  deck.index = clamp(deck.index,0,Math.max(0,deck.cards.length - 1))
  if (deck.furthest >= i) deck.furthest--
}

export function forget(shelf:Shelf,id:string,deleted:boolean = false):void {
  for (const state of shelf.explore.queues) {
    removeCard(state.current,id)
    removeCard(state.previous,id)
    if (deleted && state.seed === id) {
      state.current = new Deck()
      state.previous = new Deck()
      state.seed = ''
      state.round = 0
    }
  }
  if (deleted) {
    undo(shelf,id)
    shelf.explore.seen[id] = 0
  }
}

export function undo(shelf:Shelf,id:string):void {
  shelf.explore.feedback = shelf.explore.feedback.filter((v:Vote) => v.id !== id)
}

export function canVoteOn(tag:Tag):boolean {
  return TYPES.includes(tag.type) || ['category','publisher','series'].includes(tag.type)
}

export function react(shelf:Shelf,expected:string,action:string,scope:string = 'similar',
  tags:number[] = [],now:number = Date.now()):boolean {
  const deck = queue(shelf).current
  const book = shelf.titles[expected]
  if (!book || deck.cards[deck.index]?.id !== expected || !['like','skip','block'].includes(action)) return false
  const existing = shelf.explore.feedback.find((v:Vote) => v.id === expected)
  const vote = new Vote()
  vote.id = expected
  vote.action = action
  vote.time = now
  vote.scope = scope
  if (action === 'skip' && scope === 'tags') {
    vote.tagIds = book.tags.filter((t:Tag) => canVoteOn(t) && tags.includes(t.id)).map((t:Tag) => t.id)
    if (!vote.tagIds.length) return false
  }
  undo(shelf,expected)
  if (existing?.action === 'like' && action === 'like') return true
  shelf.explore.feedback.unshift(vote)
  if (action === 'block') forget(shelf,expected)
  return true
}

function reserve(input:RankInput,deck:Deck):void {
  if (deck.day && input.day - deck.day >= 14) return
  for (const item of deck.cards) input.omitted.add(item.id)
}

function withheld(input:RankInput,shelf:Shelf,newBatch:boolean):void {
  const e = shelf.explore
  const state = queue(shelf)
  for (const t of shelf.transfers) input.omitted.add(t.id)
  for (const v of e.feedback) input.omitted.add(v.id)
  for (const id of Object.keys(e.seen)) if (input.day - e.seen[id] < 14) input.omitted.add(id)
  if (newBatch && (input.mode !== 0 || state.current.day === input.day)) reserve(input,state.current)
  if (input.mode !== 0 || state.previous.day === input.day) reserve(input,state.previous)
  if (!input.local) {
    e.queues.forEach((q:QueueState,i:number) => {
      if (i !== input.mode && (i > 0 || q.current.day === input.day)) reserve(input,q.current)
    })
  }
  if (input.mode === 0) {
    for (const deck of [state.current,state.previous]) {
      if (deck.day === input.day - 1) for (const card of deck.cards) input.yesterday.add(card.id)
    }
  }
}

function voteSignal(v:Vote,b:Book,now:number):Signal | undefined {
  if (v.action === 'block' || (v.action === 'skip' && v.scope === 'only')) return undefined
  const weight = Math.pow(0.5,Math.max(0,now-v.time) / (30 * 86400000))
  if (v.action === 'skip' && v.scope === 'tags') {
    const traits = new Book()
    traits.id = b.id
    traits.tags = b.tags.filter((t:Tag) => v.tagIds.includes(t.id))
    traits.tagIds = traits.tags.map((t:Tag) => t.id)
    return traits.tags.length ? new Signal(traits,-weight,true) : undefined
  }
  return new Signal(b,v.action === 'like' ? weight : -weight)
}

export function learnTags(input:RankInput,book:Book): void {
  if (isLocal(book)) return
  for (const t of book.tags) if (t.id > 0) input.known.set(t.id,t)
}

export function profileFor(shelf:Shelf,newBatch:boolean,now:number = Date.now()):RankInput {
  const e = shelf.explore
  const seed = shelf.titles[queue(shelf).seed]
  const favorites = inSection(shelf,1)
  // 本机种子的书名、路径和 ComicInfo 文本不自动交给站点。
  const local = !!seed && isLocal(seed) || e.mode === 1 && favorites.length > 0 && favorites.every(isLocal)
  const disliked = new Set<string>(e.feedback.filter((v:Vote) => v.action !== 'like').map((v:Vote) => v.id))
  const input = new RankInput(e.mode,favorites.filter((b:Book) => isLocal(b) === local && !disliked.has(b.id)),seed)
  input.local = local
  input.prefs = shelf.settings
  input.day = localDay(now)
  input.round = queue(shelf).round
  withheld(input,shelf,newBatch)
  const history:ReadingRecord[] = []
  for (const b of Object.values(shelf.titles)) {
    if (isLocal(b) !== local) continue
    const row = shelf.records[b.id]
    if (b.missing || row?.favorite || row?.wasFavorite || row?.laterAt || row?.finishedAt ||
       !local && (b.downloaded || row?.wasDownloaded)) {
      input.omitted.add(b.id)
      if (shelf.settings.filterEditions) input.editions.push(b)
    }
    if (row?.lastRead && !disliked.has(b.id) && shelf.settings.learn && readingSignal(row,b.count,now) > 0) history.push(row)
  }
  history.sort((a:ReadingRecord,b:ReadingRecord) => b.evidenceAt-a.evidenceAt || compare(key(a.id),key(b.id)))
  for (const r of history.slice(0,40)) {
    const book = shelf.titles[r.id]
    input.reading.push(new Signal(book,readingSignal(r,book.count,now)))
  }
  for (const vote of e.feedback) {
    const b = shelf.titles[vote.id]
    if (!b || isLocal(b) !== local) continue
    const signal = voteSignal(vote,b,now)
    if (signal) input.votes.push(signal)
    if (input.votes.length >= 80) break
  }
  for (const b of input.favorites) learnTags(input,b)
  for (const sig of input.votes.concat(input.reading)) learnTags(input,sig.book)
  if (seed) learnTags(input,seed)
  return input
}


export function setLearning(shelf:Shelf,enabled:boolean):void {
  shelf.settings.learn = enabled
  if (enabled) return
  for (const record of Object.values(shelf.records)) {
    record.learned = 0
    record.evidenceAt = 0
    record.evidence = []
  }
}

export function clearFeedback(shelf:Shelf):void {
  shelf.explore.feedback = []
  shelf.explore.seen = {}
}
