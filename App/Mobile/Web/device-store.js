// Explicit device downloads live in this origin's IndexedDB, independently
// of the remote collection. Each page and its checkpoint commit atomically.
import {read,ui} from './ui.js';
import {imageData,archivePages,isArchive,isImage,compareNames} from './archive.js';

let opening;
function openStore(){
  if(!opening)opening=new Promise((resolve,reject)=>{
    if(!window.indexedDB){reject(new Error('当前浏览器无法使用本机存储。'));return;}
    const request=indexedDB.open('NHShelf.Device',1);
    request.onupgradeneeded=()=>{
      const db=request.result;
      db.createObjectStore('books',{keyPath:'key'});
      db.createObjectStore('pages',{keyPath:['key','number']});
      db.createObjectStore('mounts');
    };
    request.onerror=()=>reject(new Error('无法打开本机书库，请检查浏览器的存储权限。'));
    request.onblocked=()=>reject(new Error('请关闭其他旧版书架页面后重试。'));
    request.onsuccess=()=>{
      const db=request.result;
      db.onversionchange=()=>{db.close();opening=null;};
      db.onclose=()=>{opening=null;};
      resolve(db);
    };
  }).catch(e=>{opening=null;throw e;});
  return opening;
}
async function transaction(names,mode,begin){
  const db=await openStore();
  return new Promise((resolve,reject)=>{
    const tx=db.transaction(names,mode);
    let result,error;
    tx.oncomplete=()=>resolve(result);
    tx.onabort=()=>reject(error||tx.error||new Error('未能保存数据。'));
    const fail=e=>{error=e;tx.abort();};
    try{begin(tx,n=>{result=n;},fail);}catch(e){fail(e);}
  });
}
const request=(name,operation,mode='readonly')=>transaction([name],mode,(tx,done)=>{
  const req=operation(tx.objectStore(name));
  req.onsuccess=()=>done(req.result);
});
export const deviceBooks=()=>request('books',s=>s.getAll()).then(rows=>rows.sort((a,b)=>b.updated-a.updated));
export const deviceBook=key=>request('books',s=>s.get(key));
export async function devicePage(key,n){
  const page=await request('pages',s=>s.get([key,n]));
  return page?.data?{blob:new Blob([page.data],{type:page.type}),crc:page.crc}:page;
}
export const mountedFolder=()=>request('mounts',s=>s.get('folder'));
export const setFolder=handle=>request('mounts',s=>handle?s.put(handle,'folder'):s.delete('folder'),'readwrite');
const range=key=>IDBKeyRange.bound([key,0],[key,20000]);
export async function removeDeviceBook(key){
  pauseDevice(key);
  await transaction(['books','pages'],'readwrite',tx=>{
    tx.objectStore('books').delete(key);
    tx.objectStore('pages').delete(range(key));
  });
  changed(key);
}
function editBook(key,edit){
  return transaction(['books','pages'],'readwrite',(tx,done,fail)=>{
    const store=tx.objectStore('books'),req=store.get(key);
    req.onsuccess=()=>{
      try{
        const book=edit(req.result,tx.objectStore('pages'));
        if(book)store.put(book);
        else if(book===null)store.delete(key);
        done(book);
      }catch(e){fail(e);}
    };
  });
}
export async function updateReading(key,fields){
  return editBook(key,book=>book&&{...book,...fields});
}
const active=new Map();
const changed=key=>window.dispatchEvent(new CustomEvent('devicechange',{detail:key}));
export const running=key=>active.has(key);
export const anyRunning=()=>active.size>0;
export const pauseDevice=key=>active.get(key)?.abort();
export const pauseRemote=()=>{for(const [key,job] of active)if(key.startsWith('site:'))job.abort();};
window.addEventListener('pagehide',()=>{for(const job of active.values())job.abort();});
function check(signal){
  if(signal.aborted)throw new DOMException('已暂停','AbortError');
}
const explain=e=>e.name==='QuotaExceededError'?'设备空间不足。清理空间后可继续。':
  e.name==='AbortError'?'已暂停':e.name==='TypeError'?'数据传输中断，请重连后继续。':e.message||'传输中断，请重试。';
