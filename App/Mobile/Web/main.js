import {app,ui,$,$$,h,icon,tool,row,stack,button,brand,text,loader,go,reload,read,request,run,
  sheet,closeSheet,drawer,empty,loadPref,savePref,input,check,select,searchForm,syncState,still,failure,listen,preservePosition} from './ui.js';
import {browse,search} from './browse.js';
import {resume,resumeKey} from './books.js';
import {library} from './shelf.js';
import {tracking} from './track.js';
import {profile} from './settings.js';
import {reader} from './reader.js';
import {attachGestures} from './touch.js';
import {deviceLibrary} from './device.js';
import {pauseRemote} from './device-store.js';
export {api,ui} from './ui.js';

// iOS also exposes navigator.standalone on older installed web apps.
if(navigator.standalone===true)document.documentElement.classList.add('home-screen');

const sections=[
  ['latest','发现','discover'],['explore','探索','sparkle'],['favorites','书架','shelf'],
  ['queue','下载','queue','queue'],['mine','我的','user','unread']
];
const names={
  latest:'最新上架',hot:'今日热门',tags:'分类',lookup:'搜索',search:'搜索结果',tag:'标签',related:'相关推荐',
  detail:'作品详情',comments:'评论',read:'阅读',explore:'探索',taste:'推荐偏好',exploreHistory:'探索记录',
  favorites:'书架',official:'官网收藏',archive:'本地书库',later:'稍后阅读',history:'阅读历史',visits:'浏览记录',grouped:'我的分组',
  queue:'下载队列',device:'此设备书库',downloadLog:'下载记录',selected:'已选作品',naming:'下载命名',diagnostics:'下载诊断',
  mine:'我的',following:'关注更新',completion:'系列补全',series:'系列详情',bookmarks:'书签',settings:'设置'
};
const libraries=['favorites','archive','later','history','visits','selected','official','grouped'];
const downloads=['queue','downloadLog','naming','diagnostics','device'];
const discoveries=['latest','hot','tags'];
const profiles=['mine','bookmarks','settings','following','completion','series'];
const roots=['latest','hot','tags','explore','favorites','queue','mine'];
const theme=matchMedia('(prefers-color-scheme: dark)');
ui.applyTheme=()=>{
  const pref=loadPref('theme','auto');
  const dark=pref==='auto'?theme.matches:pref==='dark';
  document.documentElement.dataset.theme=dark?'dark':'light';
  const mark=dark?'/mark-dark.png':'/mark-light.png';
  for(const image of document.querySelectorAll('img.brand-icon')){
    if(image.getAttribute('src')!==mark)image.src=mark;
  }
  for(const link of document.querySelectorAll('link[rel="icon"],link[rel="apple-touch-icon"]')){
    if(link.getAttribute('href')!==mark)link.href=mark;
  }
  $('meta[name="theme-color"]').content=ui.route.view==='read'?'#121215':dark?'#18191d':'#fcfbfa';
};
theme.addEventListener('change',ui.applyTheme);
history.scrollRestoration='manual';
let controller, session=false, current, pulse, locking=false;
const routes=new Map();
let cursor=0,locatorTimer=0,lastLocatorWrite=-Infinity;
function dispose(){
  clearTimeout(locatorTimer);locatorTimer=0;
  controller?.abort();
  for(const fn of ui.disposers.splice(0)){try{fn();}catch(e){console.warn(e);}}
  closeSheet();
  controller=new AbortController();ui.signal=controller.signal;
  document.documentElement.classList.remove('reading');
}
function openDeviceLibrary(){
  if(session)return;
  session=true;ui.deviceOnly=true;ui.state={counts:{},preload:true};ui.epoch++;
  return go('device',{},true);
}
function lock(message='',invitation='',options=null){
  if(locking)return;
  locking=true;session=false;ui.epoch++;ui.resetHearts?.();ui.invalidateLists();ui.clearPictures();pauseRemote();ui.deviceOnly=false;
  clearInterval(pulse);dispose();routes.clear();current=null;ui.items.clear();ui.state={};ui.route={view:'latest'};
  document.title='连接书架 · NHShelf';history.replaceState(null,'','/');
  app.classList.remove('frame','device-only');ui.applyTheme();scrollTo(0,0);
  const pin=input('六位配对码','',{class:'pin',inputmode:'numeric',pattern:'[0-9]{6}',required:true,
    autocomplete:'one-time-code',enterkeyhint:'go',placeholder:'000000',maxlength:12});
  const instruction='输入 Windows「手机访问」中显示的六位配对码。';
  const intro=text(invitation?'已扫描电脑上的一次性配对码。请核对来自自己的电脑，再点连接。':instruction,'intro');
  pin.addEventListener('input',()=>pin.value=pin.value.replace(/\D/g,'').slice(0,6));
  if(invitation)pin.disabled=pin.hidden=true;
  const note=h('div',{class:'warning',role:'alert'},message);
  const periods=[[1,'1 天'],[7,'7 天'],[30,'30 天'],[90,'90 天'],[180,'180 天'],[365,'1 年'],[0,'永久信任']];
  const duration=select('信任时长',periods,30);
  const expiration=h('label',{class:'trust-period',hidden:true},h('span','','信任时长'),duration);
  const trust=check('信任此设备',false,on=>{expiration.hidden=!on;describeTrust();},
    '仅在自己的设备和可信 Wi-Fi 开启。局域网连接未加密。');
  function describeTrust(){
    trust.querySelector('p').textContent=!expiration.hidden&&duration.value==='0'?
      '在这台电脑上持续有效，可随时撤销。HTTP 未加密，地址变化时需重新配对。':
      '仅在自己的设备和可信 Wi-Fi 开启。局域网连接未加密。';
  }
  duration.addEventListener('change',describeTrust);
  trust.hidden=true;
  {
    const signal=ui.signal;
    const apply=data=>{
      if(signal.aborted)return;
      for(const option of duration.options)option.disabled=!(data.periods||[30]).includes(Number(option.value));
      trust.hidden=data.days!==30;
    };
    if(options)apply(options);
    else fetch('/api/pair-options',{cache:'no-store',credentials:'same-origin',signal})
      .then(r=>r.ok?r.json():{}).then(apply).catch(()=>{});
  }
  const submit=button('连接书架',null,'','primary wide',{type:'submit'});
  const form=h('form',{class:'pair-form',onsubmit:async e=>{
    e.preventDefault();
    if(submit.disabled)return;
    submit.disabled=true;note.textContent='';
    const days=!trust.hidden&&trust.querySelector('input').checked?Number(duration.value):null;
    try{await connect(invitation||pin.value,null,days);}
    catch(err){
      if(invitation&&err.status===401){invitation='';pin.disabled=pin.hidden=false;intro.textContent=instruction;}
      note.textContent=err.message;if(!pin.disabled)pin.select();
    }
    finally{submit.disabled=false;}
  }},h('h1','','连接书架'),intro,
  pin,trust,expiration,submit,note,button('找不到配对码？',()=>{
    sheet('如何连接',stack(text('在 Windows 打开「手机访问」，选择家庭网卡，点「开启访问」。手机和电脑需接入同一局域网。','copy'),
      text('用手机相机扫描二维码，也可访问面板网址并使用当前六位码。配对成功或满 5 分钟会自动换码。','copy'),
      text('要在主屏幕使用，请用 Safari 添加，再从图标内打开。若电脑允许，可在配对时选择信任时长。','copy'),
      text('请勿转发二维码或配对码。只有保持电脑和服务运行，才能访问电脑书库。')));
  },'info','text-button'),button('打开此设备书库',()=>{
    if(submit.disabled)return;
    return openDeviceLibrary();
  },'phone','outline'));
  app.replaceChildren(h('main','pair-screen',h('section','pair-box',h('div','pair-art',brand(),
    h('img',{src:'/link.svg',alt:'',class:'illustration'})),form),
    h('div','connection-note',icon('wifi',17),'通过局域网连接，请仅在可信网络内使用')));
  locking=false;
}
ui.lock=options=>{if(session&&!ui.deviceOnly)lock('配对已失效，请重新连接。','',options);};
ui.logout=async()=>{const data=await request('/api/logout',{});lock('','',data.pair);};
function countTag(key){
  const n=ui.state.counts?.[key]||0;
  return h('span',{'data-count':key,class:'count-tag'},n>99?'99+':n||'');
}
function header(r){
  const v=r.view;
  if(ui.deviceOnly)return [h('div',{hidden:true}),h('header','app-bar',h('div','app-bar-inner',
    h('h1','page-name',names.device),h('div','grow'),button('重新连接',()=>location.reload(),'wifi','soft')))];
  const group=libraries.includes(v)?'favorites':downloads.includes(v)?'queue':
    profiles.includes(v)?'mine':['explore','taste','exploreHistory'].includes(v)?'explore':'latest';
  const top=topLevel(v);
  const caption=r.name||names[v];
  const brandHome=()=>h('button',{type:'button',class:'logo-button','aria-label':'NHShelf 首页',onclick:()=>go('latest')},brand());
  const badge=()=>h('span',{class:'status-chip','data-state':'1'});
  const nav=h('nav',{class:'main-nav','aria-label':'主导航'},h('div','rail-top',brandHome()),
    sections.map(([key,label,glyph,count])=>{
      const link=button(label,()=>ui.route.view===key?(ui.page.scrollTop>100?ui.toTop():reload(true)):go(key),
        glyph,key===group?'active':'',{'data-size':24,'data-section':key,'aria-current':key===group?'page':null});
      if(count)link.append(countTag(count));
      return link;
    }), h('div','rail-foot',button('设置',()=>go('settings'),'settings'),badge()));
  const description=top&&discoveries.includes(v)?h('div','header-home',brandHome(),badge()):
    h('h1','page-name',caption);
  const find=searchForm('搜作品、作者或输入编号',v==='search'?r.query:'',search);
  const bar=h('header','app-bar',h('div','app-bar-inner',
    !top&&tool('返回','left',ui.back,'go-back',25),description,
    h('div','grow'),v!=='lookup'&&find,
    v!=='lookup'&&tool('搜索','search',()=>go('lookup'),'phone-search',23),
    tool('刷新页面','refresh',()=>reload(true),'bar-refresh',21),
    h('div','selection-tool',tool('已选作品','select',()=>go('selected'),'',23),countTag('selected'))));
  const currentNav=$('.main-nav',app);
  if(currentNav){
    for(const link of $$('[data-section]',currentNav)){
      const active=link.dataset.section===group;
      link.classList.toggle('active',active);
      if(active)link.setAttribute('aria-current','page');else link.removeAttribute('aria-current');
    }
  }
  return [currentNav||nav,bar];
}
ui.toTop=()=>ui.page?.scrollTo({top:0,behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth'});
ui.refreshChrome=()=>{
  for(const node of $$('[data-count]')){
    const n=ui.state.counts?.[node.dataset.count]||0;
    node.textContent=n>99?'99+':n||'';
  }
  for(const node of $$('[data-state]'))node.textContent=ui.state.demo?'演示':ui.state.offline?'离线':
    ui.state.connected?'已连接':'访客';
  const shelf=$('.resume');
  if(shelf&&shelf.dataset.resumeKey!==resumeKey())preservePosition(()=>shelf.replaceWith(resume()));
};
function snapshot(){
  if(!current)return;
  if(ui.route.view!=='read'&&ui.page&&!ui.page.querySelector(':scope > .loading')){
    current.y=ui.page.scrollTop;
    const y=ui.page.getBoundingClientRect().top;
    const first=$$('[data-book]',ui.page).find(n=>n.getBoundingClientRect().bottom>y);
    current.anchor=first?{id:first.dataset.book,dy:first.getBoundingClientRect().top-y}:null;
  }
  current.x=$$('.horizontal, .tab-row, .segments').map(x=>x.scrollLeft);
}
function restore(record,signal){
  if(signal.aborted)return;
  if(record.y){
    const node=record.anchor&&$('[data-book="'+record.anchor.id+'"]',ui.page);
    ui.page.scrollTop=node?ui.page.scrollTop+node.getBoundingClientRect().top-ui.page.getBoundingClientRect().top-record.anchor.dy:record.y;
  }
  $('.to-top')?.classList.toggle('shown',ui.page.scrollTop>1200);
  $$('.horizontal, .tab-row, .segments').forEach((el,i)=>{
    if(record.x?.[i]!=null)el.scrollLeft=record.x[i];
    else if(el.scrollWidth>el.clientWidth){
      const active=$('.active',el);
      if(active)el.scrollLeft=Math.max(0,active.offsetLeft-el.offsetLeft-16);
    }
  });
}
ui.back=()=>{
  if(current?.parent&&routes.has(current.parent))history.back();
  else if(ui.route.device||ui.deviceOnly)go('device',{},true);
  else go(ui.route.view==='read'?'detail':'latest',ui.route.view==='read'?{id:ui.route.id}:{},true);
};
// Preserve just the book locator in this tab when a mobile browser discards a
// background page. Keep search queries, credentials and QR tokens out of URLs.
function locator(r){
  if(!r||r.device||!['read','detail'].includes(r.view)||!Number.isInteger(r.id)||r.id<1||r.id>1999999999)return null;
  return {view:r.view,id:r.id,page:r.view==='read'?Math.max(1,Math.min(+r.page||1,20000)):1,
    source:['local','online'].includes(r.source)?r.source:''};
}
// Continuous scrolling can advance through many pages in a second. WebKit
// limits history writes. Keep the route current, coalesce its tab snapshot,
// and never let a refused history update interrupt desktop progress.
function saveLocator(){
  clearTimeout(locatorTimer);locatorTimer=0;
  if(!current||ui.route.view!=='read'||history.state?.nh!==current.key)return;
  const book=locator(ui.route),previous=history.state.book;
  if(!book||previous?.page===book.page&&previous?.id===book.id&&previous?.source===book.source)return;
  lastLocatorWrite=performance.now();
  try{history.replaceState({nh:current.key,book},'','/');}
  catch(e){if(e.name!=='SecurityError')throw e;}
}
ui.updateRoute=partial=>{
  Object.assign(ui.route,partial);
  if(!current||ui.route.view!=='read'||locatorTimer)return;
  const wait=450-(performance.now()-lastLocatorWrite);
  if(wait<=0)saveLocator();else locatorTimer=setTimeout(saveLocator,wait);
};
window.addEventListener('pagehide',saveLocator);
document.addEventListener('visibilitychange',()=>{if(document.hidden)saveLocator();});
ui.navigate=async (r,replace=false,options={})=>{
  if(!session)return;
  if(ui.deviceOnly&&r.view!=='device'&&!(r.view==='read'&&r.device))return go('device',{},true);
  snapshot();
  if(!Object.hasOwn(names,r.view))r={view:'latest'};
  const parent=replace?current?.parent:current?.key;
  if(!options.record){
    current={key:++cursor,route:{...r},parent,y:options.stay?current?.y:0,x:options.stay?current?.x:null,
      anchor:options.stay?current?.anchor:null};
    routes.set(cursor,current);
    history[replace?'replaceState':'pushState']({nh:cursor,book:locator(current.route)},'','/');
    if(routes.size>180)routes.delete(routes.keys().next().value);
  }else current=options.record;
  dispose();
  const signal=ui.signal, record=current;
  const route=ui.route=current.route, view=route.view;
  const isReader=view==='read';
  if(options.refresh)ui.clearPictures();
  ui.applyTheme();
  document.title=names[view]+' · NHShelf';
  const target=ui.page=h('main',{class:isReader?'reader-root':'page',id:'content'},loader());
  app.classList.toggle('frame',!isReader);
  app.classList.toggle('device-only',!!ui.deviceOnly);
  if(isReader){
    document.documentElement.classList.add('reading');
    app.replaceChildren(target);ui.dock=null;
  }else{
    const [nav,bar]=header(route);
    ui.dock=h('aside',{class:'action-dock','aria-label':'探索操作'});
    if(nav.parentElement!==app)app.replaceChildren(nav);
    for(const child of [...app.children])if(child!==nav)child.remove();
    app.append(bar,target,ui.dock,tool('回到顶部','top',ui.toTop,'to-top'));
    attachGestures(target,!topLevel(view));
  }
  ui.refreshChrome();
  if(!isReader){
    const b=$('.to-top');
    listen(target,'scroll',()=>{b.classList.toggle('shown',target.scrollTop>1200);},{passive:true});
  }
  try{
    if(ui.writing&&['history','visits','detail','read','mine','device'].includes(view))
      await Promise.race([ui.writing,new Promise(resolve=>setTimeout(resolve,250))]);
    if(!isReader&&view!=='lookup'&&view!=='device'&&!options.initial){
      const syncing=syncState(signal);
      if(['mine','settings'].includes(view))await syncing;
      else syncing.catch(e=>{if(!signal.aborted&&e.status!==401)document.body.classList.add('interrupted');});
    }
    still(signal);
    const fn=isReader?reader:view==='device'?deviceLibrary:
      libraries.includes(view)||downloads.includes(view)?library:
      ['explore','exploreHistory','taste','following','completion','series'].includes(view)?tracking:
      profiles.includes(view)?profile:browse;
    const content=await fn(route,options,signal);
    still(signal);
    if(content)target.replaceChildren(content);
    if(!isReader)restore(record,signal);
  }catch(e){
    if(e.name==='AbortError'||signal.aborted||e.status===401)return;
    if(isReader)document.documentElement.classList.remove('reading');
    target.replaceChildren(empty('暂时无法打开',e.message,row(button('返回',ui.back,'left','soft'),
      button('重试',()=>reload(true),'refresh','primary')),'offline'));
  }
};
const topLevel=view=>roots.includes(view);
ui.onUpgrade=build=>{
  if($('.update-bar'))return;
  navigator.serviceWorker?.getRegistration().then(r=>r?.update()).catch(()=>{});
  document.body.append(button('有新版，点此更新',()=>location.replace('/?update='+encodeURIComponent(build)),
    'refresh','primary update-bar'));
};
if(window.isSecureContext&&'serviceWorker' in navigator){
  navigator.serviceWorker.register('/sw.js',{updateViaCache:'none'}).catch(()=>{});
}
window.addEventListener('popstate',e=>{
  if(!session||location.hash)return;
  if(drawer.open&&current){
    closeSheet();
    history.pushState({nh:current.key,book:locator(current.route)},'','/');
    return;
  }
  const record=routes.get(e.state?.nh);
  if(record)ui.navigate(record.route,true,{record,back:true});
  else go('latest',{},true);
});
function heartbeat(){
  if(!session||ui.deviceOnly||ui.route.device||ui.route.view==='device'||document.hidden)return;
  const signal=ui.signal;
  syncState(signal).then(()=>{if(!signal.aborted)document.body.classList.remove('interrupted');})
    .catch(e=>{if(!signal.aborted&&e.status!==401)document.body.classList.add('interrupted');});
}
window.addEventListener('pageshow',e=>{if(e.persisted)heartbeat();});
document.addEventListener('visibilitychange',heartbeat);
window.addEventListener('online',heartbeat);
window.addEventListener('keydown',e=>{
  if(!session||drawer.open||['INPUT','TEXTAREA','SELECT'].includes(e.target.tagName)||ui.route.view==='read')return;
  if(e.key==='/'&&!e.metaKey&&!e.ctrlKey){e.preventDefault();go('lookup');}
  if(e.key==='Escape'&&!roots.includes(ui.route.view))ui.back();
});
async function connect(code,open=null,trustDays=null){
  ui.deviceOnly=false;
  const signal=ui.signal;
  const initial=code?await request('/api/pair',{code,includeState:true,...(trustDays!=null?{remember:true,trustDays}:{})},signal):null;
  await syncState(signal,initial?.state);
  still(signal);
  session=true;clearInterval(pulse);
  pulse=setInterval(heartbeat,60000);
  await ui.navigate(open||{view:ui.state.offline?'archive':'latest'},true,{initial:true});
}
function arrival(){
  const value=location.hash.slice(1);
  const invitation=/^trust=[A-Za-z0-9_-]{22}$/.test(value)?value.slice(6):'';
  const bookMatch=/^book-(\d{1,10})$/.exec(value);
  const open=bookMatch?locator({view:'detail',id:Number(bookMatch[1])}):!value?locator(history.state?.book):null;
  history.replaceState(null,'','/');
  const code=/^[A-Za-z0-9_-]{22}$/.test(value)?value:'';
  if(session&&!code){
    if(open)ui.navigate(open,true);
    return;
  }
  if(session)lock();
  dispose();
  const signal=ui.signal,loading=$('#app > .loading');
  // A slow host must not strand readers behind an unresponsive start page.
  const shortcut=!code&&loading?setTimeout(()=>{
    if(!signal.aborted&&!session&&loading.isConnected)
      loading.append(button('打开此设备书库',openDeviceLibrary,'phone','outline'));
  },navigator.onLine?550:0):null;
  ui.applyTheme();
  connect(code,open).catch(e=>{
    if(!signal.aborted&&!session)lock(!code&&e.status===401?'':e.message,invitation,e.pair);
  }).finally(()=>clearTimeout(shortcut));
}
window.addEventListener('hashchange',()=>{if(location.hash)arrival();});
arrival();
