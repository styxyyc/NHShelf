// Thumbnails may be re-used briefly within a paired session. Never put a
// private response in persistent storage or let a late request fill the
// cache of the next session. Reader originals use their own small window.
const cache=new Map(),budget=7*1024*1024;
let bytes=0,version=0,current;
function remove(src){
  const item=cache.get(src);
  if(item){bytes-=item.blob.size;cache.delete(src);}
}
export function clearPictures(){version++;cache.clear();bytes=0;}
function remember(src,blob){
  if(blob.size>512*1024)return;
  remove(src);
  while(cache.size>=160||bytes+blob.size>budget)remove(cache.keys().next().value);
  cache.set(src,{blob,until:performance.now()+55000});bytes+=blob.size;
}
function remembered(src){
  const saved=cache.get(src);
  if(!saved)return;
  if(performance.now()>saved.until){remove(src);return;}
  cache.delete(src);cache.set(src,saved);return saved.blob;
}
function group(signal,unauthorized){
  const waiting=new Map(),pending=new Map(),paths=new WeakMap(),urls=new Set();
  const observer=new IntersectionObserver(entries=>{
    for(const entry of entries){
      const el=entry.target;
      if(entry.isIntersecting)waiting.set(el,paths.get(el));
      else waiting.delete(el);
    }
    drain();
  },{rootMargin:'180px 0px',scrollMargin:'180px 0px'});
  function reconnect(){
    if(signal.aborted)return;
    for(const el of document.querySelectorAll('.art img.broken')){
      if(!paths.has(el))continue;
      el.classList.remove('broken');
      el.parentElement?.classList.remove('missing');
      observer.observe(el);
    }
  }
  window.addEventListener('online',reconnect);
  signal.addEventListener('abort',()=>{
    window.removeEventListener('online',reconnect);
    observer.disconnect();waiting.clear();
    for(const record of pending.values())record.guard.abort();
    for(const url of urls)URL.revokeObjectURL(url);
    urls.clear();
  },{once:true});
  function load(el,blob){
    observer.unobserve(el);
    if(signal.aborted)return;
    const url=URL.createObjectURL(blob);urls.add(url);
    const free=()=>{if(urls.delete(url))URL.revokeObjectURL(url);};
    el.addEventListener('load',free,{once:true});el.addEventListener('error',free,{once:true});el.src=url;
  }
  async function fetchPreview(src,record){
    const stamp=version,guard=record.guard;
    const timer=setTimeout(()=>guard.abort(),18000);
    try{
      const response=await fetch(src,{credentials:'same-origin',cache:'no-store',signal:guard.signal,
        priority:record.eager?'high':'low'});
      if(response.status===401&&!signal.aborted){unauthorized();return;}
      if(!response.ok||!response.headers.get('Content-Type')?.startsWith('image/'))throw new Error();
      const blob=await response.blob();
      if(signal.aborted)return;
      if(version===stamp)remember(src,blob);
      for(const el of record.list)load(el,blob);
    }catch{
      if(!signal.aborted)for(const el of record.list)el.dispatchEvent(new Event('error'));
    }finally{clearTimeout(timer);pending.delete(src);drain();}
  }
  function deliver(el,src,eager){
    const saved=remembered(src);
    if(saved){load(el,saved);return true;}
    if(pending.has(src)){pending.get(src).list.add(el);observer.unobserve(el);return true;}
    // Leave two or more HTTP/1 connections for gestures and reader pages.
    if(pending.size>=3&&!eager)return false;
    observer.unobserve(el);
    const record={guard:new AbortController(),list:new Set([el]),eager};pending.set(src,record);
    fetchPreview(src,record);return true;
  }
  function drain(){
    if(signal.aborted)return;
    for(const [el,src] of waiting){
      if(!el.isConnected||deliver(el,src,false))waiting.delete(el);
    }
  }
  return {signal,watch(el,src,lazy){
    paths.set(el,src);
    if(!lazy){deliver(el,src,true);return;}
    observer.observe(el);
  }};
}
export function picture(el,src,lazy,signal,unauthorized){
  if(!signal||!('IntersectionObserver' in window)||!/^\/media\/\d+\/(cover|poster|thumb|mini)\//.test(src)){
    el.loading=lazy?'lazy':'eager';el.src=src;return;
  }
  if(signal.aborted)return;
  if(current?.signal!==signal)current=group(signal,unauthorized);
  current.watch(el,src,lazy);
}