const sessionId=()=>Array.from(crypto.getRandomValues(new Uint32Array(4))).join('-');
async function storePages(key,prepare){
  if(active.has(key))return;
  if(active.size>=2)throw new Error('已有两本正在保存，请等待或先暂停一本。');
  const job=new AbortController(),signal=job.signal,token=sessionId();
  active.set(key,job);changed(key);
  try{
    const plan=await prepare(signal);
    check(signal);
    let book=await editBook(key,(old,pages)=>{
      if(old&&old.fingerprint===plan.fingerprint&&old.received===plan.pages)return old;
      if(old?.status==='saving'&&Date.now()-old.updated<45000&&old.token)
        throw new Error('另一个窗口正在保存这本书。如已关闭，请稍后重试。');
      if(old&&old.fingerprint!==plan.fingerprint){
        if(old.status==='ready')throw new Error('已下载的副本与当前版本不同，请先导出或移除旧副本。');
        pages.delete(range(key));old=null;
      }
      return {...old,key,id:plan.id||0,title:plan.title,pages:plan.pages,source:plan.source,local:plan.local,
        fingerprint:plan.fingerprint,received:old?.received||0,bytes:old?.bytes||0,marks:old?.marks||[],
        page:old?.page||0,updated:Date.now(),status:'saving',token,error:''};
    });
    changed(key);
    for(let n=book.received+1;n<=plan.pages;n++){
      check(signal);
      const part=await plan.load(n,signal);
      check(signal);
      book=await editBook(key,(current,pages)=>{
        if(!current||current.token!==token||current.received!==n-1)throw new DOMException('已暂停','AbortError');
        pages.put({key,number:n,...part});
        current.bytes+=part.data.byteLength;
        current.received=n;current.updated=Date.now();
        if(n===plan.pages){current.status='ready';current.token='';}
        return current;
      });
      changed(key);
    }
    return book;
  }catch(e){
    const message=explain(e);
    await editBook(key,book=>{
      if(!book||book.token!==token)return;
      if(!book.id&&!book.received)return null;
      return {...book,token:'',status:'paused',error:message,updated:Date.now()};
    }).catch(()=>{});
    if(e.name!=='AbortError')throw new Error(message);
  }finally{active.delete(key);changed(key);}
}
export const siteKey=id=>'site:'+id;
export async function downloadDevice(id,source=''){
  return storePages(siteKey(id),async signal=>{
    // The original host may have restarted or dropped its in-memory catalog.
    // Re-open the book before asking for a fresh transfer for a paused copy.
    const previous=await deviceBook(siteKey(id));
    if(previous&&previous.status!=='ready')await read('preview',{id,source},signal);
    const plan=await read('deviceBook',{id,source,confirm:true},signal);
    if(!plan?.fingerprint||!Number.isInteger(plan.pages)||plan.pages<1||plan.pages>20000)throw new Error('下载清单无效。');
    return {...plan,id,source:plan.local?'电脑副本':'在线作品',load:async(page,signal)=>{
      const timer=new AbortController(),timeout=setTimeout(()=>timer.abort(),60000);
      const abort=()=>timer.abort();
      signal.addEventListener('abort',abort,{once:true});
      try{
        const result=await fetch('/api/device-page',{method:'POST',credentials:'same-origin',cache:'no-store',signal:timer.signal,
          headers:{'X-NHShelf':'mobile','Content-Type':'application/json'},
          body:JSON.stringify({op:'devicePage',id,page,text:plan.fingerprint})});
        if(!result.ok){
          if(result.status===401&&!signal.aborted)ui.lock?.();
          const reason=await result.json().catch(()=>({}));
          throw new Error(reason.error||'未收到第 '+page+' 页。');
        }
        if(!result.headers.get('Content-Type')?.startsWith('image/'))throw new Error('收到无效的图片数据。');
        return await imageData(await result.blob());
      }catch(e){
        if(timer.signal.aborted&&!signal.aborted)throw new Error('等待图片超时，稍后可继续。');
        throw e;
      }finally{clearTimeout(timeout);signal.removeEventListener('abort',abort);}
    }};
  });
}
export function fileGroups(input){
  const sets=[],photos=new Map();
  for(const value of input){
    const file=value.file||value,path=(value.file&&value.path)||file.webkitRelativePath||file.name;
    if(/(^|\/)(\.|__MACOSX)/i.test(path))continue;
    if(isArchive(file.name)){
      sets.push({title:file.name.replace(/\.(cbz|zip)$/i,''),archive:file,files:[file]});
    }else if(isImage(file.name)){
      const dir=path.includes('/')?path.substring(0,path.lastIndexOf('/')):'所选图片';
      if(!photos.has(dir))photos.set(dir,[]);
      photos.get(dir).push(file);
    }
  }
  for(const [dir,files] of photos)sets.push({title:dir.split('/').at(-1),files:files.sort(compareNames)});
  return sets;
}
export async function importDevice(group){
  if(group.files.length>20000||group.files.reduce((s,f)=>s+f.size,0)>512*1024*1024)
    throw new Error('每本最多 512 MB、20000 页。');
  const pages=group.archive?await archivePages(group.archive):group.files.map(file=>({load:()=>imageData(file)}));
  // Use ordered page checksums, not a private folder path or a file name.
  let a=2166136261,b=0;
  const mix=n=>{a=Math.imul(a^n,16777619)>>>0;b=(Math.imul(31,b)+n)>>>0;};
  for(const item of pages){
    if(item.crc==null){
      const page=await item.load();item.crc=page.crc;item.size=page.data.byteLength;
    }
    mix(item.crc);mix(item.size);
  }
  const fingerprint=[pages.length,a,b].join('-');
  return storePages('file:'+fingerprint,async()=>({
    title:group.title||'本机作品',source:'文件导入',pages:pages.length,fingerprint,load:n=>pages[n-1].load()
  }));
}
