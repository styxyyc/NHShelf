import {strict as a} from 'node:assert'
import {readFileSync} from 'node:fs'
import {setTimeout as delay} from 'node:timers/promises'
import {Box,Line,Scan,contain,groupLines,lettering} from '../entry/src/main/ets/vision/Lettering.ets'
import {detectSource,languageName,hintFor,ScriptTable,CODES,NAMES} from '../entry/src/main/ets/vision/Language.ets'
import {planSlices,placeLine,darkBalloon} from '../entry/src/main/ets/vision/Detection.ets'
import {TextQueue,stateText} from '../entry/src/main/ets/vision/Workflow.ets'
import {importPackage,MODEL_BYTES,MODEL_SHA} from '../entry/src/main/ets/vision/ModelPackage.ets'
import {Book,Page,Tag,ReaderOptions} from '../entry/src/main/ets/core/Models.ets'
import {StripGeometry} from '../entry/src/main/ets/core/Geometry.ets'

let count=0
const test=async(name,fn)=>{await fn();++count;console.log('PASS',name)}
const line=(s,x=.2,y=.2,w=.2,h=.06,v=false,d=false)=>new Line(s,new Box(x,y,w,h),v,d)
const scan=(...strings)=>new Scan(1000,1500,strings.map((s,i)=>line(s,0.1,0.1+i*.2)))
const close=(x,y)=>a.ok(Math.abs(x-y)<1e-7,x+' != '+y)
await test('水平对白分行，留出相邻气泡及数字页码',()=>{
  const source=[line('Hello'),line('world!',.21,.27),line('Book',.67,.2),line('32',.45,.93)]
  const groups=groupLines(source,1000,1500)
  a.deepEqual(groups.map(x=>x.text),['Hello world!','Book'])
  close(groups[0].box.h,.13)
  a.equal(source[0].text,'Hello')
})
await test('纵排右至左和中文连续句',()=>{
  const left=line('行こう',.64,.12,.04,.22,true)
  const right=line('海に',.69,.1,.04,.18,true)
  const result=groupLines([left,right,line('天蓝',.1,.6),line('如洗',.1,.67)],900,2000)
  a.deepEqual(result.map(x=>x.text),['海に行こう','天蓝如洗'])
  close(result[0].box.w,.09)
})
await test('交叠避让、截边、空白、上限及非法矩形',()=>{
  const invalid=[line('bad',1.1),line('bad',NaN),line('bad',.1,.1,0),line('  '),line('a'.repeat(801)),line('123？！')]
  a.equal(groupLines(invalid,1000,900).length,0)
  a.equal(groupLines([line('AB')],0,1).length,0)
  const clipped=groupLines([line('hello',-.02,.98,.09,.06)],10,15)[0].box
  close(clipped.x,0);close(clipped.w,.07);close(clipped.bottom(),1)
  a.equal(groupLines(Array.from({length:260},(_,i)=>line('A'+i)),300,800).length,240)
  const lines=Array.from({length:9},(_,i)=>line('新',.3,.1+i*.023,.05,.02))
  a.equal(groupLines(lines,500,900).length,2)
})
await test('宽窄视口与双页留白正确，乱序译文、未变及未知 ID 不串位',()=>{
  const box=contain(1000,1500,900,900)
  a.deepEqual(box,new Box(150,0,600,900))
  const s=scan('a','b','c')
  const captions=lettering(s,new Map([[2,'三'],[1,'b'],[9,'越界'],[0,'一']]),900,900)
  a.deepEqual(captions.map(x=>x.value),['一','三'])
  a.ok(captions[0].rect.x<=210 && captions[0].rect.x>=206)
  a.ok(captions[1].rect.y>440)
  a.equal(lettering(s,new Map([[2,'']]),200,300).length,0)
  a.equal(lettering(s,new Map([[0,'xx']]),0,22).length,0)
})
await test('译文扩框不遮挡未翻译的邻居，过小区域保留原图',()=>{
  const s=new Scan(1000,1000,[line('Short',0,.10,.25,.10),line('Other',0,.203,.25,.1),line('Tiny',.6,.6,.002,.003)])
  const c=lettering(s,new Map([[0,'长一点的翻译'],[2,'微小']]),500,500)
  a.equal(c.length,1);a.ok(c[0].rect.bottom()<=101.5);a.equal(c[0].rect.x,0)
})
await test('深浅气泡边缘取样和透明样本',()=>{
  const data=new Uint8Array(4*400)
  a.equal(darkBalloon(data,20,20,new Box(2,2,15,15)),false)
  for(let i=3;i<data.length;i+=4)data[i]=255
  a.equal(darkBalloon(data,20,20,new Box(2,2,15,15)),true)
  data.fill(246)
  a.equal(darkBalloon(data,20,20,new Box(2,2,15,15)),false)
})
await test('极长图切片与裁剪，分块中心仅归属一处',()=>{
  for(const [w,h] of [[1080,46000],[32000,800],[1280,1920],[56,350],[6300,7000],[600,36000]]) {
    const pieces=planSlices(w,h);a.ok(pieces.length>0)
    for(const t of pieces) {
      a.ok(t.w*t.h<=3100000 && Math.max(t.w,t.h)<=2400)
      a.ok(Math.min(t.w,t.h)>100 && t.crop.x>=0 && t.crop.bottom()<=h && t.crop.right()<=w)
    }
    if(pieces.length===1)continue
    const x=h>w?w/2:pieces[0].keep.right()+4
    const y=h>w?pieces[0].keep.bottom()+4:h/2
    const results=pieces.map(t=>{
      const xx=(x-t.crop.x)/t.crop.w*t.w, yy=(y-t.crop.y)/t.crop.h*t.h
      return placeLine('跨边界',new Box(xx-3,yy-3,6,6),t,w,h,new Uint8Array())
    }).filter(Boolean)
    a.equal(results.length,1)
    close(results[0].box.x+results[0].box.w/2,x/w)
    close(results[0].box.y+results[0].box.h/2,y/h)
  }
  a.equal(planSlices(1,1000000).length,0)
  a.equal(planSlices(16000,16000).length,0)
})
await test('连续阅读的长按坐标与可见页优先级',()=>{
  const strip=new StripGeometry(Array.from({length:50},()=>new Page('',1000,1200)))
  a.equal(strip.atOffset(-50,400),1);a.equal(strip.atOffset(480,400),2)
  a.equal(strip.atOffset(50000,400),50)
  a.deepEqual(strip.visible(450,400,610,2),[2,1,3])
  a.equal(strip.visible(0,400,18000,7).length,6)
})
await test('书目提示、手工语言及多语文字判断',()=>{
  const detect=(text,selected='auto',hint='')=>detectSource([line(text)],selected,hint)
  a.equal(detect('今日は','en'),'en');a.equal(detect('今日は','auto','zh'),'ja')
  a.equal(detect('手紙','auto','ja'),'ja');a.equal(detect('明日','auto',''),'zh')
  a.equal(detect('你好世界！'),'zh');a.equal(detect('我們來讀書'),'zh-Hant')
  a.equal(detect('도서관'),'ko');a.equal(detect('This is a test'),'en')
  a.equal(detect('Hola','auto','es'),'es');a.equal(detect('Спасибо'),'ru')
  a.equal(detect('عربي'),'ar');a.equal(detect('สวัสดี'),'th')
  const book=new Book();book.tags=[new Tag(1,'language','japanese'),new Tag(2,'language','translated')]
  a.equal(hintFor(book),'ja'); book.tags.push(new Tag(3,'language','english'));a.equal(hintFor(book),'')
  a.equal(CODES.length,15);a.equal(NAMES.length,15);a.equal(languageName('zh-Hans'),'简体中文')
})
function table(direction) {
  const t=new ScriptTable()
  for(const name of ['Characters','Phrases']) t.add(readFileSync('entry/src/main/resources/rawfile/'+direction+name+'.txt','utf8'))
  return t
}
const ts=table('TS'),st=table('ST')
await test('真实 OpenCC 简繁双向、词组歧义和混排',()=>{
  a.equal(ts.convert('閱讀這本書 📖！'),'阅读这本书 📖！')
  a.equal(st.convert('阅读这本书 📖！'),'閱讀這本書 📖！')
  a.equal(st.convert('美丽的头发，明天出发。'),'美麗的頭髮，明天出發。')
  a.equal(ts.convert('乾燥的空氣，乾坤'),'干燥的空气，乾坤')
})

