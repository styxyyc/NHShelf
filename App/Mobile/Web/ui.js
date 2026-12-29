// Tiny DOM helpers. Titles, tags, filenames and comments are text nodes only.
import {picture,clearPictures} from './pictures.js';
const paths = {
  home:'M3 10 12 3l9 7v10a1 1 0 0 1-1 1h-5v-7H9v7H4a1 1 0 0 1-1-1Z',
  discover:'M3 12a9 9 0 1 0 18 0 9 9 0 1 0-18 0M16.4 7.6l-2.6 6.2-6.2 2.6 2.6-6.2Z',
  sparkle:'m9 3 1.4 5.1a3.5 3.5 0 0 0 2.5 2.5L18 12l-5.1 1.4a3.5 3.5 0 0 0-2.5 2.5L9 21l-1.4-5.1a3.5 3.5 0 0 0-2.5-2.5L1 12l4.1-1.4a3.5 3.5 0 0 0 2.5-2.5ZM19 2v6m-3-3h6m-3 12v4m-2-2h4',
  shelf:'M3 4h4v16H3zm7 0h4v16h-4zm6 1 3-1 3 15-3 .7z',
  book:'M12 6q-4-3-10-1v15q5-2 10 1 5-3 10-1V5q-5-2-10 1v15',
  queue:'M12 3v12m-5-5 5 5 5-5M3 15v4a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-4',
  upload:'M12 15V3m-5 5 5-5 5 5M3 15v4a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2v-4',
  user:'M7.8 7.5a4.2 4.2 0 1 1 8.4 0 4.2 4.2 0 1 1-8.4 0M4 21c0-4.2 3-6.2 8-6.2s8 2 8 6.2',
  heart:'M20.6 5.4C18.3 3 14 3.6 12 6.5 10 3.6 5.7 3 3.4 5.4 1 8 1.8 12 5 15l7 6 7-6c3.2-3 4-7 1.6-9.6Z',
  history:'M3.3 9A9 9 0 1 1 4 16M3 4v6h6m3-3v6l3 2',
  later:'M3 12a9 9 0 1 0 18 0 9 9 0 1 0-18 0m9-5v5l3 2',
  bookmark:'M6 3h12a1 1 0 0 1 1 1v17l-7-4-7 4V4a1 1 0 0 1 1-1Z',
  layers:'m12 3 10 5-10 5L2 8Zm-10 9 10 5 10-5M2 16l10 5 10-5',
  grid:'M3 3h7v7H3zm11 0h7v7h-7zM3 14h7v7H3zm11 0h7v7h-7Z',
  list:'M4 5h1m4 0h11M4 12h1m4 0h11M4 19h1m4 0h11',
  select:'M21 11v1a9 9 0 1 1-5-8M8 11.5l3.5 3.5L21 5',
  check:'m4.5 12.5 5 5 10-11',
  search:'M3.5 10.5a7 7 0 1 0 14 0 7 7 0 1 0-14 0M16 16l5 5',
  settings:'m9.3 3 .6-1h4.2L15 5l3 .3 2.2 3.8-1.6 2.9 1.6 2.9-2.2 3.8-3 .3-.9 3H9.9L9 19l-3-.3-2.2-3.8L5.4 12 3.8 9.1 6 5.3 9 5ZM8.5 12a3.5 3.5 0 1 0 7 0 3.5 3.5 0 0 0-7 0',
  refresh:'M20 9a8.5 8.5 0 1 0 0 6m0-11v5h-5',
  filter:'M3 7h4m4 0h10M3 17h10m4 0h4M7 7a2 2 0 1 0 4 0 2 2 0 0 0-4 0m6 10a2 2 0 1 0 4 0 2 2 0 0 0-4 0',
  sort:'M8 4h13M8 10h10m-10 6h6M3 4v16m-2-3 2 3 2-3',
  shuffle:'M3 6h3c5 0 7 12 12 12h3m-3-3 3 3-3 3M3 18h3q2 0 4-3m4-6q2-3 4-3h3m-3-3 3 3-3 3',
  more:'M4.5 12h.01M12 12h.01m7.49 0h.01',
  plus:'M5 12h14M12 5v14',minus:'M5 12h14',close:'M6 6l12 12M6 18 18 6',
  left:'m14.5 5-7 7 7 7',right:'m9.5 5 7 7-7 7',down:'m6 9 6 6 6-6',up:'m6 15 6-6 6 6',
  back:'M20 12H4m7-7-7 7 7 7',next:'M4 12h16m-7-7 7 7-7 7',
  arrow:'M6 18 18 6H7m11 0v11',top:'m6 13 6-6 6 6M12 7v14M5 3h14',
  phone:'M7 2h10q2 0 2 2v16q0 2-2 2H7q-2 0-2-2V4q0-2 2-2zm4 16h2',
  desktop:'M4 4h16q2 0 2 2v9q0 2-2 2H4q-2 0-2-2V6q0-2 2-2zm8 13v4m-4 0h8',
  wifi:'M2 8Q12 0 22 8M5.5 12Q12 6.5 18.5 12M9 16q3-3 6 0m-3 4h.01',
  offline:'M2 8q1-1 3-2m4-1q7-2 13 3M5.5 12Q8 10 10 10m4 0q3 1 4.5 2M9 16q2-2 5-1m-2 5h.01M3 3l18 18',
  chat:'M5 4h14a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2h-9l-6 4v-4a2 2 0 0 1-1-2V6a2 2 0 0 1 2-2zm2 5h10M7 13h7',
  folder:'M3 19V5a1 1 0 0 1 1-1h5l3 3h8a1 1 0 0 1 1 1v11a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1Z',
  pause:'M8 5v14m8-14v14',start:'M7 4v16l13-8Z',
  edit:'M4 16 17 3l4 4L8 20l-5 1Zm11-11 4 4M13 21h8',
  trash:'M4 6h16M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7',
  copy:'M9 8h10q2 0 2 2v9q0 2-2 2H9q-2 0-2-2v-9q0-2 2-2ZM3 16V5q0-2 2-2h10',
  activity:'M2 12h5l3-8 4 16 3-8h5',
  pin:'m4 13 4-1 6-6 1-4 7 7-4 1-6 6-1 4Zm4 3-5 5',
  strip:'M5 2h14v8H5zm0 12h14v8H5Z',single:'M5 3h14v18H5Z',spread:'M2 4h20v16H2zm10 0v16',
  full:'M3 9V3h6m6 0h6v6m0 6v6h-6M9 21H3v-6',
  exit:'M9 3H5q-2 0-2 2v14q0 2 2 2h4m0-9h12m-5-5 5 5-5 5',
  sun:'M7 12a5 5 0 1 0 10 0 5 5 0 1 0-10 0m5-10v2m0 16v2M2 12h2m16 0h2M5 5l1 1m12 12 1 1M5 19l1-1M18 6l1-1',
  moon:'M20.5 14A9 9 0 0 1 10 3.5 9 9 0 1 0 20.5 14Z',
  tag:'M3 3h9l9 9-9 9-9-9Zm5 5h.01',
  fire:'M12 2c2 6-5 7-3 11-2-1-3-3-3-4-5 9 3 15 9 12 7-3 6-11 1-15q1 4-2 5C16 7 14 4 12 2Z',
  info:'M3 12a9 9 0 1 0 18 0 9 9 0 1 0-18 0m9 4v-5m0-4v.1',
  eye:'M2 12q10-16 20 0-10 16-20 0Zm7 0a3 3 0 1 0 6 0 3 3 0 1 0-6 0',
  hide:'M3 3l18 18M5 8q-2 2-3 4 5 8 13 7m-5-14q7-1 12 7-1 2-3 4M9 10q-1 5 5 5',
  file:'M5 2h9l5 5v15H5Zm9 0v6h5M9 12h6m-6 4h4',
  sliders:'M5 3v4m0 4v10M12 3v10m0 4v4M19 3v4m0 4v10M3 7h4v4H3zm7 6h4v4h-4zm7-6h4v4h-4Z'
};
export const $ = (selector,root=document)=>root.querySelector(selector);
export const $$ = (selector,root=document)=>[...root.querySelectorAll(selector)];
export const app = $('#app'), drawer = $('#drawer');
export function h(tag,attrs,...children) {
  const node=document.createElement(tag);
  if(typeof attrs==='string')node.className=attrs;
  else if(attrs)for(const [k,v] of Object.entries(attrs)){
    if(v==null||v===false)continue;
    if(k.startsWith('on'))node.addEventListener(k.slice(2),v);
    else if(k==='style')Object.assign(node.style,v);
    else if(k==='class')node.className=v;
    else if(k==='checked'||k==='disabled'||k==='selected')node[k]=!!v;
    else node.setAttribute(k,v===true?'':String(v));
  }
  node.append(...children.flat(Infinity).filter(c=>c!=null&&c!==false&&c!==true));
  return node;
}
export function icon(name,size=21,fill=false) {
  const ns='http://www.w3.org/2000/svg', svg=document.createElementNS(ns,'svg');
  const path=document.createElementNS(ns,'path');
  svg.setAttribute('width',size);svg.setAttribute('height',size);
  svg.setAttribute('viewBox','0 0 24 24');svg.setAttribute('aria-hidden','true');
  svg.setAttribute('fill',fill?'currentColor':'none');
  path.setAttribute('d',paths[name]||paths.info);
  path.setAttribute('stroke','currentColor');path.setAttribute('stroke-linejoin','round');
  path.setAttribute('stroke-linecap','round');path.setAttribute('stroke-width',name==='more'?3.6:1.85);
  svg.append(path);return svg;
}
export function button(label,action,glyph='',cls='',opts={}) {
  const node=h('button',{type:'button',class:cls,'aria-label':label,...opts},
    glyph&&icon(glyph,opts['data-size']||20),label&&h('span','',label));
  if(action)node.addEventListener('click',e=>run(node,()=>action(e,node)));
  return node;
}
export function tool(label,glyph,action,cls='',size=22,fill=false) {
  const node=button('',action,'','tool '+cls,{'aria-label':label,title:label});
  node.replaceChildren(icon(glyph,size,fill));return node;
}
export const row=(...children)=>h('div','row',children);
export const stack=(...children)=>h('div','stack',children);
export const text=(value,cls='muted')=>h('p',cls,value);
export const line=(...children)=>h('div','line',children);
export const group=(...children)=>h('div','group',children);
export const wrap=(...children)=>h('div','wrap',children);
export const field=(label,control)=>control.matches('input,select,textarea')
  ?h('label','field',h('span','',label),control)
  :h('div',{class:'field',role:'group','aria-label':label},h('span','',label),control);
