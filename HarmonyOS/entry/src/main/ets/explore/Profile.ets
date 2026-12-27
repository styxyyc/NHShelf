import { RankInput, Candidate, Traits, Signal, shares, add, maximum, allMaps, opaque } from './Traits'
import { clamp, Tag } from '../core/Models'

export class Population {
  rarity: Map<string,number> = new Map<string,number>()
  frequency: Map<string,number> = new Map<string,number>()
  neutral: number = 0

  constructor(pool:Candidate[], known:Map<number,Tag>) {
    const vectors = pool.map((item:Candidate) => new Traits(item.book,known))
    const authors = new Map<string,number>()
    const documents = new Map<string,number>()
    for (const v of vectors) for (const key of v.creators) add(authors,key,1)
    let mass = 0
    for (const v of vectors) {
      const factor = Math.min(1,5 / Math.max(1,maximum(authors,v.creators)))
      mass += factor
      for (const term of v.subjects) {
        add(documents,term,1)
        add(this.frequency,term,factor)
      }
    }
    documents.forEach((n:number,t:string) => {
      const idf = 0.54 * Math.log((pool.length + 2) / (n + 1)) + 0.36
      this.rarity.set(t,clamp(idf,0.36,1.75) * (opaque(t) ? 0.55 : 1))
      this.frequency.set(t,((this.frequency.get(t) ?? 0) + 0.5) / (mass + 1))
    })
    const likes = pool.filter((c:Candidate) => c.book.favorites > 0 || c.book.hasFavoriteCount)
      .map((item:Candidate) => item.book.favorites).sort((a:number,b:number) => a-b)
    this.neutral = likes.length ? Population.popularity(likes[Math.floor(likes.length / 2)]) : 0
  }

  static popularity(n:number):number { return Math.min(1,Math.log1p(Math.max(0,n)) / Math.log(50001)) }

  weight(t:string): number { return this.rarity.get(t) ?? 1 }

  match(a:Traits,b:Traits,d:number):number {
    const x = a.terms[d]
    const y = b.terms[d]
    if (!x.size || !y.size) return 0
    if (d) return shares(x,y) ? 1 : 0
    let common = 0
    let left = 0
    let right = 0
    for (const s of x) {
      const w = this.weight(s)
      if (y.has(s)) common += w
      left += w
    }
    if (common <= 0) return 0
    for (const s of y) right += this.weight(s)
    return common / Math.sqrt(left * right)
  }

  similarity(a:Traits,b:Traits):number {
    return 0.62 * this.match(a,b,0) + 0.09 * this.match(a,b,1) + 0.10 * this.match(a,b,2) +
      0.14 * this.match(a,b,3) + 0.05 * this.match(a,b,4)
  }

  combination(a:Traits,b:Traits):number {
    let evidence = 0
    for (const t of a.subjects) if (b.subjects.has(t)) evidence += Math.max(0,this.weight(t) - 0.60)
    return Math.min(1,Math.max(0,evidence - 0.75) / 3.4)
  }
}

export class Reaction {
  traits: Traits
  points: number

  constructor(traits:Traits,points:number) {
    this.traits = traits
    this.points = points
  }
}

export function lengthBand(pages:number):number {
  return pages <= 12 ? 0 : pages <= 32 ? 1 : pages <= 64 ? 2 : 3
}

export class Profile {
  weights: Map<string,number>[] = allMaps()
  recent: Map<string,number> = new Map<string,number>()
  preference: Map<string,number> = new Map<string,number>()
  anchors: Traits[] = []
  longTerm: Traits[] = []
  feedback: Reaction[] = []
  reduced: Map<string,number>[] = allMaps()
  creators: Set<string> = new Set<string>()
  returnRate: number = 0
  certainty: number = 0
  lengths: number[] = [0,0,0,0]
  private mass: number = 0
  private recentMass: number = 0
  private counts: Map<string,number> = new Map<string,number>()

  private learn(v:Traits,weight:number,fresh:number):void {
    if (!(weight > 0)) return
    for (let i=0;i<5;i++) {
      const share = weight / Math.sqrt(Math.max(1,v.terms[i].size))
      for (const term of v.terms[i]) add(this.weights[i],term,share)
    }
    if (v.subjects.size > 0) {
      this.mass += weight
      this.recentMass += fresh
      for (const term of v.subjects) {
        add(this.counts,term,weight)
        add(this.recent,term,fresh)
      }
    }
  }

