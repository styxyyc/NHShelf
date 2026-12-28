import { strict as assert } from 'node:assert'
import { readFileSync as read, existsSync } from 'node:fs'
import { createHash } from 'node:crypto'
import { join } from 'node:path'
import { deflateRawSync } from 'node:zlib'
import { Book, Page, Shelf, ReadingRecord, readRecord, inSection, editRecord, setMarked } from '../entry/src/main/ets/core/Models.ets'
import { ComicZip, natural, safeMember, visibleMember, utf8, applyMetadata } from '../entry/src/main/ets/core/Archive.ets'
import { crc32, inflate } from '../entry/src/main/ets/core/Inflate.ets'
import { PagePlan, ReadingSession, continueAction, tapAction, swipeAction, readingSignal, markFinished, usePairs } from '../entry/src/main/ets/core/Reading.ets'

const root = process.env.NHSHELF_REFERENCE || './tests/reference'
// 以下为 R2 中三张原始 PNG 的独立 SHA-256。转交包只需携带 CBZ。
const tideDigests = [
  'dce6b9c788fa9bb5dc1e6e2e547eb811f7ac019b67d5ad47b19e0df913dee34f',
  'beece44e8fa11e1a2b7e09db0799637ad46b6318be1408d381da387df38b572b',
  '8e3f6b84d0e63c86919562f664617f44f407434a746e2a5e2c6135467418917f'
]
const source = bytes => ({length:bytes.length,read:(at,size)=>new Uint8Array(bytes.buffer,bytes.byteOffset + at,size)})
let n=0
function test(name, body) {
  const t = performance.now()
  body()
  console.log('PASS', ++n, name, Math.round(performance.now()-t) + ' ms')
}
let sample
for (const [archive,length] of [['Tide-demo',3],['Pages-100',100]]) {
  test(archive+' / 解包、自然顺序、元数据与逐页 CRC',()=>{
    const bytes = read(join(root,'QA',archive+'.cbz'))
    const src=source(bytes), zip=new ComicZip(src), b=new Book()
    zip.metadata(src,b)
    assert.equal(zip.pages.length, length)
    assert(b.title.length>0)
    if(length===3){
      assert.equal(b.title,'潮汐来信')
      assert.deepEqual(zip.pages.map(x=>x.name),['1.png','2.png','10.png'])
      assert(b.tags.some(t=>t.type==='language'&&t.name==='zh'))
      assert(b.tags.some(t=>t.type==='series'&&t.name==='海岸记事'))
    } else {
      assert.deepEqual(zip.pages.map(x=>x.name),Array.from({length},(_,i)=>String(i+1)+'.png'))
      sample=bytes
    }
    let dims
    for (const [i,meta] of zip.pages.entries()){
      const img=Buffer.from(zip.extract(src,meta))
      assert.equal(img.toString('hex',0,8),'89504e470d0a1a0a')
      dims=[img.readUInt32BE(16),img.readUInt32BE(20)]
      assert(dims[0]>0&&dims[1]>0)
      if(length===3) {
        assert.equal(createHash('sha256').update(img).digest('hex'),tideDigests[i])
        const original=join(root,'NHShelf-iOS/NHShelf/Resources/Tide-'+(i+1)+'.png')
        if(existsSync(original))assert(img.equals(read(original)))
      }
    }
    console.log(' ',b.title, length, dims.join('×'), zip.expanded,'bytes')
  })
}
test('拒绝越界、软链、截断、加密包与篡改',()=>{
  for (let name of ['/abc.png','../a','C:/x','a\\x','a/../b','x\0y']) assert(!safeMember(name))
  for (let name of ['.DS_Store','__MACOSX/x','a/.thumb']) assert(!visibleMember(name))
  const zip = new ComicZip(source(sample))
  assert.throws(()=>new ComicZip(source(sample.slice(0,-5))))
  for (const change of [b=>b.writeUInt16LE(1,zip.directory+8),b=>b.writeUInt32LE(0xa0000000,zip.directory+38),
     b=>b.write('../',zip.directory+46),b=>b.writeUInt32LE(0xffffffff,b.length-10)]) {
    const b=Buffer.from(sample); change(b); assert.throws(()=>new ComicZip(source(b)))
  }
  const b=Buffer.from(sample), item=zip.pages[0]
  zip.extract(source(b),item)
  b[item.start+15] ^= 1
  assert.throws(()=>zip.extract(source(b), item))
})
test('Deflate 三种块类型、限制与 CRC32',()=>{
  assert.equal(crc32(Buffer.from('123456789')),0xcbf43926)
  let seed=99
  for(let length of [1,7,256,3000,65537,260000]){
    const buf=Buffer.from(Array.from({length},(_,i)=>(seed=(Math.imul(48271,seed)+17)>>>0)>>> (i%19===0?24:29)))
    for (let options of [{level:0},{level:6,strategy:4},{level:9}]) {
      const zipped=deflateRawSync(buf,options)
      assert(buf.equals(inflate(zipped,length)))
      assert.throws(()=>inflate(zipped,length+1))
      assert.throws(()=>inflate(zipped,length-1))
      assert.throws(()=>inflate(zipped.subarray(0,zipped.length-1),length))
    }
  }
})
test('XML 安全、实体及超长数字文件名',()=>{
  const b=new Book()
  applyMetadata('<ComicInfo><Title>A&amp;B &#x1F30A;<![CDATA[ · <1>]]></Title><Writer>莫,莫</Writer><Web>https://nhentai.net/g/123/</Web></ComicInfo>',b)
  assert.equal(b.title,'A&B 🌊 · <1>');assert.equal(b.tags.length,1);assert.equal(b.sourceId,123)
  for (const x of ['<!DOCTYPE bad><ComicInfo><Title>Z</Title></ComicInfo>','<ComicInfo><Title>E</Bad></ComicInfo>','<ComicInfo><Title>Y</Title></ComicInfo><ComicInfo></ComicInfo>']) applyMetadata(x,b)
  assert.equal(b.title,'A&B 🌊 · <1>'); assert.equal(utf8(Buffer.from('🎐日本語中文')),'🎐日本語中文')
  assert(natural('1/99999999999999999999','1/100000000000000000000')<0)
})
const pages = Array.from({length:100},(_,i)=>new Page(String(i+1),800,1200))
const singles=new PagePlan(pages,false,false)
const b=Object.assign(new Book(),{id:'local-test',title:'百页',count:100})
for(const [mode,pair,rtl] of [['单页',false,false],['双页',true,false],['条漫',false,false],['右到左',false,true],['双页右到左',true,true]]){
  test('03 进度重启序列 · '+mode,()=>{
    const plan=new PagePlan(pages,pair,rtl)
    let shelf=new Shelf()
    const reopen=()=>{shelf=JSON.parse(JSON.stringify(shelf));return new ReadingSession(shelf,b)}
    let r=new ReadingSession(shelf,b)
    r.jump(68)
    assert.equal(reopen().page,68)
    const snapshot=JSON.stringify(shelf)
    for(let p of [5,100]){
      const look = new ReadingSession(shelf,b,p,true)
      look.save()
      look.travel(plan.neighbor(p,p===5?1:-1),plan)
      look.jump(100)
      look.reachEnd(plan)
      assert.equal(JSON.stringify(shelf),snapshot)
      assert.equal(reopen().page,68)
    }
    const begin=new ReadingSession(shelf,b,5,true)
    assert(begin.confirm())
    assert.equal(readRecord(shelf,b.id).page,5)
    assert(begin.travel(6,plan))
    assert.equal(reopen().page,6)
    const before=JSON.stringify(shelf)
    const priv=new ReadingSession(shelf,b,79,false,true)
    priv.save();priv.jump(98);priv.travel(99,plan);priv.travel(100,plan);priv.reachEnd(plan)
    assert.equal(JSON.stringify(shelf),before)
    assert.equal(reopen().page,6)
    shelf.settings.history=false
    const hidden=new ReadingSession(shelf,b,100,true)
    hidden.confirm();hidden.jump(66)
    assert.equal(reopen().page,6)
    assert.equal(readRecord(shelf,b.id).finishedAt,0)
  })
}
test('末页跳转与顺序阅读、历史完读、重读',()=>{
  let s=new Shelf(), r=new ReadingSession(s,b)
  r.jump(100); assert(!r.reachEnd(singles));assert.equal(readRecord(s,b.id).finishedAt,0)
  r.jump(99);r.travel(100,singles,12345)
  assert.equal(readRecord(s,b.id).finishedAt,12345)
  let again=new ReadingSession(s,b)
  assert.equal(again.page,1);again.save(); assert(!readRecord(s,b.id).completedRun)
  assert.equal(inSection(s,6).length,1)
  markFinished(readRecord(s,b.id),false);assert.equal(inSection(s,6).length,0)
  const pair=new PagePlan(pages,true,true,1)
  again.jump(97);again.travel(99,pair);assert.deepEqual(pair.visible(99),[100,99])
  assert.equal(readRecord(s,b.id).finishedAt,0);assert(again.reachEnd(pair))
})
test('卡片双热区、滑动阈值、缩放冲突与 RTL',()=>{
  assert.equal(continueAction(false,0),'detail');assert.equal(continueAction(true,3),'resume')
  assert.equal(continueAction(true,-15),'ignore')
  let o=new Shelf().settings.reader
  assert.equal(tapAction(.99,o,1),1);o.rtl=true;assert.equal(tapAction(.99,o,1),-1)
  assert.equal(tapAction(.01,o,1.5),0);assert.equal(swipeAction(60,5,1,1,true),1)
  assert.equal(swipeAction(60,5,2,1,true),0);assert.equal(swipeAction(60,5,1,2,true),0)
  assert.equal(swipeAction(60,50,1,1,false),0)
  assert(usePairs(o,1230,840));assert(!usePairs(o,440,800))
  assert.deepEqual(singles.prefetch(99,5,true),[100,98,97,96])
  let wide=pages.slice();wide[2]=new Page('3',1200,600)
  assert.deepEqual(new PagePlan(wide,true,false).visible(3),[3])
})
test('书签、账号隔离和 25% 学习门槛',()=>{
  const s=new Shelf(), other=new Shelf()
  let r=new ReadingSession(s,b); for(let i=2;i<=24;i++) r.travel(i,singles,1000)
  const rec=editRecord(s,b)
  assert.equal(readingSignal(rec,100,1000),0)
  r.travel(25,singles,1000)
  assert.equal(readingSignal(rec,100,1000),.25)
  assert.equal(readingSignal(rec,100,1000+14*86400000),.125)
  setMarked(rec,5);setMarked(rec,2);setMarked(rec,5);assert.deepEqual(rec.marks,[2])
  assert.equal(inSection(other,4).length,0);assert.equal(inSection(s,4).length,1)
})
import { ReadingDelta, decodeAccounts, decodeShelf, replay } from '../entry/src/main/ets/core/Snapshot.ets'
test('中断重启、损坏快照、账号边界与重复回放',()=>{
  const s=new Shelf()
  let r=new ReadingRecord(b.id)
  r.page=68
  const line=JSON.stringify(new ReadingDelta(1,r,b))
  const saved=JSON.stringify(s)
  assert.throws(()=>decodeShelf(saved,'user-7'))
  assert.throws(()=>decodeShelf(saved.slice(0,-1),'guest'))
  assert.throws(()=>decodeAccounts('{"active":"../user","users":[]}'))
  const resumed=decodeShelf(saved,'guest')
  assert.equal(replay(resumed,line+'\n'+line.slice(0,50)),1)
  assert.equal(readRecord(resumed,b.id).page,68)
  r.page=6
  const later=JSON.stringify(new ReadingDelta(3,r))
  assert.equal(replay(resumed,line+'\n'+later+'\n'+line),1)
  assert.equal(readRecord(resumed,b.id).page,6)
  assert.equal(replay(decodeShelf(JSON.stringify(resumed),'guest'),line+'\n'+later),0)
})
import { StripGeometry, Transform } from '../entry/src/main/ets/core/Geometry.ets'
test('一千页条漫旋转、页内锚点与双指缩放边界',()=>{
 const pages=Array.from({length:1000},(_,i)=>new Page(String(i),800,i%2===0?1200:960))
 const strip=new StripGeometry(pages)
 const top=strip.fromPage(501,.52,820,920)
 assert.equal(strip.pageAt(top,820,920),501)
 const fraction=strip.fraction(501,top,820,920)
 const rotated=strip.fromPage(501,fraction,410,760)
 assert.equal(strip.pageAt(rotated,410,760),501)
 assert(Math.abs((rotated+760*.32)/410-(top+920*.32)/820)<.002)
 assert.equal(strip.pageAt(0,410,760),1)
 const end=strip.fromPage(1000,1,410,760)
 assert.equal(strip.pageAt(end,410,760),1000)
 let start=new Transform(), v=start.zoom(2,100,150,400,800,800)
 assert.equal(v.x,100);assert.equal(v.y,250)
 assert.equal(v.zoom(10,5,20,400,800,800).scale,5)
 assert.deepEqual(v.zoom(1,0,800,400,800,800),start)
})
import { measurePage } from '../entry/src/main/ets/core/PageTone.ets'
test('Conservative crop, letterboxing, edge ink and night classification',()=>{
 for(const bg of [0,255]){
   const pixels=new Uint8Array(100*100*4)
   for(let y=0;y<100;y++)for(let x=0;x<100;x++){
     const i=(y*100+x)*4
     pixels.fill(x<10||y<10||x>=90||y>=90?bg:255-bg,i,i+3);pixels[i+3]=255
   }
   const tone=measurePage(pixels,100,100)
   assert.equal(tone.color,false);assert.equal(tone.horizontal,.08)
   assert.ok(tone.zoom(50,100)>1.18 && tone.zoom(50,100)<1.2)
   pixels[20000]=127
   assert.equal(measurePage(pixels,100,100).zoom(100,100),1)
   for(let i=0;i<500;i+=4){pixels[i]=255;pixels[i+1]=0}
   assert.ok(measurePage(pixels,100,100).color)
 }
 assert.equal(measurePage(new Uint8Array(0),0,0).zoom(0,0),1)
})
console.log('Total',n,'passed. Production ArkTS core on Node',process.version)
