import {nodes,handles,seed,log,cancelTasks,fileIo} from './fs-adapter.mjs'
import {strict as a} from 'node:assert'
import {readFileSync} from 'node:fs'
import {join} from 'node:path'
import {Mount,Book,Shelf,Page,editRecord,MAX_BOOK,MAX_PAGE,inSection} from '../entry/src/main/ets/core/Models.ets'
import {ComicZip} from '../entry/src/main/ets/core/Archive.ets'
import {EntryInfo,relativeOK,mountedUri,documentUri,mountedId,enumerate,newVolumeBook,installVolumeBook,finishScan} from '../entry/src/main/ets/core/Volumes.ets'
const {ScanRequest,scanAndIndex,targets}=await import('../entry/src/main/ets/storage/VolumeScan.ets')
const {readFolderPage,checkedUri,scanVolume}=await import('../entry/src/main/ets/storage/VolumeAccess.ets')
const {LibraryStore}=await import('../entry/src/main/ets/storage/LibraryStore.ets')
const {prepare,publishBook,ImportJob}=await import('../entry/src/main/ets/storage/ImportService.ets')
const {folderFor,copyFrom}=await import('../entry/src/main/ets/storage/Files.ets')
let n=0
async function test(title,fn){await fn();a.equal(handles.size,0);console.log('PASS',++n,title)}
const sample=name=>readFileSync(join(process.env.NHSHELF_REFERENCE||'./tests/reference','QA',name+'.cbz'))
const hundred=sample('Pages-100'),small=sample('Tide-demo')
const source={length:hundred.length,read:(p,n)=>new Uint8Array(hundred.buffer,hundred.byteOffset+p,n)}
const zip=new ComicZip(source)
const page=n=>zip.extract(source,zip.pages[n-1])
const library=new LibraryStore();library.initialize('/data/files','/data/cache')
const mount=Object.assign(new Mount(),{uri:'file://docs/picked',id:'volume-one',title:'外部书库'})
const root=library.root,m=library.shelf
m.mounts.push(mount)
await test('绝对路径、父目录、链接与百分号编码边界',()=>{
 for(const part of ['.','..','../翻页.png','/a','a//b','a/.private/b','a\\b','a:bad','__MACOSX/b','\0abc'])a.equal(relativeOK(part),false)
 for(const uri of ['file://docs/../example','file://docs/%2E./abc','file://docs/a%2Fb','https://test/1','file://docs/a?token'])a.equal(documentUri(uri),false)
 a.equal(mountedUri(mount.uri,'云盘/a #1%?.cbz'),mount.uri+'/%E4%BA%91%E7%9B%98/a%20%231%25%3F.cbz')
 a.notEqual(mountedId('a','b'),mountedId('a','b',true))
})
await test('子目录不可访问时保留旧记录，超大文件、合计上限与取消',()=>{
 const e=enumerate({children(q){if(q)throw Error();return [new EntryInfo('a',0,0,true),
   new EntryInfo('big.cbz',MAX_BOOK+1,0),new EntryInfo('big.png',MAX_PAGE+1,0),new EntryInfo('ok.zip',10,0)]},canceled:()=>false})
 a.equal(e.entries.length,1);a.equal(e.skipped,3);a.ok(e.incomplete)
 const excess=enumerate({children:()=>Array.from({length:45},(_,i)=>new EntryInfo(i+'.jpg',MAX_PAGE,8)),canceled:()=>false})
 a.equal(excess.entries.length,0)
 a.throws(()=>enumerate({canceled:()=>true}))
})
await test('只读递归，散图自然排序、元数据、损坏包跳过，云端不解包',async()=>{
 seed('/picked');seed('/picked/画册');seed('/picked/child')
 seed('/picked/child/坏.zip','bad')
 seed('/picked/百页.cbz',hundred);seed('/picked/child/云.cbz',small,{location:2})
 seed('/picked/画册/10.png',page(10));seed('/picked/画册/2.png',page(2));seed('/picked/画册/1.png',page(1))
 seed('/picked/画册/ComicInfo.xml','<ComicInfo><Title>晨雾</Title><Writer>青岸</Writer></ComicInfo>')
 seed('/picked/.hidden.png',page(20));seed('/picked/alias',null,{link:true});seed('/picked/alias/page.jpg','x')
 a.throws(()=>checkedUri(mount.uri,'alias/page.jpg'))
 const result=JSON.parse(await scanAndIndex(new ScanRequest(mount,root,[])))
 a.equal(result.books.length,3);a.equal(result.skipped,1)
 for(const b of result.books)installVolumeBook(m,b)
 a.equal(inSection(m,3).length,3)
 const [cloud]=result.books.filter(b=>b.cloud)
 a.deepEqual(targets(mount,cloud),[mountedUri(mount.uri,'child/云.cbz')])
 a.equal(library.index(cloud).length,0)
 const [album]=result.books.filter(b=>b.images)
 a.equal(album.title,'晨雾');a.deepEqual(library.index(album).map(x=>x.src),['folder:画册/1.png','folder:画册/2.png','folder:画册/10.png'])
 const [a100]=result.books.filter(b=>b.count===100)
 a.equal(library.index(a100).length,100)
 a.ok(!nodes.has(folderFor(root,a100.id)+'/book.cbz'))
 a.ok(log.every(x=>!x.startsWith('/picked')))
})
await test('按需页校验并检测文件变更，重新索引保留书签、进度与原标识',async()=>{
 const [album]=Object.values(m.titles).filter(b=>b.images)
 const old=library.index(album)[1]
 const record=editRecord(m,album);record.page=2;record.marks=[1,3]
 await readFolderPage(mount.uri,old,'/data/cache/pg')
 a.deepEqual(nodes.get('/data/cache/pg').bytes,Buffer.from(page(2)))
 nodes.get('/picked/画册/2.png').mtime++
 await a.rejects(readFolderPage(mount.uri,old,'/data/cache/pg'))
 const result=JSON.parse(await scanAndIndex(new ScanRequest(mount,root,Object.values(m.titles))))
 a.ok(result.books.some(b=>b.id===album.id))
 a.ok(!result.books.some(b=>b.count===100))
 for(const b of result.books)installVolumeBook(m,b)
 a.deepEqual(m.records[album.id].marks,[1,3]);a.equal(m.records[album.id].page,2)
 a.equal(finishScan(m,mount,new Set(),false),0)
 a.equal(finishScan(m,mount,new Set(),true),3)
 a.equal(inSection(m,3).length,0)
 a.equal(m.records[album.id].page,2)
})
await test('用户点选云端文件后更新索引，取消流程不写回外部文档',async()=>{
 const cloud=Object.values(m.titles).find(b=>b.cloud)
 nodes.get('/picked/child/云.cbz').location=3
 const req=new ScanRequest(mount,root,Object.values(m.titles),cloud.id)
 const result=JSON.parse(await scanAndIndex(req))
 a.equal(result.books.length,1);a.equal(result.books[0].id,cloud.id)
 a.equal(result.books[0].count,3);a.equal(result.books[0].cloud,false)
 a.deepEqual(nodes.get('/picked/child/云.cbz').bytes,small)
 cancelTasks(true);await a.rejects(scanAndIndex(req));cancelTasks(false)
})
await test('实际导入副本、持久化、断开源、完全重开、备份恢复及多账号',async()=>{
 seed('/picked/only.cbz',hundred)
 const job=Object.assign(new ImportJob(),{root,source:'file://docs/picked/only.cbz'})
 const stage=fileIo.mkdtempSync(root+'/books/.import-')
 const b=await prepare(job,stage);publishBook(root,stage,b);m.titles[b.id]=b
 a.deepEqual(nodes.get(folderFor(root,b.id)+'/book.cbz').bytes,hundred)
 const r=editRecord(m,b);r.page=68;library.save()
 nodes.delete('/picked/only.cbz')
 const boot=new LibraryStore();boot.initialize('/data/files','/data/cache')
 a.equal(boot.shelf.records[b.id].page,68);a.equal(boot.index(b).length,100)
 boot.open('user-33','/data/cache');a.equal(boot.shelf.titles[b.id],undefined)
 boot.open('guest','/data/cache');a.equal(boot.shelf.records[b.id].page,68)
 const record=boot.shelf.records[b.id];record.page=6;boot.saveReading(record,b)
 boot.open('guest','/data/cache');a.equal(boot.shelf.records[b.id].page,6)
 boot.save();nodes.get(root+'/shelf.json').bytes=Buffer.from('{bad')
 const next=new LibraryStore();next.initialize('/data/files','/data/cache')
 a.equal(next.recovered,true);a.equal(next.shelf.records[b.id].page,68)
 a.throws(()=>copyFrom(folderFor(root,b.id)+'/book.cbz',folderFor(root,b.id)+'/book.cbz'))
 a.deepEqual(nodes.get(folderFor(root,b.id)+'/book.cbz').bytes,hundred)
})
console.log('Total',n,'passed. Simulated file/SDK boundary. PNG metadata via IHDR, no native decoding.')
