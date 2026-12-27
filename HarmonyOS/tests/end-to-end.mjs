// Run with tools/TestNative.ps1. The results used for UI replay always come from this test.
import assert from 'node:assert/strict'
import {readFileSync,writeFileSync,readdirSync,rmdirSync,existsSync} from 'node:fs'
import {sandbox, input, mockDevice, counters, system, native} from './vision-host.mjs'
import {DeviceVision} from '../entry/src/main/ets/vision/DeviceVision.ets'
import {TextQueue} from '../entry/src/main/ets/vision/Workflow.ets'
import {ReaderOptions} from '../entry/src/main/ets/core/Models.ets'
import {modelStore} from '../entry/src/main/ets/vision/ModelStore.ets'
import {MODEL_NAME} from '../entry/src/main/ets/vision/ModelPackage.ets'
import {lettering,contain} from '../entry/src/main/ets/vision/Lettering.ets'

const {vm,session}=mockDevice()
const device=new DeviceVision(vm,session)
const opt=new ReaderOptions()
const model=modelStore()
let last=[]
const tasks=new TextQueue(device,'',items=>{last=items})
const current=n=>last.find(p=>p.page===n)
const expected=[
  ['潮が引いたら、','灯台へ行こう。','道が見える！','待って！','もうすぐだ。'],
  ['A letter from the sea.','Do you know','who sent it?','Look at that light!'],
  ['閱讀這本書','這是遠方的來信。','我們明天再見！'],
  ['바람이 불어요.','같이 가요!','明日の朝']
]
const checks=[[/灯塔/,/路|道/,/等/,/快|马上/],[/信/,/谁/,/光|灯/],[/^阅读这本书$/,/^这是远方的来信。$/,/^我们明天再见！$/],[/风/,/一起/,/明/]]
const source=readFileSync('test-output/qa-ocr.tsv','utf8').trim().split(/\r?\n/)
const recognized=[]
for(const line of source){
  if(line.startsWith('PAGE\t'))recognized.push([])
  else recognized.at(-1).push(line.split('\t').at(-1))
}
const normalize=v=>v.normalize('NFKC').replace(/\s/g,'')
assert.deepEqual(recognized.flat().map(normalize),expected.flat().map(normalize))
const exact=expected.flat().filter((text,index)=>recognized.flat()[index]===text).length
console.log('OCR lines, exact:',exact+'/15 after NFKC and whitespace: 15/15')
const frames=[]
async function check(n) {
  const started=performance.now()
  tasks.show([n],opt,0)
  tasks.request(n,true)
  await tasks.settled()
  const p=current(n)
  assert.equal(p.phase,'done',JSON.stringify(p))
  assert.equal(p.scan.embedded,true)
  assert.equal(p.source,['ja','en','zh-Hant','mixed'][n-1])
  assert.equal(normalize(p.scan.blocks.map(b=>b.text).join('')),normalize(expected[n-1].join('')))
  assert.equal(p.scan.blocks.length,checks[n-1].length)
  assert.equal(p.scan.blocks.filter(b=>b.dark).length,1)
  if(n===4)assert.equal(p.scan.blocks[2].vertical,true)
  const entries=p.scan.blocks.map((block,i)=>({...block,result:p.replies.get(i)}))
  const elapsed=Math.round(performance.now()-started)
  console.log('page',n,p.source,p.target,elapsed,'ms',entries.map(b=>b.text+' → '+b.result).join(' | '))
  assert.equal(p.replies.size,entries.length)
  for(const [i,v] of entries.entries()) assert.match(v.result,checks[n-1][i])
  for(const [width,height] of [[405,818],[405,607],[570,750],[1140,820],[926,398]]){
    const box=contain(p.scan.width,p.scan.height,width,height)
    const labels=lettering(p.scan,p.replies,width,height)
    assert.equal(labels.length,entries.length)
    for(const [i,label] of labels.entries()){
      const rect=label.rect
      assert(rect.x>=box.x-0.001 && rect.y>=box.y-0.001 && rect.right()<=box.right()+0.001 && rect.bottom()<=box.bottom()+0.001)
      for(const l of labels.slice(i+1))assert(!rect.clip(l.rect).valid())
    }
  }
  frames[n-1]={page:n,width:p.scan.width,height:p.scan.height,source:p.source,target:p.target,entries}
}
try {
  assert.deepEqual(counters.modules,[])
  tasks.show([1],opt,0)
  await tasks.settled()
  assert.deepEqual(last,[])
  tasks.request(1,false)
  await tasks.settled()
  assert.equal(current(1).phase,'text',current(1).issue)
  assert.deepEqual(counters.modules,['libnhocr.so'])
  assert.equal(counters.raw,6)
  tasks.request(1,true)
  await tasks.settled()
  assert.equal(current(1).phase,'missing')
  assert.equal(counters.raw,6)
  await check(3)
  assert.equal(counters.checks,0)
  assert.deepEqual(counters.modules,['libnhocr.so'])
  await model.install(sandbox,input)
  assert.equal(model.ready,true,model.status)
  assert.deepEqual(readdirSync(sandbox),[MODEL_NAME])
  assert.equal(counters.checks,1)
  const goodRevision=model.revision
  await model.install(sandbox,vm.pages[1].src)
  assert.equal(model.ready,true)
  assert.equal(model.revision,goodRevision)
  assert.match(model.status,/不匹配/)
  assert.deepEqual(readdirSync(sandbox),[MODEL_NAME])
  await check(1)
  system('empty')
  await check(2)
  system('failure')
  await check(4)
  assert.equal(counters.checks,2)
  assert.equal(counters.core,2)
  assert.equal(counters.closed,2)
  assert.deepEqual(counters.modules,['libnhocr.so','libnhshelf.so'])
  system('success')
  tasks.request(4,false,true)
  await tasks.settled()
  assert.equal(current(4).scan.embedded,false)
  assert.equal(current(4).scan.blocks[0].text,'system boundary')
  opt.embeddedOCR=true
  tasks.show([4],opt,0)
  assert.equal(tasks.cachedPages(),0)
  tasks.request(4,false)
  await tasks.settled()
  assert.equal(current(4).scan.embedded,true)
  assert.equal(current(4).scan.blocks.length,3)
  assert.equal(counters.core,3)
  assert.equal(counters.closed,3)
  assert.equal(counters.maps,0)
  assert.equal(counters.opens,0)
  assert.throws(()=>native('libnhocr.so').scan(new ArrayBuffer(0),10,10),/localOCR/)
  const engine=native('libnhshelf.so')
  assert.throws(()=>engine.translate('','中文','text'),/translation/)
  const pending=engine.translate(sandbox+'/'+MODEL_NAME,'简体中文','A letter from my old friend.')
  engine.cancel()
  await assert.rejects(pending,/cancelled/)
  await engine.release()
  // Test the corrupted-copy path only inside this test's private scratch directory.
  writeFileSync(sandbox+'/'+MODEL_NAME,Buffer.from('truncated sandbox copy'))
  await assert.rejects(model.translate('zh','A short line.',()=>true),/digest/)
  assert.equal(model.ready,false)
  assert.equal(device.available(),false)
  assert.equal(model.installed,true)
  assert.match(model.status,/校验失败/)
  console.log('Wrong file kept the working copy, corrupted private copy disabled. Original file untouched.')
  console.log('integrated results: 4 pages, 13 groups, 65 placements. Import, digest, cancellation and fallback OK.')
  writeFileSync('test-output/qa-vision.json',JSON.stringify(frames,null,2)+'\n','utf8')
} finally {
  tasks.dispose()
  if (existsSync(sandbox+'/'+MODEL_NAME)) await model.remove()
  assert.equal(model.installed,false)
  assert(existsSync(input))
  assert.deepEqual(readdirSync(sandbox),[])
  rmdirSync(sandbox)
}