  constructor(input:RankInput, base:Population) {
    const visits = new Map<string,number>()
    const seen = new Set<string>()
    let previous = new Set<string>()
    let run = 0
    let returned = 0
    const stride = Math.max(1,Math.trunc((input.favorites.length - 24) / 12))
    const anchors = new Map<string,number>()
    for (const b of input.favorites) {
      if (seen.has(b.id)) continue
      const i = seen.size
      seen.add(b.id)
      const v = new Traits(b,input.known)
      const changed = v.creators.size > 0 && !shares(v.creators,previous)
      if (changed) {
        run++
        if (Array.from(v.creators).some((key:string) => run - (visits.get(key) ?? run) >= 3)) returned++
        for (const key of v.creators) visits.set(key,run)
        previous = v.creators
      }
      for (const name of v.creators) this.creators.add(name)
      const strength = (1 + 0.5 * Math.exp(-i / 45)) * (changed || !v.creators.size ? 1 : 0.6)
      this.learn(v,strength,strength * Math.exp(-i / 17))
      if (this.anchors.length < 24 && maximum(anchors,v.creators) < 8) {
        this.anchors.push(v)
        for (const name of v.creators) add(anchors,name,1)
      }
      if (i >= 24 && (i-24) % stride === 0 && this.longTerm.length < 12) this.longTerm.push(v)
      if (b.count > 0) this.lengths[lengthBand(b.count)] += strength
    }
    this.returnRate = returned / Math.max(1,run)
    this.certainty = this.mass / (this.mass + 11)
    if (input.prefs.learn) {
      for (const signal of input.reading.slice(0,40)) {
        const v = new Traits(signal.book,input.known)
        const w = signal.weight * (seen.has(signal.book.id) ? 0.4 : 1)
        this.learn(v,0.65 * w,0.45 * w)
        if (w > 0.1) this.feedback.push(new Reaction(v,5.5 * w))
      }
    }
    for (const signal of input.votes.slice(0,80)) this.react(signal,input,seen)
    for (const weights of this.weights) {
      let largest = 0
      weights.forEach((val:number) => { largest = Math.max(largest,val) })
      if (largest > 0) {
        const top = Math.log1p(largest)
        weights.forEach((val:number,key:string) => { weights.set(key,Math.log1p(val) / top) })
      }
    }
    this.counts.forEach((support:number,term:string) => {
      const p = Math.max(0.002,base.frequency.get(term) ?? 0.01)
      const long = (support + 3 * p) / (this.mass + 3)
      const recent = ((this.recent.get(term) ?? 0) + 3 * p) / (this.recentMass + 3)
      const confidence = support / (support + 2)
      const lift = Math.max(0,Math.log((0.67 * long + 0.33 * recent) / p))
      const reliable = Math.min(1,lift / 1.9) * (0.35 + 0.65 * confidence)
      const history = (this.weights[0].get(term) ?? 0) * Math.min(1,base.weight(term) / 1.55)
      const ratio = Math.min(1,support / Math.max(1,this.mass))
      const smooth = 0.7 * reliable + 0.3 * history
      const prior = Math.min(1,Math.sqrt(ratio)) * Math.min(1,6 * Math.sqrt(p))
      this.preference.set(term,(smooth * this.certainty + prior * (1-this.certainty)) * Math.min(1,(1-p) * 1.6))
      this.recent.set(term,Math.min(1,Math.max(0,recent - long) * 3))
    })
  }

  private react(signal:Signal,input:RankInput,seen:Set<string>):void {
    const v = new Traits(signal.book,input.known)
    const w = signal.weight
    if (signal.explicit && w < 0) {
      for (let i=0;i<5;i++) {
        for (const term of v.terms[i]) this.reduced[i].set(term,Math.min(this.reduced[i].get(term) ?? 0,w * 38))
      }
      return
    }
    if (w > 0) {
      const boost = seen.has(signal.book.id) ? 1.5 : 3
      this.learn(v,boost * w,boost * w)
    }
    this.feedback.push(new Reaction(v,(w > 0 ? 30 : 38) * w))
  }

  affinity(v:Traits,i:number):number {
    if (i !== 0) return maximum(this.weights[i],v.terms[i])
    const terms:number[] = []
    for (const t of v.subjects) {
      const fit = (this.preference.get(t) ?? 0) + 0.14 * (this.recent.get(t) ?? 0)
      if (fit > 0) terms.push(fit)
    }
    const best = terms.sort((a:number,b:number) => b-a).slice(0,4).reduce((a:number,b:number) => a+b,0)
    return Math.min(1,best / Math.min(3.6,Math.max(2,Math.sqrt(v.subjects.size))))
  }
}
