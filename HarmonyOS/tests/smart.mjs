// Run with node --import ./tests/loader.mjs ./tests/smart.mjs <Core/samples/smart host oh.node>
import assert from 'node:assert/strict'
import { createRequire } from 'node:module'
import { resolve } from 'node:path'
import { Book, ReadingRecord, Shelf, SmartRule, Tag } from '../entry/src/main/ets/core/Models.ets'
import { decodeShelf } from '../entry/src/main/ets/core/Snapshot.ets'
import { smartBooks } from '../entry/src/main/ets/core/SmartShelf.ets'

const native = createRequire(import.meta.url)(resolve(process.argv[2]))
const calculate = request => native.discovery(new TextEncoder().encode(JSON.stringify(request)).buffer)
const shelf = new Shelf()
shelf.owner = 'user-101'
for (const id of ['local-a','local-b','local-c','local-d','local-missing']) {
  const book = Object.assign(new Book(), { id, title:id, count:12 })
  shelf.titles[id] = book
}
shelf.titles['local-missing'].missing = true
const b = shelf.titles['local-b']
b.title = 'Ｍoon🌙'
b.tags = [new Tag(1,'artist','青森'), new Tag(2,'language','ja')]
for (const id of ['local-b','local-c','local-d']) shelf.records[id] = new ReadingRecord(id)
shelf.records['local-b'].page = 2
shelf.records['local-c'].furthestPage = 8
shelf.records['local-d'].finishedAt = 9
const ids = rule => smartBooks(shelf, Object.assign(new SmartRule(), rule), calculate).map(b => b.id)
assert.deepEqual(ids({}), ['local-a','local-b','local-c','local-d'])
assert.deepEqual(ids({state:'unread'}), ['local-a'])
assert.deepEqual(ids({state:'reading'}), ['local-b','local-c'])
assert.deepEqual(ids({state:'finished'}), ['local-d'])
assert.deepEqual(ids({query:'moon🌙'}), ['local-b'])
assert.deepEqual(ids({minPages:13}), [])
const rule = {state:'reading', query:'森', language:'JA', minPages:12}
shelf.smartRules = [{name:'合成规则', rule}]
const text = JSON.stringify(shelf)
const restored = decodeShelf(text, shelf.owner)
assert.deepEqual(smartBooks(restored, restored.smartRules[0].rule, calculate).map(b => b.id), ['local-b'])
assert.throws(() => decodeShelf(text, 'user-102'))
assert.equal(decodeShelf(JSON.stringify(new Shelf()), 'guest').smartRules, undefined)
console.log('PASS 9 smart shelf checks including owner isolation and snapshot restore')

// Same four editions as Android ShelfRuleTest and CheckSmartRules.ps1.
const mapped = new Shelf()
for (const [id,title,names] of [
  ['again','A',['translated','Japanese']], ['active','B',['中文','zh-CN']],
  ['both','C',['English','korean']], ['none','D',['translated']]
]) {
  mapped.titles[id] = Object.assign(new Book(), {id,title,count:12,
    tags:names.map(name => new Tag(0,'language',name))})
}
mapped.records.again = Object.assign(new ReadingRecord('again'), {page:2,furthestPage:12,finishedAt:9})
mapped.records.active = Object.assign(new ReadingRecord('active'), {page:2,furthestPage:6})
function matches(state, language) {
  const filter = Object.assign(new SmartRule(), {state,language})
  const result = smartBooks(mapped,filter,calculate).map(book => book.id)
  assert.equal(filter.language,language)
  return result
}
assert.deepEqual(matches('finished','ja'), ['again'])
assert.deepEqual(matches('reading','zh'), ['active'])
assert.deepEqual(matches('unread','multi'), ['both'])
assert.deepEqual(matches('unread','und'), ['none'])
assert.deepEqual(matches('finished',' 日文 '), ['again'])
mapped.records.again.finishedAt = 0
assert.deepEqual(matches('reading','ja'), ['again']) // Cleared completion, still has high-water page.
mapped.records.again.completedRun = true
assert.deepEqual(matches('finished','ja'), ['again'])
mapped.titles.none.tagIds = [12227]
assert.deepEqual(matches('unread','en'), ['none'])
mapped.titles.none.tags.push(new Tag(0,'language','Mystery'))
assert.deepEqual(matches('unread','multi'), ['both'])
console.log('PASS 9 completion and language checks')
