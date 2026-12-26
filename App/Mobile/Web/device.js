import {ui,h,button,tool,icon,stack,group,row,menuItem,text,empty,segmented,progress,bytes,meta,title,
  loadPicture,go,run,still,onExit,listen,sheet,onSheetClose,confirmAction,closeSheet,toast,loader,when} from './ui.js';
import {deviceBooks,deviceBook,devicePage,mountedFolder,setFolder,removeDeviceBook,siteKey,running,
  pauseDevice,downloadDevice,fileGroups,importDevice} from './device-store.js';
import {packBook,isImage,isArchive} from './archive.js';

const readLocal=book=>go('read',{device:book.key});
const openLibrary=()=>go('device',{},ui.route.view==='queue');
export const destination=()=>segmented([['queue','电脑队列','desktop'],['device','此设备','phone']],
  ui.route.view,key=>key!==ui.route.view&&go(key,{},true),'download-to');

const pending=new Map();
function begin(id,source,title){
  // The browser can decline the persistence request. Downloads can still
  // use best-effort storage. Encourage exporting an independent copy.
  navigator.storage?.persist?.().catch(()=>{});
  const key=siteKey(id);
  if(running(key))return;
  // The manifest itself may be slow. Show the requested title and a pause
  // control immediately, even before the first persistent checkpoint.
  const item={key,id,title,local:source==='local',epoch:ui.epoch,bytes:0,received:0,pages:0,updated:Date.now()};
  pending.set(key,item);
  return downloadDevice(id,source).then(book=>{
    if(book&&item.epoch===ui.epoch)toast('已保存到此设备，共 '+book.pages+' 页');
    if(!book)item.error='已暂停';
  }).catch(e=>{
    item.error=e.message;
    if(item.epoch===ui.epoch)throw e;
  }).finally(()=>{
    if(pending.get(key)===item&&(!item.error||item.epoch!==ui.epoch))pending.delete(key);
    if(refreshDeviceList)run(null,refreshDeviceList);
  });
}
export async function saveOnDevice(item,source=''){
  const key=siteKey(item.id),signal=ui.signal;
  const book=await deviceBook(key);
  still(signal);
  if(book?.status==='ready'){
    sheet('此设备已有副本',stack(h('strong','',book.title),text(meta(book.pages+' 页',bytes(book.bytes),book.page&&'读到第 '+book.page+' 页')),
      button('阅读本机副本',()=>readLocal(book),'book','primary'),button('管理此设备书库',openLibrary,'phone','soft')));
    return;
  }
  const start=button(book?'继续下载':'开始保存',()=>{
    closeSheet();
    const job=begin(item.id,source,item.title);
    openLibrary();
    return job;
  },'queue','primary');
  sheet('下载到此设备',stack(h('strong','',item.title),
    text('逐页存入此浏览器的书库，阅读进度和书签也只保存在此设备。传输时请保持页面打开。','copy'),
    text('副本在退出配对后仍可打开。清除网站数据会删除副本，重要作品请另存为 CBZ。'),
    running(key)?button('查看保存进度',openLibrary,'phone','primary'):start));
}