export const input=(label,value='',attrs={})=>h('input',{'aria-label':label,placeholder:label,value,autocomplete:'off',...attrs});
export function select(label,options,current,change) {
  const el=h('select',{'aria-label':label},options.map((p,i)=>{
    let [key,name]=Array.isArray(p)?p:[i,p];
    return h('option',{value:key,selected:String(current)===String(key)},name);
  }));
  if(change)el.addEventListener('change',()=>run(el,()=>change(el.value)));
  return el;
}
export function check(label,checked,action,hint='') {
  const box=h('input',{type:'checkbox',role:'switch','aria-label':label,checked});
  if(action)box.addEventListener('change',async()=>{
    box.disabled=true;
    try{await action(box.checked);}
    catch(e){box.checked=!box.checked;failure(e);}
    finally{box.disabled=false;}
  });
  return h('label','switch',h('div','grow',h('strong','',label),hint&&text(hint)),box);
}
export function menuItem(label,glyph,action,extra='',cls='') {
  const node=button('',action,'','menu-item '+cls,{'aria-label':label});
  node.replaceChildren(icon(glyph,21),h('span','grow',label),h('small','',extra),icon('right',17));
  return node;
}
export function title(label,extra,cls='') {
  return h('div','heading '+cls,h('h2','',label),extra);
}
export const loader=(message='正在加载…')=>h('div',{class:'loading',role:'status'},h('i','spinner'),message);
export function empty(message,note='',action=null,glyph='book') {
  return h('section','empty',icon(glyph,38),h('h3','',message),note&&text(note),action);
}
export const fmt=n=>Number(n||0).toLocaleString('zh-CN');
export const when=v=>!v||String(v).startsWith('0001')?'尚未检查':
  new Date(typeof v==='number'?v*1000:v).toLocaleString('zh-CN',{month:'short',day:'numeric',hour:'2-digit',minute:'2-digit'});
