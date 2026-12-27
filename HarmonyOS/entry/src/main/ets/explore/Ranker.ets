import { Book, QueueItem, Tag, isLocal } from '../core/Models'
import { languages } from '../net/Codec'
import { CANDIDATE_LIMIT, Candidate, RankInput, Traits, Editions, MODES, label, key, add, shares, normal, compare,
  allMaps, maximum, opaque } from './Traits'
import { Profile, Population, lengthBand } from './Profile'

const SCORES: number[][] = [[16,4,5,6,4,8,36,21],[61,5,6,8,4,6,5,5],[58,12,11,12,4,1,1,1]]
const DIMENSIONS: string[] = ['标签','角色','原作','作者','组别']

export function chart(rank:number): number { return rank > 0 ? 1 / Math.sqrt(1 + (rank-1) / 18) : 0 }

export function dailyHeat(today:number,week:number):number {
  const d = 36 * chart(today)
  const w = 21 * chart(week)
  return d + w - 0.65 * Math.min(d,w)
}

// 与 iOS 端保持相同的 64 位无符号回卷，输入只含标识符中允许的 ASCII 字符。
export function noise(input:RankInput, id:string):number {
  const info = input.day + '|' + MODES[input.mode] + '|' + input.round + '|' +
    (input.seed ? key(input.seed.id) : '') + '|' + key(id)
  const mask = BigInt('18446744073709551615')
  const scale = BigInt('1099511628211')
  let hash = BigInt('14695981039346656037')
  for (let i=0;i<info.length;i++) hash = ((hash ^ BigInt(info.charCodeAt(i))) * scale) & mask
  hash = ((hash ^ (hash >> BigInt(30))) * BigInt('0xbf58476d1ce4e5b9')) & mask
  return Number((hash ^ (hash >> BigInt(27))) % BigInt(10007)) / 10007 - 0.5
}

class Reason {
  points:number
  text:string

  constructor(points:number, text:string) {
    this.points = points
    this.text = text
  }
}

class RowScore {
  book: Book
  traits: Traits
  score: number = 0
  novelty: number = 0
  reasons: Reason[] = []
  jitter: number
  closest: number = 0

  constructor(input:RankInput,book:Book) {
    this.book = book
    this.traits = new Traits(book,input.known)
    this.jitter = noise(input,book.id)
  }

  choice(points:number):QueueItem {
    const result = new QueueItem()
    result.id = this.book.id
    result.score = points
    result.reason = this.reasons.sort((a:Reason,b:Reason) => (b.points - a.points) || compare(a.text,b.text))
      .slice(0,3).map((r:Reason) => r.text).join('  /  ')
    if (!result.reason) result.reason = this.book.favorites > 0 ? this.book.favorites + ' 人收藏' : '探索新作品'
    return result
  }
}

export class Ranker {
  input:RankInput
  profile:Profile
  base: Population
  private seed?:Traits
  private language:string
  private weight:number[]
  private diversity:number
  private strength:number

  constructor(input: RankInput, base: Population) {
    this.input = input
    this.profile = new Profile(input,base)
    this.base = base
    if (input.seed) this.seed = new Traits(input.seed,input.known)
    this.language = input.language()
    this.weight = SCORES[input.mode]
    this.diversity = input.diversity()
    const breadth = input.mode === 2 ? 0.26 : input.mode === 1 ? 0.18 + 0.94 * this.profile.certainty : 1
    this.strength = breadth * (0.64 + 1.8 * this.diversity)
  }

  private dimension(row:RowScore,i:number):number {
    const v = row.traits
    const personal = this.profile.affinity(v,i)
    let direct = this.seed ? this.base.match(v,this.seed,i) : 0
    if (this.seed && !i) direct = 0.75 * direct + 0.25 * this.base.combination(v,this.seed)
    const affinity = this.input.mode === 2 ? 0.98 * direct + 0.02 * personal : personal
    const points = affinity * this.weight[i]
    row.score += points
    if (points > 0) {
      const matched = Array.from(v.terms[i]).filter((term:string) => !opaque(term) &&
        (direct > 0 ? this.seed?.terms[i].has(term) === true : this.profile.weights[i].has(term)))
        .sort((a:string,b:string) => (this.base.weight(b)-this.base.weight(a)) || compare(a,b))
      if (matched.length) {
        const field = isLocal(row.book) ? row.book.tags.find((t:Tag) => normal(t.name) === matched[0]) : undefined
        const title = (direct > 0 ? '相同' : '偏好') + (field ? label(field) : DIMENSIONS[i])
        row.reasons.push(new Reason(points,title + ' · ' + matched[0]))
      }
    }
    return affinity
  }