// Covers and page previews are local Blob URLs. Limit retained references
// to the visible rows, including in long books, and release them on exit.
export function localPictures(dispose){
  const visible=new Map(),paths=new WeakMap();
  const release=el=>{
    const value=visible.get(el);
    if(!value)return;
    if(value.url)URL.revokeObjectURL(value.url);
    value.img?.remove();visible.delete(el);
  };
  const watch=new IntersectionObserver(entries=>{
    for(const {target:el,isIntersecting} of entries){
      if(!isIntersecting){release(el);continue;}
      if(visible.has(el)||!el.isConnected)continue;
      const token={},[key,n]=paths.get(el);
      visible.set(el,token);
      devicePage(key,n).then(page=>{
        if(!page||visible.get(el)!==token||!el.isConnected)return;
        token.url=URL.createObjectURL(page.blob);
        token.img=loadPicture(token.url,'','',false);el.append(token.img);
      }).catch(()=>release(el));
    }
  },{rootMargin:'140px'});
  dispose(()=>{watch.disconnect();for(const el of visible.keys())release(el);});
  return (key,n=1)=>{
    const el=h('span','art',icon('book',21));
    paths.set(el,[key,n]);watch.observe(el);return el;
  };
}
async function exportDevice(book){
  const controller=new AbortController(),wait=loader('正在整理 '+book.pages+' 页…');
  sheet('导出 CBZ',wait);
  onSheetClose(()=>controller.abort());
  const file=await packBook(book,devicePage,controller.signal).catch(e=>{
    if(wait.isConnected)wait.replaceWith(text(e.message,'warning'));
  });
  if(!file||!wait.isConnected)return;
  const url=URL.createObjectURL(file);
  onSheetClose(()=>URL.revokeObjectURL(url));
  const files=[file];
  let share=false;
  try{share=!!navigator.canShare?.({files});}catch{}
  wait.replaceWith(stack(h('strong','',file.name),text(bytes(file.size)),
    share&&button('分享或存储到“文件”',()=>navigator.share({files,title:book.title}),'upload','primary'),
    h('a',{class:share?'outline':'primary',href:url,download:file.name},icon('queue',20),'下载 CBZ 文件'),
    text('在 iPhone 上可以存入“文件”中的 iCloud 云盘或“我的 iPhone”。实际位置由系统和浏览器决定。')));
}
function remove(book){
  confirmAction('移除此设备副本','移除「'+book.title+'」的本机数据、书签和阅读进度。电脑、原文件和已导出的副本都会保留。',
    '移除副本',async()=>{pending.delete(book.key);await removeDeviceBook(book.key);await refreshDeviceList?.();},true);
}
function importPrompt(files){
  const groups=fileGroups(files);
  if(!groups.length)throw new Error('没有找到图片或 CBZ、ZIP 文件。');
  const total=groups.reduce((n,g)=>n+g.files.reduce((s,f)=>s+f.size,0),0);
  const action=button('仅导入此设备',async()=>{
    const status=text('正在检查文件…','copy'),errors=h('div','stack tight');
    action.replaceWith(status);status.after(errors);
    let done=0;
    for(const group of groups){
      if(!status.isConnected)break;
      status.textContent='正在导入 '+(done+1)+' / '+groups.length+' · '+group.title;
      try{await importDevice(group);}
      catch(e){errors.append(text(group.title+' · '+e.message,'warning'));}
      done++;
    }
    if(!status.isConnected)return;
    status.textContent='完成 '+(done-errors.childElementCount)+' 本'+(errors.childElementCount?'，失败 '+errors.childElementCount+' 本':'');
    if(!errors.childElementCount){closeSheet();toast(status.textContent);}
    else errors.after(button('关闭',closeSheet,'','soft'));
    await refreshDeviceList?.();
  },'phone','primary');
  sheet('导入到此设备',stack(h('strong','',meta(groups.length+' 本',bytes(total))),
    text('每个压缩包或图片文件夹按一本导入。内容相同的本机导入会合并。文件留在此设备，不上传。','copy'),
    h('div','import-titles',groups.slice(0,24).map(group=>text(group.title)),groups.length>24&&text('…')),action));
}
async function scanFolder(handle){
  if(await handle.requestPermission({mode:'read'})!=='granted')throw new Error('需要读取所选文件夹的权限。');
  const status=loader('正在扫描所选文件夹…'),files=[];
  sheet('读取文件夹',status);
  async function scan(folder,path,depth){
    if(depth>32)throw new Error('目录层级过多，请选择子文件夹。');
    for await(const entry of folder.values()){
      if(!status.isConnected)return;
      if(entry.name.startsWith('.')||entry.name==='__MACOSX')continue;
      if(entry.kind==='directory')await scan(entry,path+entry.name+'/',depth+1);
      else if(isImage(entry.name)||isArchive(entry.name)){
        if(files.length>=20000)throw new Error('文件数量超过 20000，请选择子文件夹。');
        files.push({file:await entry.getFile(),path:path+entry.name});
      }
    }
  }
  try{
    await scan(handle,handle.name+'/',0);
    if(status.isConnected)importPrompt(files);
  }catch(e){if(status.isConnected)status.replaceWith(text(e.message,'warning'));}
}
async function chooseFiles(){
  const picker=directory=>{
    const el=h('input',{type:'file',hidden:true,multiple:true,webkitdirectory:directory,
      accept:directory?null:'.cbz,.zip,.jpg,.jpeg,.webp,.png,.gif,.avif','aria-label':directory?'本机文件夹':'本机文件'});
    el.addEventListener('change',()=>{if(el.files.length)run(el,()=>importPrompt(el.files));});
    return el;
  };
  const file=picker(false),folder=picker(true),supportsMount=typeof window.showDirectoryPicker==='function';
  const handle=supportsMount?await mountedFolder():null;
  const mount=async()=>{
    const handle=await window.showDirectoryPicker({mode:'read'});
    await setFolder(handle);
    await scanFolder(handle);
  };
  sheet('从文件导入',stack(file,folder,
    text('选择 CBZ、ZIP 或图片。iPhone 和 iPad 可从“文件”中的 iCloud 云盘或本机目录选取。','copy'),
    group(menuItem('选择文件','file',()=>file.click()),
      'webkitdirectory' in folder&&menuItem('选择文件夹','folder',()=>folder.click()),
      supportsMount&&menuItem(handle?'更换关联文件夹':'关联文件夹','pin',mount,'只读')),
    handle&&group(menuItem('重新扫描','refresh',()=>scanFolder(handle),handle.name),
      menuItem('取消关联','close',async()=>{await setFolder(null);closeSheet();toast('已取消关联，导入的副本仍然保留');})),
    text(supportsMount?'关联后可手动重新扫描。浏览器可能再次请求授权。':'此浏览器按次选择文件，导入后不会自动同步。')));
}