export const bytes=n=>n<0?'未知':n>=1073741824?(n/1073741824).toFixed(2)+' GB':(n/1048576).toFixed(1)+' MB';
export const meta=(...parts)=>parts.flat().filter(Boolean).join(' · ');
export const safePage=(n,max)=>Math.min(Math.max(1,Math.floor(+n||1)),Math.max(1,max||1));
export function loadPref(name,fallback) {
  try{return JSON.parse(localStorage.getItem('nhs.'+name)??'null')??fallback;}catch{return fallback;}
}
export function savePref(name,value) {
  try{localStorage.setItem('nhs.'+name,JSON.stringify(value));}catch{}
}
export const ui={state:{},route:{view:'latest'},signal:null,items:new Map(),disposers:[],page:null,epoch:0,revision:0};
ui.clearPictures=clearPictures;
// Keep public listings in RAM for a short trip to a detail page and back.
// Never cache an API response in HTTP, Cache Storage or local storage.
const listings=new Map();
let generation=0;
ui.invalidateLists=(id,changes)=>{
  generation++;
  if(!id){listings.clear();return;}
  for(const {data} of listings.values()){
    const book=data.items.find(item=>item.id===id);
    if(!book)continue;
    if(changes.on!=null)book.favorite=changes.on;
    if(changes.likes!=null)book.likes=changes.likes;
    if(changes.page!=null)book.page=changes.page;
  }
};
export async function onlinePage(args,signal,back){
  const key=JSON.stringify([args.view,args.id,args.query,args.order,args.page]);
  const saved=listings.get(key),prior=generation;
  if(!args.refresh&&saved&&performance.now()-saved.time<(back?75000:14000)){
    listings.delete(key);listings.set(key,saved);
    return saved.data;
  }
  const data=await read('list',args,signal);
  still(signal);
  if(prior===generation&&!data.notice){
    listings.set(key,{data,time:performance.now()});
    while(listings.size>20)listings.delete(listings.keys().next().value);
  }
  return data;
}
export function preservePosition(change){
  const page=ui.page;
  if(!page?.scrollTop){change();return;}
  const top=page.getBoundingClientRect().top;
  const visible=$$('[data-book]',page).find(el=>el.getBoundingClientRect().bottom>top);
  const before=visible?.getBoundingClientRect().top,y=page.scrollTop;
  change();
  const anchor=visible&&$('[data-book="'+visible.dataset.book+'"]',page);
  page.scrollTop=y+(anchor?anchor.getBoundingClientRect().top-before:0);
}
export const go=(view,args={},replace=false)=>ui.navigate({view,...args},replace);
export const reload=(fresh=false)=>ui.navigate(ui.route,true,{refresh:fresh,stay:true});
export const onExit=fn=>ui.disposers.push(fn);
export function later(fn,ms){
  const signal=ui.signal;
  const cancel=()=>clearTimeout(timer);
  const timer=setTimeout(()=>{
    signal.removeEventListener('abort',cancel);
    if(!signal.aborted)Promise.resolve().then(fn).catch(failure);
  },ms);
  signal.addEventListener('abort',cancel,{once:true});
}
export function storeItems(items){
  for(const item of items)if(item)ui.items.set(item.id,item);
  if(ui.items.size>1200)for(const key of [...ui.items.keys()].slice(0,300))ui.items.delete(key);
  return items;
}
export async function run(node,action) {
  if(node?.dataset.running)return;
  if(node)node.dataset.running='1';
  try{return await action();}
  catch(e){failure(e);}
  finally{if(node)delete node.dataset.running;}
}
let timer;
document.addEventListener('pointerdown',()=>$('#notice')?.classList.remove('visible'),{passive:true});
export function toast(message){
  if(!message)return;
  const el=$('#notice');
  (drawer.open?drawer:document.body).append(el);
  clearTimeout(timer);el.textContent=message;el.classList.add('visible');
  timer=setTimeout(()=>el.classList.remove('visible'),3000);
}
export function failure(e){
  if(e.name!=='AbortError'&&e.status!==401)toast(e.message||'操作未完成，请重试。');
}
export async function request(path,body,signal,options={}){
  const epoch=ui.epoch,stamp=ui.revision;
  let response;
  try{
    response=await fetch(path,{
      method:'POST',credentials:'same-origin',cache:'no-store',signal,
      headers:{'Content-Type':'application/json','X-NHShelf':'mobile',...options.headers},
      body:options.file||JSON.stringify(body),keepalive:!!options.keepalive
    });
  }catch(e){
    if(signal?.aborted||e.name==='AbortError')throw new DOMException('已取消','AbortError');
    throw new Error('无法连接主机，请检查 Wi-Fi 和 Windows 的「手机访问」是否已开启。');
  }
  const build=response.headers.get('X-NHShelf-Web');
  if(build&&build!==$('meta[name="nhshelf-web"]')?.content)ui.onUpgrade?.(build);
  const data=await response.json().catch(()=>({error:'电脑端暂时没有响应，请稍后再试。'}));
  if(epoch!==ui.epoch)throw new DOMException('会话已更换','AbortError');
  if(!response.ok||data.error){
    if(response.status===401&&path!=='/api/pair'&&!signal?.aborted)ui.lock?.(data.pair);
    throw Object.assign(new Error(data.error||'操作未完成。'),{status:response.status,pair:data.pair});
  }
  ui.reconcileHearts?.(data,stamp);
  if(body?.op==='setting'||options.file)clearPictures();
  if(body?.op==='progress'&&!data.conflict)ui.invalidateLists(body.id,{page:body.page});
  if(options.file||['selection','transfer','later','enqueue','follow','settings','sync','clear','group','setting','forget'].includes(body?.op))
    ui.invalidateLists();
  return data;
}
export const api=(op,args={},signal=undefined,opts={})=>request('/api/action',{op,...args},signal,opts);
export async function read(op,args={},signal=ui.signal){
  const timeout={state:6000,list:19000,detail:22000,read:22000,comments:15000,tags:15000,labels:24000,
    preview:16000,explore:24000,deviceBook:30000,shared:16000}[op];
  if(!timeout)return api(op,args,signal);
  still(signal);
  const guard=new AbortController(),cancel=()=>guard.abort();
  signal?.addEventListener('abort',cancel,{once:true});
  const timer=setTimeout(cancel,timeout);
  try{return await api(op,args,guard.signal);}
  catch(e){
    if(guard.signal.aborted&&!signal?.aborted)throw new Error('等待时间过长，请检查主机连接后重试。');
    throw e;
  }finally{clearTimeout(timer);signal?.removeEventListener('abort',cancel);}
}
export const still=signal=>{if(signal?.aborted)throw new DOMException('已取消','AbortError');};
export async function syncState(signal=ui.signal,initial=null){
  if(ui.deviceOnly)return ui.state;
  if(ui.writing)await Promise.race([ui.writing,new Promise(resolve=>setTimeout(resolve,700))]);
  still(signal);
  const data=initial||await read('state',{},signal);
  still(signal);
  if(['offline','connected','network','demo'].some(key=>data[key]!==ui.state[key])){
    ui.invalidateLists();clearPictures();
  }
  ui.state=data;storeItems(data.resume);
  ui.refreshChrome?.();
  return data;
}
const cleanup=[];
export const onSheetClose=fn=>cleanup.push(fn);
export function closeSheet(){
  for(const fn of cleanup.splice(0))try{fn();}catch{}
  if(drawer.querySelector('#notice'))document.body.append($('#notice'));
  if(drawer.open)drawer.close();
  drawer.replaceChildren();document.documentElement.classList.remove('with-sheet');
}
function keyboardInset(){
  const v=window.visualViewport;
  if(!v)return;
  const editing=document.activeElement?.matches('input,textarea,[contenteditable=true]');
  const keyboard=editing&&v.scale<=1.01&&innerHeight-v.height>110;
  const height=document.body.getBoundingClientRect().height;
  drawer.style.setProperty('--keyboard',keyboard?Math.max(0,height-v.height-v.offsetTop)+'px':'0px');
  if(keyboard)drawer.style.setProperty('--available',v.height+'px');
  else drawer.style.removeProperty('--available');
  if(keyboard&&drawer.open&&document.activeElement?.matches('input,textarea'))
    document.activeElement.scrollIntoView({block:'nearest'});
}
window.visualViewport?.addEventListener('resize',keyboardInset);
window.visualViewport?.addEventListener('scroll',keyboardInset);
window.addEventListener('pageshow',keyboardInset);
document.addEventListener('focusout',()=>requestAnimationFrame(()=>{
  keyboardInset();
  if(!document.activeElement?.matches('input,textarea,[contenteditable=true]')&&
    (window.scrollY||window.scrollX)&&(app.classList.contains('frame')||document.documentElement.classList.contains('reading'))&&
    (window.visualViewport?.scale||1)===1)window.scrollTo(0,0);
}));
drawer.addEventListener('cancel',e=>{e.preventDefault();closeSheet();});
drawer.addEventListener('click',e=>{
  if(e.target===drawer){
    const r=drawer.getBoundingClientRect();
    if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)closeSheet();
  }
});
export function sheet(heading,content,cls=''){
  if(drawer.open)closeSheet();
  drawer.className=cls;
  const body=h('div','sheet-body',content);
  drawer.replaceChildren(h('div','sheet-heading',h('h2',{id:'drawer-heading'},heading),tool('关闭','close',closeSheet)),body);
  document.documentElement.classList.add('with-sheet');
  drawer.showModal();
  body.scrollTop=0;
  return body;
}
export function confirmAction(heading,message,yes,action,danger=false){
  const accept=button(yes,async()=>{
    accept.disabled=true;
    try{await action();if(drawer.contains(accept))closeSheet();}
    catch(e){accept.disabled=false;throw e;}
  },'',danger?'danger solid':'primary');
  sheet(heading,stack(text(message,'copy'),h('div','equal',button('取消',closeSheet,'','soft'),accept)),'confirm');
}
export async function copy(value){
  try{
    if(navigator.clipboard?.writeText){await navigator.clipboard.writeText(value);toast('已复制');return;}
  }catch{}
  const el=h('textarea',{'aria-label':'复制内容',readonly:true,rows:4},value);
  sheet('复制内容',el);el.select();el.setSelectionRange(0,value.length);
  try{if(document.execCommand('copy')){closeSheet();toast('已复制');}}catch{}
}
export function segmented(options,current,change,cls=''){
  return h('div','segments '+cls,options.map(([key,label,glyph])=>button(label,()=>change(key),glyph||'',
    current===key?'active':'',{'aria-pressed':String(current===key)})));
}
export function pager(page,pages,move){
  if(!(pages>1))return null;
  const field=input('跳到页码',page,{type:'number',inputmode:'numeric',min:1,max:pages});
  const change=()=>move(safePage(field.value,pages));
  const prev=tool('上一页','left',()=>move(page-1));
  const next=tool('下一页','right',()=>move(page+1));
  prev.disabled=page<=1;next.disabled=page>=pages;
  return h('form',{class:'pager',onsubmit:e=>{e.preventDefault();change();}},prev,
    field,h('small','',`/ ${pages}`),next);
}
export function loadPicture(src,desc='',cls='',lazy=true){
  const el=h('img',{alt:desc,class:cls,decoding:'async',draggable:'false'});
  el.addEventListener('load',()=>el.classList.add('ready'),{once:true});
  el.addEventListener('error',()=>{
    el.classList.add('broken');
    const parent=el.parentElement;
    if(parent?.classList.contains('art'))parent.classList.add('missing');
  });
  picture(el,src,lazy,ui.signal,()=>ui.lock?.());
  return el;
}
export const media=(id,kind='cover',page=1)=>`/media/${id}/${kind}/${page}`;
export function art(item,cls='',kind='cover',lazy=true){
  const el=h('span','art '+cls,icon('book',26));
  if(item?.cover||kind!=='cover')el.append(loadPicture(media(item.id,kind),item.title,'',lazy));
  else el.classList.add('missing');
  return el;
}
export function progress(value,max){
  const bar=h('progress',{max:Math.max(1,max),value:Math.max(0,Math.min(value,max))});
  bar.setAttribute('aria-label','进度');
  return bar;
}
export function searchForm(label, initial, submit, attrs={}){
  const box=input(label,initial||'',{type:'search',enterkeyhint:'search',autocapitalize:'off',spellcheck:'false',maxlength:512,...attrs});
  const action=tool('提交搜索','next',null,'submit',20);
  action.type='submit';
  return h('form',{class:'search-form',role:'search',onsubmit:e=>{
    e.preventDefault();box.blur();run(action,()=>submit(box.value.trim()));
  }},icon('search',20),box,action);
}
export function tabs(options,active,change){
  return h('nav','tab-row',options.map(([key,label])=>button(label,()=>change(key),'',active===key?'active':'',{'aria-current':active===key?'page':null})));
}
export function morePage(data,route=ui.route){
  return pager(data.page||route.page||1,data.pages,p=>go(route.view,{...route,page:p},true));
}
export function listen(target,event,fn,options){
  target.addEventListener(event,fn,options);
  onExit(()=>target.removeEventListener(event,fn,options));
}
export function brand(){
  const mark=document.documentElement.dataset.theme==='dark'?'/mark-dark.png':'/mark-light.png';
  return h('div','brand',h('img',{class:'brand-icon',src:mark,alt:'',width:33,height:33}),h('b','','NHShelf'));
}
