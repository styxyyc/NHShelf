import { Book, Deck, QueueItem, Shelf, isLocal } from '../core/Models'
import { RankInput, Candidate } from './Traits'
import { Pool } from './Sources'
import { learnTags, queue } from './Flow'
import { RankingJob } from './RankingJob'

export function shelfCandidates(shelf:Shelf,input:RankInput,now:number):Pool {
  const result = new Pool(input,now)
  for (const b of Object.values(shelf.titles)) {
    if (!isLocal(b) || b.missing || (b.mount && !shelf.mounts.some(v => v.id === b.mount))) continue
    result.add(new Candidate(b))
  }
  return result
}

export function lastFixed(deck:Deck):number {
  return Math.max(deck.index,deck.furthest)
}

export function unseenFavorites(shelf:Shelf):void {
  const deck = queue(shelf).current
  const through = lastFixed(deck)
  deck.cards = deck.cards.filter((v:QueueItem,i:number) => i <= through || !shelf.records[v.id]?.favorite)
}

// 反馈只重排尚未显示的部分。丢失内存池后使用随卡片保存的来源，已过期的热榜不再加分。
export function adjustment(shelf:Shelf,input:RankInput,now:number,old?:Pool):RankingJob {
  const deck = queue(shelf).current
  const end = lastFixed(deck) + 1
  const prefix = deck.cards.slice(0,end).map((v:QueueItem) => shelf.titles[v.id]).filter((b:Book) => !!b)
  const fresh = deck.fetched > 0 && deck.fetched <= now && now-deck.fetched < 14400000 && input.day === deck.day
  input.round = deck.round ?? 0
  const pool = new Pool(input,now)
  if (fresh && old?.fits(input,now) && deck.fetched === old.fetched) {
    for (const c of old.items) pool.add(c)
  }
  for (const v of deck.cards) {
    const b = shelf.titles[v.id]
    if (!b || pool.has(v.id)) continue
    const c = new Candidate(b)
    c.related = v.related
    if (fresh) {
      c.today = v.today ?? 0
      c.week = v.week ?? 0
      c.total = v.total ?? 0
    }
    pool.add(c)
  }
  for (const c of pool.items) learnTags(input,c.book)
  return new RankingJob(input,pool.items,Math.max(0,deck.cards.length-end),prefix)
}

export function replaceTail(shelf:Shelf,deck:Deck,end:number,choices:QueueItem[],items:Candidate[]):boolean {
  if (deck !== queue(shelf).current || end !== lastFixed(deck)+1) return false
  const kept = deck.cards.slice(0,end)
  for (const item of choices) {
    if (shelf.records[item.id]?.favorite || kept.some((v:QueueItem) => v.id === item.id)) continue
    const b = items.find((v:Candidate) => v.book.id === item.id)?.book
    if (!b) continue
    if (!shelf.titles[item.id]) shelf.titles[item.id] = b
    kept.push(item)
  }
  deck.cards = kept
  return true
}
