// 生产 Ability、生命周期、数据模型和存储。仅用内存替代鸿蒙系统边界。
import {strict as a} from 'node:assert'
import {setTimeout as wait} from 'node:timers/promises'
import {nodes,handles,seed,fileIo,log} from './fs-adapter.mjs'
import {notes,calls,watcher,hiAppEvent,rcp} from './boot-adapter.mjs'
import {readFileSync} from 'node:fs'
const {default:EntryAbility}=await import('../entry/src/main/ets/entryability/EntryAbility.ets')
const {life,Life,Step,diagnostic}=await import('../entry/src/main/ets/state/Lifecycle.ets')
const {LibraryModel}=await import('../entry/src/main/ets/state/LibraryModel.ets')
const {listenFault,faultSummary}=await import('../entry/src/main/ets/state/CrashEvent.ets')
const {Shelf,Book,Page,editRecord}=await import('../entry/src/main/ets/core/Models.ets')
const base='/data/files/library',dir=base+'/guest',path=dir+'/shelf.json',mark='/data/cache/nhshelf-boot-10.step'
const ctx={filesDir:'/data/files',cacheDir:'/data/cache',getApplicationContext(){return{setColorMode(){calls.push('theme')}}}}
const ui={getHostContext(){return ctx},getPromptAction(){return{showToast(){calls.push('toast')}}}}
let count=0
function reset(){
  life().detached()
  nodes.clear();notes.length=0;calls.length=0;log.length=0
  seed(ctx.filesDir);seed(ctx.cacheDir)
  life().create(0)
}
async function test(label,fn){
  reset()
  try {
    await fn()
    a.equal(handles.size,0)
    for(const n of notes)a.match(n,/^B10-(?:create-X\d+|X\d+|\d\d(?:-X\d+|-E-?\d+|-TYPE|-RANGE|-REF)?)$/)
    console.log('PASS',++count,label)
  }finally{life().detached()}
}
function ability(exit=0,want={}){
  const e=new EntryAbility()
  e.context=ctx
  e.onCreate(want,{lastExitReason:exit})
  return e
}
function saved(id='local-77'){
  const s=new Shelf(), b=new Book()
  b.id=id;b.count=100;b.title='私有测试';s.titles[id]=b
  const record=editRecord(s,b)
  record.page=68;record.lastRead=500
  return s
}
function stage(loadContent){return{loadContent,getMainWindowSync(){return{getUIContext(){return ui}}}}}
await test('UIAbility 创建及首次前台不要求已有 ArkUI 实例',async()=>{
  const e=ability(0,{parameters:{'nhshelf.resume':'ticket','nhshelf.view':'downloads'}})
  e.onForeground()
  const pages=[]
  e.onWindowStageCreate(stage(async p=>pages.push(p)))
  await wait(1)
  a.deepEqual(pages,['pages/Launch'])
  a.equal(life().resumeToken,'ticket');a.equal(life().downloadsRequested,true)
  a.equal(fileIo.readTextSync(mark),'01')
  const vm=new LibraryModel()
  vm.start({getHostContext(){throw Error('must use ability context')}})
  a.equal(vm.booted,true);a.equal(vm.failed,'')
  e.onWindowStageDestroy();a.equal(life().host,undefined);a.equal(nodes.has(mark),false)
})
await test('页面同步抛错和异步拒绝均执行独立恢复加载',async()=>{
  for(const sync of [true,false]){
    const seen=[],e=ability(),err=Object.assign(Error('file:///private/token'),{code:1300002})
    e.onWindowStageCreate(stage(p=>{
      seen.push(p);if(seen.length===2)return Promise.resolve()
      if(sync)throw err
      return Promise.reject(err)
    }))
    await wait(1)
    a.deepEqual(seen,['pages/Launch','pages/Recovery'])
    a.equal(life().report,'B10-01-E1300002')
    e.onWindowStageDestroy()
  }
})
await test('窗口销毁后到达的拒绝不会在旧窗口重载页面',async()=>{
  const e=ability();let fail;const seen=[]
  e.onWindowStageCreate(stage(p=>{seen.push(p);return new Promise((_,reject)=>{fail=reject})}))
  e.onWindowStageDestroy();fail(new Error('late'));await wait(1)
  a.equal(seen.length,1);a.equal(life().report,'')
})
await test('两次窗口失败仍提供脱敏提示，重试次数有界',async()=>{
  const e=ability();let times=0
  e.onWindowStageCreate(stage(async()=>{times++;throw new TypeError('not public')}))
  await wait(1);a.equal(times,2);a.deepEqual(calls,['toast'])
  a.ok(notes.includes('B10-02-TYPE'))
})
await test('热启动通知转发、重复前后台和损坏的 Want 均可处理',()=>{
  const e=ability(),states=[]
  life().visibility=v=>{states.push(v);if(v)throw new TypeError('private')}
  life().onDownload=()=>states.push('download')
  e.onForeground();e.onBackground();e.onBackground();e.onForeground()
  e.onNewWant({parameters:{'nhshelf.view':'downloads','nhshelf.resume':'a'.repeat(65)}},{})
  e.onNewWant({get parameters(){throw Error('secret')}},{})
  a.deepEqual(states,[false,true,'download']);a.equal(life().resumeToken,'')
})
await test('异常退出后可定位上一次未完成的启动阶段，重试可改为本机模式',()=>{
  for (const code of [0,3,4,5,10]) {
    const before=new Life();before.create(0);before.begin(ctx.cacheDir);before.mark(Step.Web)
    const after=new Life();after.create(code);after.begin(ctx.cacheDir)
    a.equal(after.report,'B10-09-X'+code)
    after.attempt(true);a.ok(after.localStart);a.equal(after.report,'')
    after.settled();a.equal(fileIo.readTextSync(mark),'12')
    after.visible(false);a.equal(nodes.has(mark),false)
  }
})
await test('正常退出、升级和用户主动停止不会误触发恢复页',()=>{
  for (const reason of [2,8,9]){
    seed(mark,'04');life().create(reason);life().begin(ctx.cacheDir)
    a.equal(life().report,'');a.equal(fileIo.readTextSync(mark),'01')
    life().clear()
  }
  life().create(4);life().begin('');a.equal(life().report,'B10-X4')
})
await test('无效标记和缓存目录不可写均不影响主流程',()=>{
  seed(mark,'private-data');life().begin(ctx.cacheDir)
  a.equal(life().report,'')
  const open=fileIo.openSync
  try {
    fileIo.openSync=()=>{throw Error('denied')}
    life().mark(Step.Home)
    const vm=new LibraryModel();vm.start(ui)
    a.equal(vm.booted,true)
  }finally{fileIo.openSync=open}
})
await test('无上下文、空目录、getHostContext 抛错均可重试，失败时禁止写书库',()=>{
  for(const bad of [()=>undefined,()=>({filesDir:'',cacheDir:''}),()=>{throw Error('file:///personal')}]) {
    const vm=new LibraryModel();vm.start({getHostContext:bad})
    a.equal(vm.booted,false);a.match(vm.failed,/B10-05/);a.doesNotMatch(vm.failed,/personal/)
    vm.background();a.equal(nodes.has(path),false)
    vm.start(ui);a.equal(vm.booted,true);a.equal(vm.failed,'')
  }
})
await test('已有账号索引或书库损坏时不会覆盖旧文件，退出前后台同样安全',()=>{
  for(const file of [base+'/accounts.json',path]){
    seed(file,'{broken')
    const vm=new LibraryModel();vm.start(ui)
    a.equal(vm.booted,false);a.match(vm.failed,/B10-06/)
    vm.background();vm.foreground()
    a.equal(fileIo.readTextSync(file),'{broken')
    a.equal(nodes.has(file+'.next'),false)
    nodes.delete(file)
    vm.start(ui);a.equal(vm.booted,true);a.equal(vm.failed,'')
  }
})
await test('损坏主快照时恢复 .prev，原来第 68 页仍可读',()=>{
  seed(path,'{bad');seed(path+'.prev',JSON.stringify(saved()))
  const vm=new LibraryModel();vm.start(ui)
  a.equal(vm.booted,true);a.equal(vm.store.recovered,true)
  a.equal(vm.shelf.records['local-77'].page,68)
  vm.background()
  a.equal(JSON.parse(fileIo.readTextSync(path)).records['local-77'].page,68)
  a.equal(JSON.parse(fileIo.readTextSync(path+'.prev')).records['local-77'].page,68)
})
await test('书库绑定与本机目录准备异常都不可提前通过启动检查',()=>{
  for (const local of [false,true]){
    const vm=new LibraryModel()
    const target=local?vm.web:vm,key=local?'prepareLocal':'bindShelf',original=target[key]
    target[key]=()=>{a.equal(vm.booted,false);throw new TypeError('token file:///abc')}
    vm.start(ui)
    a.equal(vm.booted,false);a.match(vm.failed,/B10-07-TYPE/);a.doesNotMatch(vm.failed,/token/)
    vm.background();a.equal(nodes.has(path),false)
    target[key]=original;vm.start(ui)
    a.equal(vm.booted,true);a.equal(vm.failed,'')
  }
})