function run(overrides={}) {
  const seen=[],scans=[],jobs=[],lifetime=[]
  const io={
    async scan(n) {scans.push(n);return scan('Book '+n,'Next','Next')},
    available:()=>true,
    async translate(to,text){jobs.push(text);return '译'+text},
    async convert(to,text){return (to==='zh'?ts:st).convert(text)},
    interrupt:()=>lifetime.push('cancel'),release:()=>lifetime.push('release'),
    ...overrides
  }
  const queue=new TextQueue(io,'',pages=>seen.push(pages))
  const opt=new ReaderOptions();opt.autoTranslate=true
  const page=n=>seen.at(-1)?.find(x=>x.page===n)
  return {seen,scans,jobs,lifetime,io,queue,opt,page}
}
await test('默认不开启，提取不启动翻译，再译复用 OCR',async()=>{
  const {queue,scans,jobs,page}=run()
  queue.show([1],new ReaderOptions(),0)
  await queue.settled()
  a.deepEqual(scans,[])
  queue.request(1,false)
  await queue.settled()
  a.equal(page(1).phase,'text');a.equal(jobs.length,0)
  queue.request(1,true);await queue.settled()
  a.deepEqual(scans,[1]);a.equal(page(1).replies.size,3)
  a.deepEqual(jobs,['Book 1','Next'])
  a.equal(page(1).replies.get(2),'译Next')
  queue.dispose()
})
await test('快速翻页去抖，停止后才识别，双页顺序且只扫一次',async()=>{
  const {queue,opt,scans,page}=run()
  for(let i=1;i<=30;i++)queue.show([i],opt,40)
  queue.show([32,31,31],opt,20)
  await delay(50);await queue.settled()
  a.deepEqual(scans,[32,31])
  a.equal(page(30),undefined)
  a.equal(page(31).phase,'done')
  queue.show([32,31],opt,0);queue.request(32,true);await queue.settled()
  a.equal(scans.length,2)
  queue.dispose()
})
await test('延迟识别跨页返回，旧结果不进入新页面或缓存',async()=>{
  let resume
  const blocked=new Promise(resolve=>{resume=resolve})
  let started
  const did=new Promise(resolve=>{started=resolve})
  const {queue,opt,seen,page}=run({async scan(n){if(n===1){started(); await blocked}return scan('Book '+n)}})
  queue.show([1],opt,0);await did
  queue.show([2],opt,0)
  const point=seen.length
  resume();await queue.settled()
  a.ok(seen.slice(point).every(items=>items.every(p=>p.page===2)))
  a.equal(queue.cachedPages(),1);a.equal(page(2).replies.get(0),'译Book 2')
  queue.dispose()
})
await test('后台和退出清除，按停旧译文，文字不落盘',async()=>{
  let resume,started
  const blocked=new Promise(resolve=>{resume=resolve})
  const did=new Promise(resolve=>{started=resolve})
  const {queue,opt,page,seen,lifetime,scans}=run({async translate(to,text){started();await blocked;return '旧翻译'}})
  queue.show([68],opt,0);await did
  queue.suspend();a.equal(queue.cachedPages(),0);a.deepEqual(seen.at(-1),[])
  resume();await queue.settled();a.equal(page(68),undefined)
  a.ok(lifetime.includes('release'))
  queue.resume();queue.show([69],opt,0);await queue.settled()
  a.equal(page(69).phase,'done')
  const point=seen.length;queue.dispose();queue.request(69,true);await queue.settled()
  a.equal(queue.cachedPages(),0);a.equal(seen.length,point);a.deepEqual(scans,[68,69])
})
await test('模型缺失仍可提取，导入后使用现有结果重试',async()=>{
  let available=false
  const {queue,opt,page,scans}=run({available:()=>available})
  queue.show([1],opt,0);await queue.settled()
  a.equal(page(1).phase,'missing')
  a.equal(page(1).scan.blocks[0].text,'Book 1')
  available=true;queue.request(1,true);await queue.settled()
  a.equal(page(1).phase,'done');a.equal(scans.length,1)
  queue.dispose()
})
await test('相同语言跳过，未识别文字、系统不支持和重试',async()=>{
  let n=0
  const {queue,opt,page,jobs}=run({async scan(){
    if(n++===0)throw new Error('unsupported')
    return n===2?scan():scan('Hello')
  }})
  opt.targetLang='en';queue.show([1],opt,0);await queue.settled()
  a.match(stateText(page(1)),/不可用/)
  queue.request(1,true,true);await queue.settled()
  a.equal(page(1).phase,'empty')
  queue.request(1,true,true);await queue.settled()
  a.equal(page(1).phase,'same');a.equal(jobs.length,0)
  queue.dispose()
})
await test('无模型繁简转换和切换方向，源文保持原样',async()=>{
  const {queue,opt,page,scans,jobs}=run({available:()=>false,async scan(n){scans.push(n);return scan('閱讀這本書','漫画')}})
  queue.show([1],opt,0);await queue.settled()
  a.equal(page(1).replies.get(0),'阅读这本书');a.equal(page(1).replies.size,1)
  opt.targetLang='zh-Hant';queue.show([1],opt,0);await queue.settled()
  a.equal(page(1).scan.blocks[1].text,'漫画');a.equal(page(1).replies.get(1),'漫畫')
  a.deepEqual(scans,[1]);a.deepEqual(jobs,[])
  queue.dispose()
})
await test('中断后用户重试，跨方向缓存与 LRU 24 页限制',async()=>{
  const {queue,opt,scans,page}=run()
  queue.show([1],opt,10);queue.cancel()
  await delay(30);a.equal(scans.length,0);a.equal(page(1).phase,'paused')
  queue.request(1,true);await queue.settled();a.equal(page(1).phase,'done')
  for(let i=2;i<=30;i++) {queue.show([i],opt,0);await queue.settled()}
  a.equal(queue.cachedPages(),24);queue.show([29],opt,0);await queue.settled()
  a.equal(scans.length,30)
  queue.show([1],opt,0);await queue.settled();a.equal(scans.length,31)
  queue.dispose()
})
await test('局部失败不丢失已译句，禁止原样和控制标记遮图',async()=>{
  const {queue,opt,page}=run({async scan(){return scan('good','bad','empty','keep')},async translate(to,text){
    if(text==='bad')throw new Error('timeout')
    if(text==='empty')return '<|im_end|>'
    return text==='keep'?text:'好'
  }})
  queue.show([1],opt,0);await queue.settled()
  const p=page(1)
  a.equal(p.phase,'partial');a.equal(p.failed,2);a.equal(p.replies.size,1);a.equal(p.replies.get(0),'好')
  queue.dispose()
})
await test('错误文字不回显源路径、密钥或原句',async()=>{
  const {queue,opt,page}=run({async scan(){throw new Error('/sensitive/private-book.key')}})
  queue.show([5],opt,0);await queue.settled()
  a.doesNotMatch(stateText(page(5)),/sensitive|private|key/)
  queue.dispose()
})
function install(overrides={}) {
  const trace=[],dest=[]
  let cursor=0
  const data=Uint8Array.from({length:23},(_,i)=>i)
  const io={async inputSize(){return data.length},async free(){return 10**9},async openPart(){trace.push('begin')},
    async read(buf){const slice=data.slice(cursor,cursor+7);new Uint8Array(buf).set(slice);cursor+=slice.length;return slice.length},
    async write(buf){const part=new Uint8Array(buf).slice(0,3);dest.push(...part);return part.length},
    async closePart(){trace.push('close')},async digest(){trace.push('verify');return 'AABB'},
    async replace(){trace.push('replace')},async discard(){trace.push('discard')},...overrides}
  return {trace,dest,io}
}
await test('模型分块短读短写、先校验再提交',async()=>{
  const {trace,dest,io}=install()
  const progress=[]
  await importPackage(io,()=>true,n=>progress.push(n),23,'aabb')
  a.deepEqual(progress,[30,60,91,100]);a.deepEqual(dest,Array.from({length:23},(_,i)=>i))
  a.deepEqual(trace,['begin','close','verify','replace'])
  a.equal(MODEL_BYTES,1312164352);a.match(MODEL_SHA,/^[0-9a-f]{64}$/)
})
await test('错版、空间不足、截断、损坏及写失败均保留原模型',async()=>{
  for(const patch of [{inputSize:async()=>5},{free:async()=>9},{read:async()=>0},{digest:async()=>'bad'},
    {write:async()=>0},{closePart:async()=>{throw new Error('disk')}}]) {
    const {trace,io}=install(patch)
    await a.rejects(importPackage(io,()=>true,()=>{},23,'aabb'))
    a.ok(!trace.includes('replace'))
    if(trace.includes('begin'))a.equal(trace.at(-1),'discard')
  }
})
await test('导入读写中和校验后取消不替换已安装模型',async()=>{
  for(const stop of [2,4,7]){
    let check=0;const {trace,io}=install()
    await a.rejects(importPackage(io,()=>++check!==stop,()=>{},23,'aabb'),/cancel/)
    a.ok(!trace.includes('replace'));a.equal(trace.at(-1),'discard')
  }
})
await test('系统与内置识别切换时丢弃旧坐标和文字',async()=>{
  const calls=[]
  const {queue,opt,page}=run({async scan(n,active,embedded){
    calls.push([n,embedded]);return scan(embedded?'Local':'System')
  }})
  queue.show([1],opt,0);await queue.settled()
  opt.embeddedOCR=true;queue.show([1],opt,0);await queue.settled()
  a.equal(page(1).scan.blocks[0].text,'Local')
  opt.embeddedOCR=false;queue.show([1],opt,0);await queue.settled()
  a.equal(page(1).scan.blocks[0].text,'System')
  a.deepEqual(calls,[[1,false],[1,true],[1,false]])
  queue.dispose()
})
await test('含多种语言时，仅对需要翻译的气泡调用模型',async()=>{
  const {queue,opt,page,jobs}=run({async scan(){return scan('같이 가요!','明日の朝','Look!')}})
  opt.targetLang='ja'
  queue.show([4],opt,0);await queue.settled()
  a.equal(page(4).source,'mixed')
  a.equal(languageName(page(4).source),'多语种')
  a.deepEqual(jobs,['같이 가요!','Look!'])
  a.equal(page(4).replies.has(1),false)
  opt.sourceLang='ja'
  queue.show([4],opt,0);await queue.settled()
  a.equal(page(4).phase,'same')
  queue.dispose()
})
await test('缺失翻译模型的混合页保留可转换的繁体字',async()=>{
  let ready=false
  const {queue,opt,page,jobs}=run({available:()=>ready,async scan(){return scan('Hello','閱讀這本書','明天见')}})
  queue.show([2],opt,0);await queue.settled()
  a.equal(page(2).phase,'missing');a.equal(page(2).needsModel,true)
  a.equal(page(2).replies.get(1),'阅读这本书');a.equal(page(2).replies.size,1)
  ready=true;queue.request(2,true);await queue.settled()
  a.deepEqual(jobs,['Hello']);a.equal(page(2).replies.size,2)
  a.equal(page(2).phase,'done');queue.dispose()
})
await test('相邻短对白一起译，逐句处理未译文字和跨语种边界',async()=>{
  const calls=[]
  const {queue,opt,page}=run({contextual:true,async scan(){return scan('風が吹いた','どうぞ','갑시다')},
    async translate(to,s){
      calls.push(s)
      return s==='風が吹いた\nどうぞ'?'风が吹\n请':s==='風が吹いた'?'起风了':'我们走吧'
    }})
  queue.show([2],opt,0);await queue.settled()
  a.equal(page(2).phase,'done')
  a.deepEqual(Array.from(page(2).replies.values()),['起风了','请','我们走吧'])
  a.deepEqual(calls,['風が吹いた\nどうぞ','風が吹いた','갑시다'])
  queue.dispose()
})
await test('合并译文缺行和输出过长均降级，不错配下一气泡',async()=>{
  for(const how of ['missing','length','invalid']){
    const calls=[]
    const {queue,opt,page}=run({contextual:true,async scan(){return scan('First','Second','Third')},
      async translate(to,s){
        calls.push(s)
        if(s.includes('\n')){
          if(how==='length')throw new Error('length')
          return how==='missing'?'一\n三':'一\n<|im_end|>\n三'
        }
        return '译'+s
      }})
    queue.show([3],opt,0);await queue.settled()
    a.equal(calls.length,4)
    a.deepEqual(Array.from(page(3).replies.values()),['译First','译Second','译Third'])
    queue.dispose()
  }
})
await test('翻页时正在进行的整组翻译失效',async()=>{
  let start,finish
  const pending=new Promise(resolve=>{start=resolve}),go=new Promise(resolve=>{finish=resolve})
  const {queue,opt,page}=run({contextual:true,async scan(n){return n===1?scan('Old','Text'):scan('Fresh')},
    async translate(to,s){if(s.includes('\n')){start();await go;return '过期\n结果'}return '新的'}})
  queue.show([1],opt,0);await pending
  queue.show([2],opt,0);finish();await queue.settled()
  a.equal(page(1),undefined);a.equal(page(2).replies.get(0),'新的');queue.dispose()
})
await test('保留窄竖栏，不把单列扩成气泡外的遮罩',()=>{
  const v=new Scan(1000,1500,[line('朝の光',.1,.3,.06,.16,true)])
  const [c]=lettering(v,new Map([[0,'早上的光']]),400,600)
  a.equal(c.value,'早\n上\n的\n光')
  a.ok(c.rect.w<=32)
  a.equal(lettering(v,new Map([[0,'Light']]),400,600)[0].value,'Light')
})
await test('中文两行对白优先按标点折行，复制及单行显示保持原句',()=>{
  const text='下午放学后，我们去公园吧。'
  const replies=new Map([[0,text]])
  const s=new Scan(1000,1500,[line('A long sentence',.2,.2,.3,.075)])
  const [c]=lettering(s,replies,400,600)
  a.equal(c.value,'下午放学后，\n我们去公园吧。')
  a.equal(replies.get(0),text)
  s.blocks[0].box=new Box(.1,.2,.8,.031)
  a.equal(lettering(s,replies,400,600)[0].value,text)
})
console.log('Total '+count)
