import {openKeys} from './crypto-adapter.mjs'
import {nodes,seed,handles,cancelTasks,fileIo} from './fs-adapter.mjs'
import {randomBytes,createCipheriv,createDecipheriv,createHash,randomUUID} from 'node:crypto'
import {readFileSync} from 'node:fs'
import {join} from 'node:path'
import {strict as a} from 'node:assert'
import {Shelf,Book,Tag,editRecord,QueueItem,Preset,Vote} from '../entry/src/main/ets/core/Models.ets'
const {unlock,seal,recoveryCode}=await import('../entry/src/main/ets/backup/Envelope.ets')
const {Portable,parseBackup,mergeShelves}=await import('../entry/src/main/ets/backup/Portable.ets')
const {BackupTarget,archiveName,saveBackup,inspectBackup,restoreBackup}=await import('../entry/src/main/ets/backup/BackupFiles.ets')
const {commitRestore}=await import('../entry/src/main/ets/backup/BackupWorker.ets')
const {LibraryStore}=await import('../entry/src/main/ets/storage/LibraryStore.ets')
let n=0
async function test(label,fn){await fn();a.equal(openKeys,0);a.equal(handles.size,0);console.log('PASS',++n,label)}
const raw=randomBytes(32), code=raw.toString('base64'), header=Buffer.concat([Buffer.from('NHSF1'),createHash('sha256').update(raw).digest()])
const ios={profile:'guest',credential:'IGNORED-BY-IMPORTER',options:{appearance:'深色',accent:'海蓝',layout:'大封面'},
 library:{version:1,entries:{'site-44':{card:{id:{site:{_0:44}},title:'中文 • 44',cover:{remote:{path:'galleries/811/cover.jpg',thumbnail:true}},pageCount:100,tags:[],tagIDs:[14],favorites:7},
 favorite:true,page:68,lastRead:123.5,bookmarks:[2,9,30,100,101,-1],downloaded:true,readingSeconds:18.75}},
 explore:{deck:{cards:[],index:0,batch:0},feedback:{}},settings:{mode:'双页',order:'从右向左',background:'纸白',previews:true,hideOnOpen:false,keepAwake:false,fitWidth:false},
 transfers:[{secret:'NEVER-RESTORE'}],lastTab:2,favoriteOrder:['site-44']}}