  private taste(row:RowScore,fit:number):void {
    const v = row.traits
    const p = this.profile
    let best = 0
    let last = 0
    let recurring = 0
    p.anchors.forEach((ref:Traits,i:number) => {
      const strength = this.base.similarity(v,ref) + 0.46 * this.base.combination(v,ref)
      best = Math.max(best,strength)
      last = Math.max(last,strength * Math.exp(-i/18))
    })
    for (const ref of p.longTerm) {
      recurring = Math.max(recurring,this.base.similarity(v,ref) + 0.46 * this.base.combination(v,ref))
    }
    const connection = Math.max(best,recurring * 0.94) * (50 - 33 * p.certainty) + last * (5 + 6 * p.certainty)
    row.score += connection
    if (connection >= 9) row.reasons.push(new Reason(connection * 0.6,'与收藏作品的题材相近'))
    if (v.creators.size && p.creators.size) {
      if (shares(v.creators,p.creators)) {
        row.score += 7 * p.returnRate * Math.min(1,fit + 0.2)
      } else {
        row.novelty = Math.min(1,fit * 1.5) * (1 - p.returnRate)
        row.score += row.novelty * (3 + this.diversity * 12)
        if (row.novelty > 0.6) row.reasons.push(new Reason(6,'熟悉题材的新作者'))
      }
    }
    const max = Math.max(p.lengths[0],p.lengths[1],p.lengths[2],p.lengths[3])
    if (row.book.count > 0 && max > 0) row.score += p.certainty * 2.5 * p.lengths[lengthBand(row.book.count)] / max
  }

  private react(row:RowScore):void {
    let positive = 0
    let negative = 0
    const v = row.traits
    for (let i=0;i<5;i++) {
      if (this.profile.reduced[i].size) {
        for (const term of v.terms[i]) negative = Math.min(negative,this.profile.reduced[i].get(term) ?? 0)
      }
    }
    for (const signal of this.profile.feedback) {
      let match = this.base.similarity(v,signal.traits)
      if (!signal.traits.subjects.size && shares(v.creators,signal.traits.creators)) match = Math.max(match,0.78)
      positive = Math.max(positive,signal.points * match)
      negative = Math.min(negative,signal.points * match)
    }
    row.score += (positive + negative) * (this.input.mode === 2 ? 0.6 : 1)
    if (positive > 5) row.reasons.push(new Reason(positive,'与你喜欢的作品相似'))
  }

  private score(item:Candidate):RowScore {
    const b = item.book
    const row = new RowScore(this.input,b)
    const fit = this.dimension(row,0)
    for (let i=1;i<5;i++) this.dimension(row,i)
    const measured = b.favorites > 0 || b.hasFavoriteCount
    const mode = this.input.mode
    const w = this.weight
    const heat = !measured && !item.total && mode === 1 ? this.base.neutral : Population.popularity(b.favorites)
    row.score += w[5] * Math.max(chart(item.total),0.8 * heat)
    if (mode === 0) {
      row.score += dailyHeat(item.today,item.week)
      if (this.input.yesterday.has(b.id)) row.score -= 14
    } else row.score += w[6] * chart(item.today) + w[7] * chart(item.week)
    const ranks = [item.today,item.week,item.total]
    const names = ['今日热门','本周热门','总热门']
    const weights = [w[6],w[7],w[5]]
    for (let i=0;i<3;i++) {
      if (ranks[i] > 0) row.reasons.push(new Reason(weights[i] * chart(ranks[i]),names[i] + ' · 第 ' + ranks[i] + ' 名'))
    }
    if (mode === 2 && item.related) {
      row.score += 7
      row.reasons.push(new Reason(7,'站点相关作品'))
    }
    if (this.language && languages(b).includes(this.language)) row.score += mode === 1 ? 4 : 1.7
    if (mode === 1) this.taste(row,fit)
    this.react(row)
    return row
  }