let refreshDeviceList=null;
export async function deviceLibrary(r,opts,signal){
  const list=h('div','stack device-list'),stats=text('正在统计…'),usage=text('');
  const pictures=localPictures(onExit),cards=new Map();
  const create=book=>{
    const cover=h('span','device-cover'),label=h('h3','',book.title),details=text(''),bar=progress(0,book.pages);
    const warning=text('','warning'),actions=h('div','device-actions');
    const root=h('article',{'data-device':book.key,class:'device-card panel'},
      row(cover,h('div','grow',label,details,bar),tool('移除本机副本','trash',()=>remove(book))),warning,actions);
    let state='';
    function update(b){
      const done=b.status==='ready',saving=running(b.key)&&!done;
      label.textContent=b.title;
      if(b.received&&!cover.childElementCount)cover.append(pictures(b.key));
      details.textContent=b.pages?meta(b.source,done?b.pages+' 页':b.received+' / '+b.pages+' 页',bytes(b.bytes),
        done&&b.updated&&when(b.updated/1000),done&&b.page&&'读到第 '+b.page+' 页'):
        saving?'正在获取下载清单…':'尚未获取下载清单';
      bar.max=Math.max(1,b.pages);bar.value=b.received;bar.hidden=done||!b.pages;
      warning.textContent=done||saving?'':b.error||(b.id?'传输中断，可继续下载。':'请重新选择同一文件继续导入。');
      const key=done?'ready':saving?'busy':'paused';
      if(state===key)return;
      state=key;root.dataset.status=state;
      if(done)actions.replaceChildren(button(b.page?'继续阅读':'离线阅读',()=>readLocal(b),'book','primary'),
        button('导出 CBZ',()=>exportDevice(b),'queue','outline'));
      else if(saving)actions.replaceChildren(button('暂停保存',()=>pauseDevice(b.key),'pause','soft'));
      else if(b.id)actions.replaceChildren(ui.deviceOnly?text('重新连接后可继续下载。'):
        button('继续下载',()=>begin(b.id,b.local?'local':'online',b.title),'start','soft'));
      else actions.replaceChildren(button('重新选择文件',chooseFiles,'folder','soft'));
    }
    return {root,update};
  };
  const space=()=>navigator.storage?.estimate?.().then(info=>{
    if(!signal.aborted&&info.quota)usage.textContent='此网站预计还可用 '+bytes(Math.max(0,info.quota-info.usage));
  }).catch(()=>{});
  let revision=0;
  const refresh=async()=>{
    const rev=++revision,books=await deviceBooks();
    if(signal.aborted||rev!==revision)return;
    for(const [key,item] of pending){
      if(item.epoch!==ui.epoch||books.some(b=>b.key===key)){pending.delete(key);continue;}
      books.unshift(item);
    }
    const ready=books.filter(b=>b.status==='ready').length;
    stats.textContent=meta('已保存 '+ready+' 本',books.length>ready&&'未完成 '+(books.length-ready)+' 本',bytes(books.reduce((s,b)=>s+b.bytes,0)));
    const keys=new Set(books.map(b=>b.key));
    for(const [key,card] of cards)if(!keys.has(key)){card.root.remove();cards.delete(key);}
    if(!books.length)list.replaceChildren(empty('还没有本机副本','从作品详情下载到此设备，或导入已有文件。',null,'phone'));
    else{
      list.querySelector('.empty')?.remove();
      for(const book of books){
        let card=cards.get(book.key);
        if(!card){
          card=create(book);cards.set(book.key,card);
          if(rev>1)list.prepend(card.root);else list.append(card.root);
        }
        card.update(book);
      }
    }
  };
  refreshDeviceList=refresh;
  listen(window,'focus',()=>run(null,refresh));
  listen(document,'visibilitychange',()=>{if(!document.hidden)run(null,refresh);});
  let timer;
  listen(window,'devicechange',()=>{
    timer??=setTimeout(()=>{timer=null;run(null,refresh);},90);
  });
  onExit(()=>{clearTimeout(timer);refreshDeviceList=null;});
  await refresh();still(signal);space();
  const offline=text('正在检查离线启动支持…','hint');
  async function offlineStatus(){
    if(!window.isSecureContext||!('serviceWorker' in navigator)){
      offline.textContent='局域网网页关闭后，需要连接电脑才能重新打开。要随时离线阅读，可将作品导出为 CBZ 到手机“文件”。';
      return;
    }
    let cached=false;
    try{
      const build=document.querySelector('meta[name="nhshelf-web"]').content;
      cached=!!(navigator.serviceWorker.controller&&await caches.match('/',{cacheName:'nhshelf-ui-'+build}));
    }catch{}
    if(!signal.aborted)offline.textContent=cached?'已缓存阅读界面。断网后重新打开，选择「打开此设备书库」。':
      '离线启动还未就绪。请保持联网，待阅读界面缓存完成。';
  }
  if(navigator.serviceWorker)listen(navigator.serviceWorker,'controllerchange',offlineStatus);
  offlineStatus();
  return h('section','stack narrow',!ui.deviceOnly&&destination(),
    title('本机副本',button('导入文件',chooseFiles,'folder','soft')),
    stats,list,usage,offline,text('本机书库仅属于当前网址和浏览器。清除网站数据、切换网址或浏览器可能使你无法再访问这些副本。请将重要作品导出到“文件”。'));
}