await test('本机恢复跳过联网、续读、缓存回收和主题设置，不写用户的起始选项',async()=>{
  const s=saved()
  s.settings.startup=1;s.settings.theme=2;s.section=1;s.tab=4
  seed(path,JSON.stringify(s))
  const vm=new LibraryModel()
  life().begin(ctx.cacheDir);life().attempt(true)
  vm.media.trim=async()=>{calls.push('trim');return 0}
  vm.bookmarkWindow.take=()=>{calls.push('resume');return ''}
  vm.start(ui,'token',true);a.equal(vm.activeTab,2);a.equal(vm.section,3)
  vm.mounted();vm.mounted();await wait(90)
  a.deepEqual(calls,[]);a.equal(vm.web.ready,false)
  a.equal(vm.shelf.tab,4);a.equal(vm.shelf.section,1);a.equal(vm.shelf.settings.startup,1)
  a.equal(fileIo.readTextSync(mark),'12')
})
await test('网络会话不可用时首页仍可用，连接网站按钮能再次尝试',async()=>{
  life().begin(ctx.cacheDir)
  const vm=new LibraryModel()
  vm.start(ui);a.equal(vm.booted,true);a.deepEqual(calls,[])
  vm.mounted();vm.mounted();await wait(90)
  a.deepEqual(calls,['web']);a.equal(vm.booted,true);a.equal(vm.failed,'')
  a.equal(vm.web.ready,false);a.match(vm.web.latest.failed,/本机书架/)
  vm.web.connectService()
  a.deepEqual(calls,['web','web'])
  a.equal(fileIo.readTextSync(mark),'12')
})
await test('可选服务失败、恢复票据异常和触感服务不可用均不退出主界面',async()=>{
  life().begin(ctx.cacheDir)
  const vm=new LibraryModel()
  vm.web.initialize=()=>{throw Error('https://none/private')}
  vm.bookmarkWindow.take=()=>{throw Error('private')}
  vm.start(ui,'ticket');vm.mounted();await wait(90)
  a.equal(vm.booted,true);a.equal(vm.failed,'')
  a.equal(fileIo.readTextSync(mark),'12')
  a.ok(!calls.includes('vibrate')&&!calls.includes('icons'))
  vm.device.initialize();a.equal(vm.device.haptic,false)
  a.ok(notes.includes('B10-09'));a.ok(notes.includes('B10-11'));a.ok(notes.includes('B10-10'))
})
await test('启动途中进入后台或销毁，不在失效页面启动服务，重新前台只执行一次',async()=>{
  const vm=new LibraryModel()
  vm.start(ui);vm.mounted();vm.background();await wait(90)
  a.deepEqual(calls,[])
  vm.foreground();vm.mounted();await wait(90)
  a.deepEqual(calls,['web'])
  const abandoned=new LibraryModel()
  abandoned.start(ui);abandoned.mounted();abandoned.release();await wait(90)
  a.equal(calls.filter(x=>x==='web').length,1)
})
await test('已有账号的离线启动显示正确书库，切换前不访问凭据或启动下载',async()=>{
  const id='user-128'
  seed(base+'/accounts.json',JSON.stringify({users:[{id,name:'Offline'}],active:id}))
  const s=saved();s.owner=id
  seed(base+'/'+id+'/shelf.json',JSON.stringify(s))
  const vm=new LibraryModel()
  vm.start(ui,'',true);vm.mounted()
  await wait(90)
  a.equal(vm.shelf.owner,id);a.equal(vm.web.active.id,id);a.equal(vm.web.active.name,'Offline')
  a.equal(vm.shelf.records['local-77'].page,68)
  a.deepEqual(calls,[])
})
await test('仅保留系统错误号、来源白名单和行号，不输出书名、账号或请求内容',()=>{
  const now=Date.now()
  const raw={time:now,bundle_name:'com.nhshelf.reader',crash_type:'JsError',
    exception:{name:'TypeError',stack:'at get (/device/path/NameNotInApp.ets:12:3)\nat start (entry|src/main/ets/state/LibraryModel.ets:87:3)',message:'PRIVATE'}}
  a.equal(faultSummary(raw,now),'TypeError · LibraryModel  L87')
  a.equal(faultSummary({...raw,exception:{name:'PRIVATE',stack:'/private/user.ets:9999999:3'}},now),'JsError')
  a.equal(faultSummary({...raw,crash_type:'NativeCrash'},now),'NativeCrash')
  a.equal(faultSummary({...raw,bundle_name:'different'},now),'')
  a.equal(faultSummary(raw,now+86400001),'')
  a.equal(faultSummary({...raw,time:now+7},now),'')
  a.equal(diagnostic(Step.Context,{code:'PRIVATE',message:'PRIVATE'}),'B10-05')
  const result=[],stop=listenFault(s=>result.push(s))
  const item=params=>({params})
  const savedWatcher=watcher
  const send=()=>savedWatcher.onReceive('OS',[{name:hiAppEvent.event.APP_CRASH,appEventInfos:[item(raw),item({...raw,time:now-1,crash_type:'NativeCrash'})]}])
  send();a.deepEqual(result,['TypeError · LibraryModel  L87'])
  stop();stop();send()
  a.equal(watcher,undefined);a.equal(result.length,1)
})
await test('图片缓存不可写仍可启动本机书架，无关设备服务不参与启动',async()=>{
  const original=fileIo.mkdirSync
  seed(path,JSON.stringify(saved()))
  fileIo.mkdirSync=(name,...args)=>{
    if(name.startsWith(ctx.cacheDir+'/media'))throw Error('denied')
    return original(name,...args)
  }
  try {
    const vm=new LibraryModel()
    vm.start(ui,'',true)
    a.equal(vm.booted,true,vm.failed)
    a.equal(vm.grid[0].id,'local-77')
    a.equal(vm.record(vm.grid[0]).page,68)
    vm.mounted();await wait(90)
    a.deepEqual(calls,[])
  }finally{fileIo.mkdirSync=original}
})
await test('应用目录权限错误不会伪装成首次启动或覆盖账号、书库和进度日志',()=>{
  const access=fileIo.accessSync
  for (const name of [base+'/accounts.json',path,dir+'/reading.log']) {
    seed(path,JSON.stringify(saved()))
    seed(base+'/accounts.json',JSON.stringify({active:'guest',users:[{id:'guest',name:'访客'}]}))
    seed(dir+'/reading.log','')
    const before=fileIo.readTextSync(path)
    fileIo.accessSync=p=>{if(p===name)throw Error('private path');return access(p)}
    const vm=new LibraryModel()
    try {
      vm.start(ui)
      a.equal(vm.booted,false,name);a.match(vm.failed,/B10-06/)
      vm.background()
      a.equal(fileIo.readTextSync(path),before);a.ok(nodes.has(name))
    }finally{fileIo.accessSync=access}
    vm.start(ui);a.ok(vm.booted);a.equal(vm.record(vm.grid[0]).page,68)
  }
})
await test('读主快照时遇到临时 I/O 错误，不用较旧的备份覆盖新版',()=>{
  const prior=saved(),fresh=saved()
  fresh.records['local-77'].page=6
  seed(path+'.prev',JSON.stringify(prior));seed(path,JSON.stringify(fresh))
  const original=fileIo.readTextSync
  fileIo.readTextSync=p=>{if(p===path)throw Object.assign(Error('I/O error'),{code:13900005});return original(p)}
  const vm=new LibraryModel()
  try {
    vm.start(ui);a.equal(vm.booted,false);a.match(vm.failed,/B10-06-E13900005/)
    vm.background()
  }finally{fileIo.readTextSync=original}
  vm.start(ui);a.equal(vm.shelf.records['local-77'].page,6)
})
await test('快照换名期间进程中断时读取完整的新快照，写入失败也能再次恢复',()=>{
  const prior=saved(),fresh=saved()
  prior.revision=7;fresh.revision=9;fresh.records['local-77'].page=6
  seed(path+'.prev',JSON.stringify(prior));seed(path+'.next',JSON.stringify(fresh))
  const vm=new LibraryModel();vm.start(ui)
  a.equal(vm.booted,true);a.equal(vm.store.recovered,true)
  a.equal(vm.shelf.records['local-77'].page,6)
  const write=fileIo.writeSync
  fileIo.writeSync=()=>{throw Error('full')}
  try {vm.background()}finally{fileIo.writeSync=write}
  const again=new LibraryModel();again.start(ui)
  a.equal(again.shelf.records['local-77'].page,6)
  again.background()
  a.equal(JSON.parse(fileIo.readTextSync(path)).records['local-77'].page,6)
  a.equal(JSON.parse(fileIo.readTextSync(path+'.prev')).records['local-77'].page,68)
  a.equal(nodes.has(path+'.next'),false)
})
await test('账号快照恢复后单独保护有效备份，损坏的主文件不可被轮换为备份',()=>{
  const name=base+'/accounts.json'
  const text=JSON.stringify({active:'guest',users:[{id:'guest',name:'访客'}]})
  seed(name,'{bad');seed(name+'.prev',text);seed(path,JSON.stringify(saved()))
  const vm=new LibraryModel();vm.start(ui)
  a.ok(vm.booted);vm.store.save();vm.store.saveAccounts()
  a.equal(fileIo.readTextSync(name+'.prev'),text)
  a.equal(fileIo.readTextSync(name),text)
})
await test('首次进入前后台切换不会提前丢弃续读票据，回前台只恢复一次',async()=>{
  const vm=new LibraryModel(),s=saved()
  s.settings.readWindow=1;seed(path,JSON.stringify(s))
  const token='a'.repeat(32)
  seed(dir+'/resume.json',JSON.stringify({id:'local-77',page:68,token,until:Date.now()+30000}))
  const resumed=[]
  vm.read=(b,page)=>resumed.push([b.id,page])
  vm.start(ui,token);vm.mounted();vm.background();vm.foreground()
  await wait(100);vm.foreground();await wait(60)
  a.deepEqual(resumed,[['local-77',68]])
  a.equal(nodes.has(dir+'/resume.json'),false)
})
await test('后台通知组件抛错不应丢失正式阅读进度',()=>{
  const vm=new LibraryModel();seed(path,JSON.stringify(saved()))
  vm.start(ui);const b=vm.shelf.titles['local-77']
  vm.startReader(b,Array.from({length:100},()=>({})),68,false,false)
  vm.reader.page=6
  vm.onReaderVisibility=()=>{throw new TypeError('private')}
  vm.background()
  const boot=new LibraryModel();boot.start(ui)
  a.equal(boot.shelf.records[b.id].page,6)
  a.ok(notes.includes('B10-08-TYPE'))
})
await test('首屏加载清单包含全部跳转目的地且首个页面不直接依赖阅读和联网模块',()=>{
  const src=p=>readFileSync('entry/src/main/'+p,'utf8')
  const pages=JSON.parse(src('resources/base/profile/main_pages.json')).src
  a.equal(pages[0],'pages/Launch')
  for(const p of pages)a.match(src('ets/'+p+'.ets'),/@Entry/)
  for(const file of ['entryability/EntryAbility','pages/Launch','pages/Recovery','state/Lifecycle','ui/StartupPanel']){
    const text=src('ets/'+file+'.ets')
    a.doesNotMatch(text,/AppStorage(V2)?\.|@kit\.(RemoteCommunication|LiveView)Kit|from '\.\.\/state\/LibraryModel'/)
    for(const hit of text.matchAll(/'pages\/(\w+)'/g))a.ok(pages.includes('pages/'+hit[1]))
  }
})
await test('损坏的增量不会替换有效书目、覆盖进度或阻止后续日志生效',()=>{
  const s=saved(),id='local-77',book=s.titles[id],record=s.records[id]
  delete book.tagIds
  book.tags=[{id:84,type:'artist',name:'样本作者'}]
  seed(path,JSON.stringify(s))
  seed(dir+'/reading.log',[
    {revision:2,book:{id,count:12},record},
    {revision:3,book:{...book,title:'错误书名'},record:{...record,marks:null}},
    {revision:4,record:{...record,page:'6'}},
    {revision:1,record:{...record,page:8}}
  ].map(d=>JSON.stringify(d)).join('\n'))
  const vm=new LibraryModel();vm.start(ui)
  a.equal(vm.shelf.titles[id].title,book.title)
  a.deepEqual(vm.shelf.titles[id].tagIds,[84])
  a.equal(vm.shelf.records[id].page,8)
  vm.background()
  const next=new LibraryModel();next.start(ui)
  a.ok(next.booted);a.equal(next.shelf.records[id].page,8)
})
await test('无法连接或缓存页索引损坏时，书形按钮打开可重试的详情并能恢复阅读',async()=>{
  const vm=new LibraryModel();vm.start(ui,'',true)
  const b=Object.assign(new Book(),{id:'731',count:1,title:'样本'})
  seed(dir+'/online/731.json','[null]')
  vm.continueBook(b,true,0)
  a.equal(vm.screen,'detail');a.equal(vm.selectedPages.length,0)
  a.match(vm.web.detailError,/重试/)
  const pages=[new Page('page1',800,1200)]
  let attempts=0
  vm.web.connectService=()=>{vm.web.api={signed:false,detail:async(id,refresh)=>{
    attempts++;a.equal(id,b.id);a.equal(refresh,true)
    return {book:b,pages,related:[b]}
  }}}
  await vm.web.detailsFor(b,true)
  a.equal(attempts,1);a.equal(vm.web.detailError,'')
  a.equal(vm.selectedPages.length,1)
  vm.read(vm.selected);a.equal(vm.reader.page,1);vm.closeReader()
})
await test('图片失败后可重试，并发重试共用同一请求，解码失败可重新取图',async()=>{
  const vm=new LibraryModel();vm.start(ui,'',true)
  const b=Object.assign(new Book(),{id:'732',count:1,title:'样本'}),p=new Page('page1',800,1200)
  let attempts=0
  vm.media.remote={async loadImage(src,thumb,dest){
    if(++attempts===1)throw Error('offline')
    await wait(2);seed(dest,'image-'+attempts)
  }}
  await a.rejects(vm.media.get(b,p),/offline/)
  const [one,two]=await Promise.all([vm.media.get(b,p),vm.media.get(b,p)])
  a.equal(one,two);a.equal(attempts,2)
  a.equal(await vm.media.get(b,p),one);a.equal(attempts,2)
  await vm.media.get(b,p,false,true,true)
  a.equal(attempts,3);a.equal(fileIo.readTextSync(one),'image-3')
})
console.log('Total',count,'startup groups')