  private penalty(row:RowScore,counts:Map<string,number>[],last:Set<string>): number {
    const v = row.traits
    const a = maximum(counts[3],v.creators)
    const immediate = shares(v.creators,last) ? (this.input.mode === 2 ? 16 : 24) : 0
    const repeat = a * 5 + Math.max(0,a-1) * 5 + Math.max(0,a-2) * 27
    const combined = Math.min(10,maximum(counts[4],v.terms[4]) * 2) + Math.min(8,maximum(counts[2],v.terms[2]) * 2)
    let coverage = 0
    let concentration = 0
    let excess = 0
    for (const t of v.subjects) {
      const preference = this.profile.preference.get(t) ?? 0
      const used = counts[0].get(t) ?? 0
      if (!used) coverage += preference
      concentration += Math.min(1,preference * 2) * Math.min(1,used / 4)
      excess += Math.min(1,preference * 2) * Math.max(0,used - 3)
    }
    const pressure = this.input.mode === 1 ? this.profile.certainty : 0
    const d = this.diversity
    const cost = row.closest * (8 + d * 23) + Math.min(18,concentration * d * (4 + 12 * pressure))
    const bonus = Math.min(10,coverage * (1.5 + 6 * d + 2 * pressure)) + (!a && v.creators.size ? 2 : 0)
    const balance = Math.min(25,excess * d * 10) * pressure
    return immediate + this.strength * (repeat + combined + cost + balance - bonus)
  }

  private track(v:Traits,rows:RowScore[],counts:Map<string,number>[]):void {
    for (let i=0;i<5;i++) for (const t of v.terms[i]) add(counts[i],t,1)
    for (const row of rows) row.closest = Math.max(row.closest,this.base.similarity(row.traits,v))
  }

  rank(pool:Candidate[],limit:number,prefix:Book[] = [],collapseEditions:boolean = true): QueueItem[] {
    if (limit <= 0) return []
    const seen = new Set<string>()
    const rows: RowScore[] = []
    const local = this.input.local || (this.input.seed !== undefined && isLocal(this.input.seed))
    for (const item of pool) {
      if (seen.has(item.book.id)) continue
      seen.add(item.book.id)
      rows.push(this.score(item))
      if (local && rows.length === CANDIDATE_LIMIT * 2) {
        rows.sort((a:RowScore,b:RowScore) => b.score - a.score).splice(CANDIDATE_LIMIT)
      }
    }
    if (local && rows.length > CANDIDATE_LIMIT) {
      rows.sort((a:RowScore,b:RowScore) => b.score-a.score).splice(CANDIDATE_LIMIT)
    }
    const selected: QueueItem[] = []
    const counts = allMaps()
    let last = new Set<string>()
    const collapse = collapseEditions && this.input.prefs.filterEditions
    const editions = new Editions()
    for (const card of prefix) {
      const v = new Traits(card,this.input.known)
      this.track(v,rows,counts)
      last = v.creators
      if (collapse) editions.insert(card)
    }
    while (rows.length && selected.length < limit) {
      const first = !prefix.length && !selected.length
      let best = 0
      let high = -Infinity
      for (let i=0;i<rows.length;i++) {
        const row = rows[i]
        const jitter = row.jitter * this.diversity * (first ? 3 : 10)
        const value = row.score + jitter + row.novelty * this.diversity * 8 - (first ? 0 : this.penalty(row,counts,last))
        if (value > high) {
          high = value
          best = i
        }
      }
      const winner = rows.splice(best,1)[0]
      if (collapse) {
        if (editions.contains(winner.book)) continue
        editions.insert(winner.book)
      }
      selected.push(winner.choice(high))
      this.track(winner.traits,rows,counts)
      last = winner.traits.creators
    }
    return selected
  }
}
