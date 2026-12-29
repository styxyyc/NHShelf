import { Book, QueueItem, Tag, isLocal } from '../core/Models'
import { languages } from '../net/Codec'
import { Candidate, RankInput, Traits, Signal, Edition, key, compare, normal, label } from './Traits'
import { Population } from './Profile'
import { calculate } from '../core/DiscoveryCore'

function vector(b:Book,known:Map<number,Tag>):string[][] {
  return new Traits(b,known).terms.map((s:Set<string>) => Array.from(s))
}

class Evidence {
  id:string
  pages:number
  terms:string[][]
  weight:number
  explicit:boolean
  constructor(b:Book,input:RankInput,w:number = 0,explicit:boolean = false) {
    this.id = key(b.id)
    this.pages = b.count
    this.terms = vector(b,input.known)
    this.weight = w
    this.explicit = explicit
  }
}

class Row extends Evidence {
  likes?:number
  ranks:number[]
  penalty:number
  language:number
  related:boolean
  duplicates:number[] = []
  constructor(c:Candidate,input:RankInput,lang:string) {
    super(c.book,input)
    if (c.book.favorites > 0 || c.book.hasFavoriteCount) this.likes = c.book.favorites
    this.ranks = [c.today,c.week,c.total]
    this.penalty = !input.mode && input.yesterday.has(c.book.id) ? 14 : 0
    this.language = lang && languages(c.book).includes(lang) ? (input.mode === 1 ? 4 : 1.7) : 0
    this.related = c.related
  }
}

function table(m:Map<string,number>):Record<string,number> {
  const out:Record<string,number> = {}
  m.forEach((n:number,s:string) => { out[s] = n })
  return out
}

class Request {
  op:string = 'rank'
  mode:number
  origin:string
  seed?:string[][]
  local:boolean
  day:number
  round:number
  limit:number
  variety:number
  neutral:number
  frequency:Record<string,number>
  rarity:Record<string,number>
  favorites:Evidence[]
  reading:Evidence[]
  votes:Evidence[]
  prefix:string[][][]
  rows:Row[]
  constructor(input:RankInput,base:Population,pool:Candidate[],limit:number,prefix:Book[]) {
    this.mode=input.mode
    this.day=input.day
    this.round=input.round
    this.limit=limit
    this.variety=input.prefs.discovery
    this.origin=input.seed ? key(input.seed.id) : ''
    if (input.seed) this.seed=vector(input.seed,input.known)
    this.local=input.local || (input.seed !== undefined && isLocal(input.seed))
    this.neutral=input.mode===1 ? base.neutral : 0
    this.frequency=table(base.frequency)
    this.rarity=table(base.rarity)
    this.favorites=input.favorites.map((b:Book)=>new Evidence(b,input))
    this.reading=input.prefs.learn ? input.reading.map((s:Signal)=>new Evidence(s.book,input,s.weight)) : []
    this.votes=input.votes.map((s:Signal)=>new Evidence(s.book,input,s.weight,s.explicit))
    this.prefix=prefix.map((b:Book)=>vector(b,input.known))
    const lang=input.language()
    this.rows=pool.map((c:Candidate)=>new Row(c,input,lang))
    if (input.prefs.filterEditions) {
      const seen=new Map<string,number[]>()
      const editions=pool.map((c:Candidate)=>new Edition(c.book))
      editions.forEach((e:Edition,i:number)=>{
        const keys=Array.from(e.names)
        if (e.media) keys.push('\u001emedia'+e.media)
        for (const name of keys) {
          const matches=seen.get(name) ?? []
          for (const j of matches) if (e.match(editions[j])) {
            this.rows[i].duplicates.push(j)
            this.rows[j].duplicates.push(i)
          }
          matches.push(i)
          seen.set(name,matches)
        }
      })
    }
  }
}

interface RankedChoice {
  index:number
  value:number
  labels:string[]
  points:number[]
  direct:number[]
  charts:number[]
  novelty:number
  connection:number
  positive:number
}

class Reason {
  points:number
  text:string
  constructor(points:number,text:string) { this.points=points; this.text=text }
}

export function rankBatch(input:RankInput,base:Population,pool:Candidate[],limit:number,prefix:Book[]):QueueItem[] {
  const request=new Request(input,base,pool,limit,prefix)
  const picks=JSON.parse(calculate(request)) as RankedChoice[]
  return picks.map((p:RankedChoice)=>{
    const row=request.rows[p.index]
    const book=pool[p.index].book
    const reasons:Reason[]=[]
    const dimensions=['标签','角色','原作','作者','组别']
    for(let i=0;i<5;i++) {
      const term=p.labels[i]
      if (!term || p.points[i]<=0) continue
      const field=isLocal(book) ? book.tags.find((t:Tag)=>normal(t.name)===term) : undefined
      reasons.push(new Reason(p.points[i],(p.direct[i]>0?'相同':'偏好')+(field?label(field):dimensions[i])+' · '+term))
    }
    const names=['今日热门','本周热门','总热门']
    for(let i=0;i<3;i++) if(row.ranks[i]>0) reasons.push(new Reason(p.charts[i],names[i]+' · 第 '+row.ranks[i]+' 名'))
    if(input.mode===2 && row.related) reasons.push(new Reason(7,'站点相关作品'))
    if(p.connection>=9) reasons.push(new Reason(p.connection*0.6,'与收藏作品的题材相近'))
    if(p.positive>5) reasons.push(new Reason(p.positive,'与你喜欢的作品相似'))
    if(p.novelty>0.6) reasons.push(new Reason(6,'熟悉题材的新作者'))
    const item=new QueueItem()
    item.id=book.id
    item.score=p.value
    item.reason=reasons.sort((a:Reason,b:Reason)=>(b.points-a.points)||compare(a.text,b.text))
      .slice(0,3).map((r:Reason)=>r.text).join('  /  ')
    if(!item.reason) item.reason=book.favorites>0 ? book.favorites+' 人收藏' : '探索新作品'
    return item
  })
}