function combined(s){
 const nonce=randomBytes(12), c=createCipheriv('aes-256-gcm',raw,nonce)
 return Buffer.concat([nonce,c.update(JSON.stringify(s)),c.final(),c.getAuthTag()])
}
await test('NHSF1 与无文件头 combined 格式交叉读取，2001 纪元、书签和设置',()=>{
 const payload=combined(ios)
 for(const data of [payload,Buffer.concat([header,payload])]){
   const info=parseBackup(unlock(data,' '+code+'\n'),'guest'),s=info.shelf,r=s.records[44]
   a.equal(r.lastRead,978307323500);a.equal(r.page,68);a.deepEqual(r.marks,[2,9,30,100]);a.equal(r.seconds,18.75)
   a.equal(s.settings.reader.layout,2);a.equal(s.settings.reader.rtl,true);a.equal(s.settings.accent,1)
   a.equal(s.titles[44].downloaded,false);a.equal(r.wasDownloaded,true);a.equal(s.transfers.length,0)
   a.doesNotMatch(JSON.stringify(info),/IGNORED|NEVER|credential/)
 }
})
await test('独立解密鸿蒙输出，随机恢复码、随机 IV、篡改与错码拒绝',()=>{
 a.notEqual(recoveryCode(),recoveryCode())
 const text=JSON.stringify(ios),data=seal(text,code)
 a.notDeepEqual(data,seal(text,code))
 a.deepEqual(Buffer.from(data.slice(0,37)),header)
 const d=createDecipheriv('aes-256-gcm',raw,data.slice(37,49));d.setAuthTag(data.slice(-16))
 a.equal(Buffer.concat([d.update(data.slice(49,-16)),d.final()]).toString('utf8'),text)
 for(const offset of [1,6,39,55,data.length-1]){const bad=data.slice();bad[offset]^=1;a.throws(()=>unlock(bad,code))}
 a.throws(()=>unlock(data,recoveryCode()));a.throws(()=>unlock(data,'x'))
})
await test('账号、ID 与外部路径隔离，拒绝无效版本和空库伪装',()=>{
 for(const patch of [{profile:'account-42'},{library:{...ios.library,version:3}},{library:[]},{library:{}}])
   a.throws(()=>parseBackup(JSON.stringify({...ios,...patch}),'guest'))
 const bad=structuredClone(ios)
 bad.library.entries['site-44'].card.cover.remote.path='file:///private/token'
 a.equal(parseBackup(JSON.stringify(bad),'guest').shelf.titles[44].cover,'')
 bad.library.entries['site-44'].card.id.site._0=45
 a.throws(()=>parseBackup(JSON.stringify(bad),'guest'))
 a.throws(()=>parseBackup(JSON.stringify(ios),'user-42'))
})
const s=new Shelf(),b=Object.assign(new Book(),{id:'local-'+randomUUID(),title:'海/:\\岛👒',count:3,added:Date.now(),tags:[new Tag(-99,'artist','风')]})
const web=Object.assign(new Book(),{id:'94',title:'九十四',cover:'galleries/23/thumb.webp',count:100,downloaded:true,mediaId:'23'})
const localRecord=editRecord(s,b);localRecord.page=3;localRecord.fraction=0.42;localRecord.lastRead=Date.now()-200
localRecord.marks=[1,2];localRecord.learned=.65;localRecord.evidenceAt=Date.now()-3000;localRecord.coverPage=2
const online=editRecord(s,web);online.page=68;online.favorite=true;online.marks=[2,5];online.lastRead=Date.now()-4000
s.favoriteOrder=['94'];s.settings.theme=2;s.settings.reader.embeddedOCR=true;s.settings.reader.autoTranslate=true;s.settings.reader.showLettering=false
s.settings.reader.sourceLang='ja';s.settings.reader.targetLang='zh-Hant'
s.settings.reader.tapRatio=.4;s.settings.reader.rtl=true;s.settings.reader.layout=3
s.settings.presets=[Object.assign(new Preset(),{name:'测试方案'})];s.settings.readWindow=2
s.settings.muted=['tab','later','heart'];s.settings.ignore=['避开']
s.explore.queues[1].current.cards=[Object.assign(new QueueItem(),{id:'94',reason:'画风  /  收藏'})]
s.explore.queues[2].seed='94';s.explore.mode=1
s.explore.feedback=[Object.assign(new Vote(),{id:'94',scope:'tags',tagIds:[8,9],action:'skip',time:Date.now()-500})]
s.mounts=[{id:'never',uri:'file://docs/PRIVATE'}];s.secret='PRIVATE'
const portable=JSON.stringify(new Portable(s))
await test('iOS 可读的编号与恢复字段，保留非完读末页、条漫小数、探索队列、反馈和方案',()=>{
 a.doesNotMatch(portable,/PRIVATE|readWindow|mounts|credential|recoveryCode/)
 const envelope=JSON.parse(portable)
 a.equal(envelope.library.entries['site-94'].card.id.site._0,94)
 a.ok(Object.keys(envelope.library.entries).includes('local-'+b.id.slice(6).toUpperCase()))
 const out=parseBackup(portable,'guest').shelf,r=out.records[b.id]
 a.equal(r.completedRun,false);a.equal(r.finishedAt,0);a.equal(r.page,3);a.equal(r.fraction,.42);a.equal(r.learned,.65)
 a.equal(r.coverPage,2);a.equal(out.titles[b.id].missing,true);a.equal(out.explore.mode,1);a.equal(out.explore.queues[2].seed,'94')
 a.deepEqual(out.explore.feedback[0].tagIds,[8,9]);a.equal(out.explore.queues[1].current.cards[0].reason,'画风  /  收藏')
 a.equal(out.settings.presets[0].name,'测试方案');a.equal(out.settings.reader.tapRatio,.4)
 a.equal(out.settings.reader.embeddedOCR,true);a.equal(out.settings.reader.autoTranslate,true)
 a.equal(out.settings.reader.showLettering,false);a.equal(out.settings.reader.sourceLang,'ja');a.equal(out.settings.reader.targetLang,'zh-Hant')
 a.equal(out.settings.readWindow,-1);a.deepEqual(out.settings.ignore,['避开']);a.match(archiveName(b),/^【海---岛👒】local-/)
})
await test('同账号无损合并，较新进度优先，书签并集，保持本机隐私开关',()=>{
 const old=new Shelf(),r=editRecord(old,web)
 r.page=96;r.lastRead=Date.now();r.marks=[1,5];old.settings.history=false;old.settings.readWindow=0
 const merged=mergeShelves(old,parseBackup(portable,'guest').shelf,true)
 a.equal(merged.records[94].page,96);a.deepEqual(merged.records[94].marks,[1,2,5])
 a.equal(merged.settings.history,false);a.equal(merged.settings.readWindow,0);a.equal(merged.settings.theme,2)
 a.equal(merged.titles[94].downloaded,true);a.deepEqual(r.marks,[1,5])
})
const cbz=name=>readFileSync(join(process.env.NHSHELF_REFERENCE||'./tests/reference','QA',name+'.cbz'))
const small=cbz('Tide-demo'),hundred=cbz('Pages-100')
const root='/data/files/library/guest',dest='/data/export'
seed(root+'/books/'+b.id+'/book.cbz',small);seed(root+'/books/94/book.cbz',hundred);seed(dest)
const t=Object.assign(new BackupTarget(),{root,owner:'guest',uri:'file://docs'+dest,folder:true,offline:true})
const store=new LibraryStore();store.initialize('/data/fresh','/data/cache')
const saved=await saveBackup(t,JSON.stringify(s),code)
const src=Object.assign(new BackupTarget(),t,{uri:t.uri+'/'+saved.name,root:store.root})
const dir=dest+'/'+saved.name,rawLocal=dir+'/导入作品/'+archiveName(b)
const json=()=>JSON.stringify(store.shelf),check=()=>inspectBackup(src,json(),code)
await test('完整文件夹和独立索引，3 页与 100 页原件不变，拒绝覆盖非空目标',async()=>{
 a.equal(saved.copies,2);a.equal((await check()).copies,2);a.deepEqual(nodes.get(rawLocal).bytes,small)
 a.deepEqual(nodes.get(dir+'/离线作品/site-94.cbz').bytes,hundred)
 const target={...src,folder:false,uri:src.uri+'/用户数据.nhbackup'}
 const report=await inspectBackup(target,json(),code);a.equal(report.missing,1);a.equal(report.copies,0)
 await a.rejects(()=>saveBackup(target,JSON.stringify(s),code));a.equal((await check()).count,2)
})
await test('检查后源变化、损坏、目录链接、取消均不会修改书库和原件',async()=>{
 const before=json(),audit=await check(),node=nodes.get(rawLocal)
 node.bytes[0]^=1;await a.rejects(restoreBackup(src,json(),code,audit,true));node.bytes[0]^=1
 node.link=true;await a.rejects(check);node.link=false
 cancelTasks(true);await a.rejects(restoreBackup(src,json(),code,audit,true));cancelTasks(false)
 a.equal(json(),before);a.deepEqual(nodes.get(rawLocal).bytes,small)
 a.equal(Array.from(nodes.keys()).some(k=>k.startsWith(store.root+'/books/.restore-')),false)
})
await test('提交失败回滚、重复恢复、两本离线重启与页码保持',async()=>{
 const audit=await check(),before=json()
 const first=await restoreBackup(src,json(),code,audit,true)
 const save=store.save;store.save=()=>{throw Error('模拟空间不足')}
 a.throws(()=>commitRestore(store,store.shelf,audit,first))
 a.equal(json(),before);a.equal(fileIo.accessSync(store.root+'/books/94'),false);store.save=save
 const result=await restoreBackup(src,json(),code,audit,true)
 commitRestore(store,store.shelf,audit,result)
 a.equal((await check()).copies,0)
 const boot=new LibraryStore();boot.initialize('/data/fresh','/data/cache')
 a.equal(boot.index(boot.shelf.titles[b.id]).length,3);a.equal(boot.index(boot.shelf.titles[94]).length,100)
 a.equal(boot.shelf.records[94].page,68);a.equal(boot.shelf.titles[b.id].missing,false)
 a.deepEqual(nodes.get(boot.root+'/books/94/book.cbz').bytes,hundred)
})
console.log('Total',n,'passed. Node Crypto + in-memory file adapter. No iOS or Harmony device runtime.')
