import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { exportRules, previewRules } from '../entry/src/main/ets/core/RuleExchange.ets'

const sample = readFileSync(new URL('../../Core/samples/smart/named-rules.json',import.meta.url),'utf8')
const existing = [{name:'未读作品',rule:{state:'finished',query:'',language:'',minPages:0}}]
const plan = previewRules(sample,existing)
assert.equal(existing.length,1)
assert.equal(plan.conflicts,1)
assert.equal(plan.unsupported,1)
assert.deepEqual(plan.additions.map(r => r.name),['日文在读','已读中文'])
assert.deepEqual(plan.additions[0].rule,{state:'reading',query:'月🌙',language:'ja',minPages:12})
const next = existing.concat(plan.additions)
assert.equal(next[0].rule.state,'finished')
assert.deepEqual(previewRules(exportRules(next),[]).additions,next)
assert.equal(previewRules(exportRules(next),next).conflicts,3)

const doc = JSON.parse(sample)
doc.rules.push(doc.rules[0])
doc.rules[1].path = 'synthetic'
doc.rules[2].minPages = -1
const mixed = previewRules(JSON.stringify(doc),[])
assert.equal(mixed.conflicts,1)
assert.equal(mixed.unsupported,3)
assert.deepEqual(mixed.additions.map(r => r.name),['未读作品'])
doc.version = 2
assert.throws(() => previewRules(JSON.stringify(doc),[]))
const data = exportRules([{name:'测试',rule:{state:'all',query:'',language:'日文',minPages:0,path:'synthetic'}}])
assert.deepEqual(JSON.parse(data),{version:1,rules:[{name:'测试',state:'all',query:'',language:'ja',minPages:0,multiOnly:false}]})
console.log('PASS rule preview, conflicts, unsupported conditions, exact export fields and round trip')

const windows = readFileSync(new URL('../../Core/samples/smart/windows-rules.json',import.meta.url),'utf8')
const win = previewRules(windows,[])
assert.deepEqual(win.additions,[{name:'English',rule:{state:'unread',query:'',language:'en',minPages:1}}])
assert.equal(win.unsupported,1)
const collision = previewRules(windows,[{name:'  eNGLish '}])
assert.deepEqual(collision.additions,[])
assert.equal(collision.conflicts,1)
const repeated = JSON.parse(windows)
repeated.rules.push({...repeated.rules[1],name:' english '})
assert.equal(previewRules(JSON.stringify(repeated),[]).conflicts,1)
const english = win.additions[0]
const mixedOutput = exportRules([english,{...english,name:' english '},
  {name:'invalid',rule:{...english.rule,minPages:20001}},{name:'other',rule:{...english.rule,language:'Mystery'}}])
assert.deepEqual(JSON.parse(mixedOutput).rules,[repeated.rules[1]])
console.log('PASS Windows sample, case-insensitive collisions and portable export limits')
