import { Book, Tag, QueueItem } from '../core/Models'
import { RankInput, Candidate, eligible } from './Traits'
import { Population } from './Profile'
import { rankBatch } from './CoreRanking'

// 只将不可变的这次打分所需的值送入任务池，不跨线程传递书库和账号实例。
export class RankingJob {
  input:RankInput
  tags:Tag[]
  omitted:string[]
  yesterday:string[]
  pool:Candidate[]
  limit:number
  prefix:Book[]
  constructor(input:RankInput,pool:Candidate[],limit:number,prefix:Book[] = []) {
    this.input = input
    this.tags = Array.from(input.known.values())
    this.omitted = Array.from(input.omitted)
    this.yesterday = Array.from(input.yesterday)
    this.pool = pool
    this.limit = limit
    this.prefix = prefix
  }
}

export function rankJob(json:string):string {
  const job = JSON.parse(json) as RankingJob
  const p = job.input
  const input = new RankInput(p.mode,p.favorites,p.seed)
  input.prefs = p.prefs
  input.local = p.local
  input.round = p.round
  input.day = p.day
  input.reading = p.reading
  input.votes = p.votes
  input.editions = p.editions
  input.omitted = new Set<string>(job.omitted)
  input.yesterday = new Set<string>(job.yesterday)
  for (const t of job.tags) input.known.set(t.id,t)
  const base = new Population(job.pool,input.known)
  const candidates = eligible(input,job.pool,job.prefix)
  const cards:QueueItem[] = rankBatch(input,base,candidates,job.limit,job.prefix)
  for (const card of cards) {
    const item = candidates.find((v:Candidate) => v.book.id === card.id)
    if (!item) continue
    card.today = item.today
    card.week = item.week
    card.total = item.total
    card.related = item.related
  }
  return JSON.stringify(cards)
}
