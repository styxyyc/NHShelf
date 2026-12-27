import { readFileSync } from 'node:fs'
import assert from 'node:assert/strict'
import { resolve } from 'node:path'
const root=resolve(process.env.NHSHELF_REFERENCE||'./tests/reference')
const read=file=>JSON.parse(readFileSync(file,'utf8').replace(/^\ufeff/,''))
const produced=read(process.argv[2]||'test-output/rankings/harmony.json')
assert.equal(produced.length,48)
assert.equal(new Set(produced.map(row=>row.caseId)).size,48)
for(const [name,file] of [['iOS',resolve(root,'QA/ios-1.4-ranking.json')],['Windows',resolve(root,'NHShelf-Recs-5.4.2-iOS/benchmark/desktop.json')]]){
  const original=read(file)
  let exact=0,shared=0,complete=0
  for(const mode of ['daily','favorites','similarA','similarB']){
    let same=0,overlap=0,sets=0
    for(const trial of produced) {
      const expected=original.find(row=>row.caseId===trial.caseId)[mode]
      const result=trial[mode]
      const count=result.filter((id,i)=>expected[i]===id).length
      if(count===12)sets++
      same+=count
      overlap+=result.filter(id=>expected.includes(id)).length
    }
    exact+=same;shared+=overlap;complete+=sets
    console.log(name,mode,'exact positions',same,'/ 576, common items',overlap,'/ 576, exact lists',sets,'/ 48')
  }
  if(name==='iOS'&&process.argv.includes('--require-baseline'))assert.equal(exact,2304,'iOS 1.4 固定基线变化')
  console.log(name,'total exact positions',exact,'/ 2304; common items',shared,'/ 2304; exact lists',complete,'/ 192')
}
