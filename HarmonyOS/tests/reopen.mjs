// Fresh host processes use the same private QA files. No sign-in, network or device.
import a from 'node:assert/strict'
import {spawnSync} from 'node:child_process'
import fs from 'node:fs'
import {basename,dirname,join,resolve} from 'node:path'
import {pathToFileURL} from 'node:url'
import {mountDisk} from './disk-adapter.mjs'
import {calls} from './boot-adapter.mjs'
import {taskpool} from './fs-adapter.mjs'

const [phase,dir,source]=process.argv.slice(2)
const phases=['seed','resume','preview','confirm','incognito','verify']
if (!phases.includes(phase)) {
  fs.mkdirSync('test-output',{recursive:true})
  const out=fs.realpathSync('test-output')
  const temp=fs.mkdtempSync(join(out,'reopen-'))
  const previous=phase==='--from'?resolve(dir):process.cwd()
  try {
    for(const name of phases){
      const result=spawnSync(process.execPath,[...process.execArgv,process.argv[1],name,temp,
        name==='seed'?previous:process.cwd()],{stdio:'inherit',timeout:60000})
      a.equal(result.status,0,result.error?.message??name)
    }
    console.log('Total',phases.length,'fresh processes with real disk I/O, simulated picker, transport and PNG metadata.')
  }finally{
    if(dirname(fs.realpathSync(temp))===out && /^reopen-[a-zA-Z0-9]+$/.test(basename(temp))) {
      fs.rmSync(temp,{recursive:true})
    }
  }
  process.exit(0)
}

const disk=mountDisk(dir)
const load=name=>import(pathToFileURL(join(source,'entry/src/main/ets',name+'.ets')).href)
const {LibraryModel}=await load('state/LibraryModel')
const {ReadingController}=await load('reader/ReadingController')
const {Book}=await load('core/Models')
const {Incoming}=await load('net/Incoming')
const {WireRequest,ResponseMeta}=await load('net/Policy')
globalThis.Scroller=class{}
globalThis.Curve={EaseOut:0}
const alerts=[]
const context={filesDir:'/data/files',cacheDir:'/data/cache'}
const vm=new LibraryModel()
vm.start({getHostContext:()=>context,getPromptAction:()=>({showToast:o=>alerts.push(o.message)}),
  animateTo:(_,fn)=>fn()},'',true)
