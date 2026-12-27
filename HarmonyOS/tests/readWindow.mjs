import assert from 'node:assert/strict'
import { Shelf,Book,Tag,readRecord } from '../entry/src/main/ets/core/Models.ets'
import { ReadingSession } from '../entry/src/main/ets/core/Reading.ets'
import { displayPart,readFrame,ReadTicket,canReturn,READ_WINDOW_MS } from '../entry/src/main/ets/core/ReadBeacon.ets'
const shelf=new Shelf(),b=new Book()
b.id='local-synthetic'
b.title='合成书名'.repeat(17)
b.tags=[new Tag(0,'artist','合成作者'),new Tag(29963,'language','chinese')]
b.count=100
b.cover='sensitive-private-uri'
let n=0
function ok(msg){console.log('PASS',++n,msg)}
let s=new ReadingSession(shelf,b,68)
s.save()
assert.equal(readFrame(s,false),undefined)
shelf.settings.readWindow=2
const frame=readFrame(s,false)
assert.deepEqual([frame.percent,frame.line,frame.withCover,frame.fallback],[68,'第 68 / 100 页  ·  68%',true,false])
for(const val of [b.cover,b.id])assert(!JSON.stringify(frame).includes(val))
assert.equal(frame.title.length,40)
assert.equal(frame.title.at(-1),'…')
assert.equal(frame.credit,'合成作者  ·  中文')
assert.equal(displayPart('file:///private/example',40),'')
assert.equal(displayPart('https://example.invalid',40),'')
assert.equal(displayPart('一\n 二',20),'一 二')
assert.equal(displayPart('😀'.repeat(9),4),'😀😀😀…')
ok('正式阅读 068/100，封面与作品信息，长标题省略，不传 URI 和文件编号')
shelf.settings.readIdentity=false
assert.equal(readFrame(s,false).title,'')
assert.equal(readFrame(s,false).credit,'')
assert.equal(readFrame(s,false).withCover,true)
shelf.settings.readIdentity=true
ok('独立关闭作品信息仍可显示封面')
const before=JSON.stringify(shelf)
for(const t of [new ReadingSession(shelf,b,5,true),new ReadingSession(shelf,b,7,false,true)]){
  t.save()
  assert.equal(readFrame(t,false),undefined)
}
assert.equal(readFrame(undefined,false),undefined)
assert.equal(readFrame(s,true),undefined)
assert.equal(before,JSON.stringify(shelf))
ok('预览和无痕不生成卡片，原记录不变')
shelf.settings.readWindow=1
shelf.settings.readFallback=true
s.jump(100)
assert.equal(readFrame(s,false).percent,100)
assert.equal(readFrame(s,false).withCover,false)
assert.equal(readFrame(s,false).title,'')
assert.equal(readFrame(s,false).credit,'')
assert.equal(readFrame(s,false).fallback,true)
assert.equal(readRecord(shelf,b.id).completedRun,false)
shelf.records[b.id].completedRun=true
assert.equal(readFrame(s,false),undefined)
shelf.records[b.id].completedRun=false
ok('仅进度、通知后备、临时跳到末页不标完读、自然完成不提醒')
const token='a'.repeat(36)
s.jump(68)
const ticket=new ReadTicket(token,b.id,68,1000)
assert(canReturn(ticket,token,shelf,1500))
assert(!canReturn(ticket,'x'.repeat(36),shelf,1500))
assert(!canReturn(ticket,token,shelf,1000+READ_WINDOW_MS))
assert(!canReturn(ticket,token,new Shelf(),1500))
s.jump(69)
assert(!canReturn(ticket,token,shelf,1500))
ok('同账号有效票据回到原页，过期、猜错、换库、进度变更均拒绝')
const t=new ReadingSession(shelf,b,5,true)
assert.equal(readFrame(t,false),undefined)
t.confirm()
assert.equal(readFrame(t,false).page,5)
shelf.settings.readWindow=0
assert.equal(readFrame(t,false),undefined)
ok('正式确认才更新到第 5 页，关闭后不发')
console.log('TOTAL',n)
