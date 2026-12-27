import { readFileSync, writeFileSync, mkdirSync } from 'node:fs'
import { resolve, dirname } from 'node:path'
import assert from 'node:assert/strict'
import { Book,Tag } from '../entry/src/main/ets/core/Models.ets'
import { Candidate, RankInput } from '../entry/src/main/ets/explore/Traits.ets'
import { Population } from '../entry/src/main/ets/explore/Profile.ets'
import { Ranker } from '../entry/src/main/ets/explore/Ranker.ets'
const reference=resolve(process.env.NHSHELF_REFERENCE||'./tests/reference')
const cases=JSON.parse(readFileSync(resolve(reference,'NHShelf-Recs-5.4.2-iOS/benchmark/cases.json'),'utf8').replace(/^\ufeff/,''))
const dest=resolve(process.argv[2]||'test-output/rankings/harmony.json')
const start=performance.now()
const times=[]
function predict(row) {
  const tags=new Map()
  function convert(source) {
    const b=new Book()
    b.id=String(source.id)
    b.sourceId=source.id
    b.count=source.pages
    b.favorites=source.likes
    b.hasFavoriteCount=source.hasVoteCount||b.favorites>0
    for(const type of Object.keys(source.tags).sort()) {
      for(const name of source.tags[type]) {
        const key=type+'\x1e'+name
        if(!tags.has(key))tags.set(key,1000000+tags.size)
        b.tags.push(new Tag(tags.get(key),type,name))
        b.tagIds.push(tags.get(key))
      }
    }
    return b
  }
  const saved=row.favorites.map(convert)
  const seeds=row.seeds.map(convert)
  const pool=row.candidates.map(r=>{
    const c=new Candidate(convert(r))
    c.today=r.today||0; c.week=r.week||0; c.total=r.total||0; c.related=!!r.related
    return c
  })
  assert.equal(pool.length,300)
  const base=new Population(pool,new Map())
  function pick(mode,seed) {
    const input=new RankInput(mode,saved,seed)
    input.day=Math.floor(Date.UTC(2026,11,14)/86400000)+719163
    assert.equal(input.day,739964)
    const t=performance.now()
    const result=new Ranker(input,base).rank(pool,12,[],false)
    times.push(performance.now()-t)
    assert.equal(result.length,12)
    assert(result.every(choice=>choice.reason.length>0&&Number.isFinite(choice.score)))
    const ids=result.map(choice=>Number(choice.id))
    assert.equal(new Set(ids).size,12)
    return ids
  }
  return {caseId:row.caseId,daily:pick(0),favorites:pick(1),similarA:pick(2,seeds[0]),similarB:pick(2,seeds[1])}
}
assert.equal(cases.length,48)
const result=cases.map(predict)
const ms=performance.now()-start
mkdirSync(dirname(dest),{recursive:true})
writeFileSync(dest,JSON.stringify(result)+'\n')
times.sort((a,b)=>a-b)
console.log('48 cases, 4 x Top 12, 2304 positions. Production ArkTS with Node',process.version)
console.log('Elapsed',Math.round(ms),'ms. One ranking only p50',times[96].toFixed(2),'ms p95',times[182].toFixed(2),'ms')