a.ok(vm.booted,vm.failed)
const shelf=vm.shelf
const sample=n=>fs.readFileSync(join(process.env.NHSHELF_REFERENCE||'tests/reference','QA',n+'.cbz'))
const find=count=>Object.values(shelf.titles).find(b=>b.count===count&&!b.downloaded)
const local=n=>'/data/picked/'+n+'.cbz'
function open(b,page=0,preview=false,hidden=false){
  vm.read(b,page,preview,hidden)
  a.ok(vm.reader,alerts.join(' '))
  return new ReadingController(vm,vm.reader)
}
function close(c){c.finish();vm.closeReader()}
async function image(b,n){
  const path=await vm.media.get(b,vm.pages[n-1])
  const data=fs.readFileSync(disk.local(path))
  a.equal(data.toString('hex',0,8),'89504e470d0a1a0a')
  return data
}
const siteId='731'
if(phase==='seed'){
  Object.assign(shelf.settings,{liveTransfers:false,backgroundDownloads:false,feedback:false,readWindow:0})
  fs.mkdirSync(disk.local('/data/picked'),{recursive:true})
  for(const n of ['Pages-100','Tide-demo'])fs.writeFileSync(disk.local(local(n)),sample(n))
  fs.writeFileSync(disk.local(local('bad')),sample('Pages-100').subarray(0,120))
  await disk.pick(vm,[])
  await disk.pick(vm,[local('bad')])
  a.equal(Object.keys(shelf.titles).length,0)
  const send=taskpool.Task.sendData
  taskpool.Task.sendData=(...args)=>{send(...args);vm.cancelImport()}
  try{await disk.pick(vm,[local('Pages-100')])}finally{taskpool.Task.sendData=send}
  a.equal(vm.busy,'');a.equal(vm.importing,false)
  a.deepEqual(fs.readdirSync(disk.local(vm.store.root+'/books')),[])
  await disk.pick(vm,[local('Tide-demo'),local('Pages-100')])
  a.equal(Object.keys(shelf.titles).length,2,alerts.join(' '))
  a.equal(vm.section,3)
  const three=open(find(3))
  await image(find(3),1);three.step(1);a.equal(three.current,2);close(three)
  // Simulate an interrupted binary response and a matching HTTP 206 continuation.
  const bytes=sample('Pages-100'),etag='"qa1"',split=65536
  const ranges=[]
  vm.web.api={signed:true,async download(id,path,offset,validator,canceled,progress){
    ranges.push(offset)
    const req=Object.assign(new WireRequest('https://example.invalid/file','media','GET',false),{offset,validator,canceled})
    const meta=Object.assign(new ResponseMeta(),{status:offset?206:200,etag,size:bytes.length-offset,
      range:offset?'bytes '+offset+'-'+(bytes.length-1)+'/'+bytes.length:''})
    const sink=new Incoming(req,path,progress)
    try{
      sink.accept(Uint8Array.from(bytes.subarray(offset,offset?bytes.length:split)).buffer,meta)
      await sink.finish(meta)
    }finally{sink.close()}
  }}
  const b=Object.assign(new Book(),{id:siteId,title:'QA',count:100})
  vm.downloads.queue(b);await vm.downloads.next()
  a.equal(shelf.transfers[0].state,'failed')
  vm.downloads.resume(shelf.transfers[0]);await vm.downloads.next()
  a.deepEqual(ranges,[0,split]);a.equal(shelf.transfers.length,0,alerts.join(' '))
  a.ok(shelf.titles[siteId].downloaded)
  vm.web.api=undefined
  const c=open(find(100))
  for(let i=1;i<68;i++)c.step(1)
  a.equal(c.current,68);close(c)
  console.log('PASS seed · cancel, corrupt CBZ, 3+100 pages, resumed binary transfer, page 068')
} else {
  const book=find(100),saved=vm.record(book)
  a.equal(vm.record(find(3)).page,2)
  a.equal(saved.page,['incognito','verify'].includes(phase)?6:68)
  a.equal(saved.completedRun,false)
  if (phase==='resume'){
    vm.continueBook(book,false,20);a.equal(vm.screen,'home')
    vm.continueBook(book,false,0);a.equal(vm.screen,'detail')
    vm.back();vm.continueBook(book,true,0);a.equal(vm.reader.page,68)
    await image(book,68)
    const c=new ReadingController(vm,vm.reader)
    c.changeSize(400,860);c.beginGesture(true)
    c.pinch({scale:2,pinchCenterX:200,pinchCenterY:430})
    a.equal(c.transform.scale,2)
    c.drag({offsetX:-110,offsetY:8});c.release({offsetX:-110,offsetY:8})
    a.equal(c.current,68);c.back();a.equal(c.transform.scale,1);a.ok(vm.reader)
    c.jump(5);c.jump(100);a.equal(c.lastJump,68)
    vm.background();a.equal(saved.page,68);vm.foreground()
    c.jump(c.lastJump);a.equal(c.current,68);a.equal(c.lastJump,0)
    c.jump(25);close(c);a.equal(saved.page,68)
    vm.setContinue(book,-1);a.ok(!vm.current.some(b=>b.id===book.id))
    vm.chooseSection(0);a.ok(vm.grid.some(b=>b.id===book.id))
    vm.setContinue(book,1);a.equal(vm.current[0].id,book.id)
    vm.openLists(book);a.ok(vm.nameList('周末'));a.ok(!vm.nameList('周末'))
    const group=vm.lists()[0];a.deepEqual(group.ids,[book.id])
    vm.changeList(group,book);a.deepEqual(group.ids,[]);vm.changeList(group,book)
    const other=find(3)
    vm.openLists(undefined,[book,other]);vm.addBatch(group)
    a.deepEqual(group.ids,[book.id,other.id])
    a.equal(vm.nextTitle(book).id,other.id)
    vm.moveTitle(group,other.id,-5);a.deepEqual(group.ids,[other.id,book.id])
    vm.changeList(group,other)
    a.ok(vm.nameList('周末阅读','周末'));vm.back()
    vm.toggleFollow(123,'demo');a.ok(vm.followed(123,'demo'))
    vm.toggleFollow(0,'demo');vm.toggleFollow(123,'demo');a.ok(!vm.followed(123,'demo'))
    vm.filter='abc';vm.sort=2;vm.chooseSection(1);vm.chooseSection(0)
    a.equal(vm.filter,'abc');a.equal(vm.sort,2)
    console.log('PASS resume · offline 068, independent page 2, card, button, zoom and pan')
  } else if (phase==='preview'){
    a.equal(saved.continueState,1)
    a.ok(vm.followed(0,'demo'))
    a.equal(vm.lists()[0].name,'周末阅读');a.deepEqual(vm.lists()[0].ids,[book.id])
    const before=JSON.stringify(saved)
    for(const page of [5,100]){
      const c=open(book,page,true);c.changeSize(1200,800);c.changeSize(400,860)
      a.equal(c.current,page);close(c)
    }
    a.equal(JSON.stringify(saved),before);vm.background()
    console.log('PASS preview · 005 and 100 keep 068 across rotation')
  } else if(phase==='confirm'){
    const c=open(book,5,true);c.confirm();a.equal(saved.page,5)
    c.jump(35);c.step(1);a.equal(saved.page,36);a.equal(c.lastJump,0)
    c.jump(5);c.confirm();a.equal(saved.page,5);c.step(1)
    a.equal(saved.page,6);a.equal(c.preview,false)
    // Deliberately exit without background/close: the journal alone must restore 006.
    console.log('PASS confirm · 005 → 006, abrupt exit before snapshot')
  } else if(phase==='incognito'){
    const before=JSON.stringify(saved)
    const c=open(book,40,false,true);c.jump(99);c.step(1);vm.background();close(c)
    a.equal(JSON.stringify(saved),before)
    console.log('PASS incognito · 006 unchanged after page 100 and background')
  } else {
    const c=open(book);a.equal(c.current,6);const expected=await image(book,6);close(c)
    const d=open(shelf.titles[siteId],6)
    a.deepEqual(await image(shelf.titles[siteId],6),expected)
    const downloaded=shelf.titles[siteId]
    const cached=await vm.media.get(downloaded,vm.pages[5])
    fs.writeFileSync(disk.local(cached),'broken cache')
    const repaired=await vm.media.get(downloaded,vm.pages[5],false,true,true)
    a.deepEqual(fs.readFileSync(disk.local(repaired)),expected)
    close(d);a.equal(saved.page,6)
    console.log('PASS verify · 006 persisted, offline CBZ bytes and cache repair')
  }
}
a.equal(calls.includes('web'),false)
a.equal(disk.openCount(),0)
process.exit(0)
