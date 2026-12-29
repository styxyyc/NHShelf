import {ui,$,h,tool,button,icon,text,row,line,stack,group,field,input,check,menuItem,segmented,title,empty,
  toast,closeSheet,drawer,sheet,loader,go,reload,read,api,still,onExit,listen,storeItems,run,loadPref,savePref,
  media,safePage,failure} from './ui.js';
import {bookmark,thumbnails,bookNumber,heart,toggleLater,cbz,enqueue,groupTags,actions} from './books.js';
import {onSheetClose} from './ui.js';
import {deviceBook,devicePage,updateReading} from './device-store.js';
import {localPictures} from './device.js';

const modes=[['auto','自动'],['single','单页'],['spread','双页'],['strip','条漫']];
export function devicePreferences(){
  const radius=loadPref('preloadPages',ui.state.preloadPages);
  return {
    preloadPages:[1,2,3].includes(radius)?radius:2,
    mode:loadPref('mode',ui.state.mode===2?'strip':'auto'),
    rtl:loadPref('rtl',ui.state.rightToLeft||false),
    fit:loadPref('fit',ui.state.fitWidth||false),
    shade:loadPref('shade','black'),preload:loadPref('preload',true),
    display:loadPref('display','auto')
  };
}
export function readerSettings(p,apply,device=false){
  function choose(k,v){p[k]=v;savePref(k,v);apply?.(k);}
  const choices=(items,key)=>{
    const build=()=>segmented(items,p[key],v=>{choose(key,v);const next=build();el.replaceWith(next);el=next;});
    let el=build();return el;
  };
  return stack(field('阅读模式',choices(modes,'mode')),text('自动模式在宽屏横向阅读时并排显示两页，宽幅图单独显示。'),
    field('翻页方向',choices([[false,'左起'],[true,'右起']],'rtl')),
    field('图片大小',choices([[false,'适合屏幕'],[true,'适合宽度']],'fit')),
    !device&&!ui.deviceOnly&&[
      field('在线阅读画质',choices([['fast','流畅'],['auto','自动'],['original','原图']],'display')),
      text('自动模式按屏幕缩小较大的图片。流畅模式节省流量，下载副本保留原图。')],
    field('阅读底色',choices([['black','夜黑'],['gray','深灰'],['paper','纸白']],'shade')),
    field('前后各预载',choices([[1,'1 页'],[2,'2 页'],[3,'3 页']],'preloadPages')),
    group(check('预载相邻页',p.preload,v=>choose('preload',v),device||ui.deviceOnly||ui.state.preload?'优先加载当前画面，预载不计入阅读进度。':'电脑端的预载开关当前已关闭。')));
}
export async function reader(r,opts,signal){
  const local=r.device?await deviceBook(r.device):null;
  if(r.device&&local?.status!=='ready')throw new Error('本机副本不存在或尚未完成。');
  const d=local?{item:{...local,independent:true},local:true,marks:local.marks,wide:[]}:
    await read('read',{id:r.id,source:r.source||'',refresh:!!opts.refresh},signal);
  still(signal);
  const b=d.item,total=b.pages,source=d.local?'local':'online',kind=d.local?'local':'page';
  if(!total)throw new Error('暂时没有可阅读的页面。');
  if(!local)storeItems([b]);
  const marks=new Set(d.marks),wide=new Set(d.wide),preferences=devicePreferences();
  const ratios=Array.from({length:total},(_,i)=>d.ratios?.[i]||1.4);
  let page=safePage(r.page||b.page,total),visible=[],mode,loaded=0,lastWritten=-1;
  const target=ui.page;
  const scene=h('div',{class:'reading-stage',tabindex:0,'aria-label':'点按中央切换工具栏，轻扫或点按两侧翻页'});
  const canvas=h('div','pages-canvas');scene.append(canvas);
  const toolbar=h('div','reading-top');
  const foot=h('div','reading-foot');
  const meter=h('span','reading-meter');
  const label=button('页码',()=>jump(),'','reader-position');
  const slider=input('阅读进度',page,{type:'range',min:1,max:total,step:1});
  const prev=tool('上一页','left',()=>move(-1)),next=tool('下一页','right',()=>move(1));
  const markTool=tool('保存页码书签','bookmark',mark);
  const save=tool('稍后阅读','later',()=>toggleLater(b,updateTools));
  const card=tool('作品菜单','more',menu);
  const favoriteTool=!local&&heart(b,'read','reader');
  const topText=h('div','reader-title',h('strong','ellipsis',b.title),h('small','',bookNumber(b)));
  const settings=tool('阅读设置','sliders',configure);
  const grid=tool('页面预览','grid',()=>overview());
  const back=tool('返回','left',ui.back,'',25);
  toolbar.append(back,topText,markTool,card);
  const tools=h('div','reader-tools',grid,!local&&save,favoriteTool,h('div','grow'),settings);
  const steps=h('div','stepper',prev,slider,next);
  foot.append(steps,h('div','reader-actions',tools,label));
  target.replaceChildren(scene,toolbar,foot,meter);
  const cache=new Map();
  let windowPages=new Set(),neighbors=[],warmTimer,expireTimer,lastFirst=0,backwards=false;
  let commitTimer, resizeTimer, frame, pending=0, confirmed=b.page||0, conflict=false;
  function write(){
    clearTimeout(commitTimer);
    const n=pending;
    if(!n||n===lastWritten||conflict)return;
    pending=0;lastWritten=n;
    const push=async()=>{
      try{
        if(local)await updateReading(local.key,{page:n});
        else if(!conflict){
          const saved=await api('progress',{id:b.id,page:n,source,basePage:confirmed},undefined,{keepalive:true});
          if(saved.conflict){
            conflict=true;
            pending=0;
            ui.invalidateLists(b.id,{page:saved.page});
            if(!signal.aborted)toast('其他设备已更改进度，请重新打开作品后继续同步。');
          }else confirmed=n;
        }
      }
      catch(e){
        if(n===lastWritten)lastWritten=-1;
        if(!signal.aborted&&e.status!==401){pending=loaded;toast(local?'未能保存本机进度，请检查可用空间。':'进度暂未同步，请检查连接。');}
      }
    };
    const next=ui.writing?ui.writing.then(push,push):push();
    ui.writing=next;
    next.finally(()=>{if(ui.writing===next)ui.writing=null;});
  }
  function viewed(n){
    if(signal.aborted||!n||document.hidden||!cache.get(n)?.loaded)return;
    if(loaded===n&&(lastWritten===n||pending===n))return;
    loaded=n;pending=n;b.page=n;
    // A cached listing can paint before the progress POST finishes. Keep
    // its continue-reading row and page bar on the last decoded visible page.
    if(!local&&!conflict){
      ui.invalidateLists(b.id,{page:n});
      const resume=ui.state.resume||[];
      if(ui.state.showResume!==false){
        const next=resume.filter(x=>x.id!==b.id);
        if(n<total)next.unshift({...b});
        ui.state.resume=next.slice(0,6);
      }
    }
    ui.updateRoute({page:n,source});
    clearTimeout(commitTimer);
    commitTimer=setTimeout(write,mode==='strip'?450:180);
  }
  function confirmPage(){
    if(signal.aborted)return;
    if(mode!=='strip'&&visible.length>1&&visible.at(-1)===total&&visible.every(n=>cache.get(n)?.loaded))
      viewed(total);
    else viewed(page);
  }
  function updateTools(){
    const marked=marks.has(page);
    for(const [control,glyph,on,name] of [
      [markTool,'bookmark',marked,marked?'移除页码书签':'保存页码书签'],
      [save,onGlyph(b.later),b.later,b.later?'移出稍后阅读':'稍后阅读']
    ]){
      control.classList.toggle('active',on);control.setAttribute('aria-label',name);control.title=name;
      control.replaceChildren(icon(glyph,22,on&&glyph!=='check'));
    }
    const range=visible.length===2?visible.join('–'):String(page);
    label.textContent=range+' / '+total;meter.textContent=label.textContent;
    slider.value=page;slider.dir=preferences.rtl?'rtl':'ltr';
    slider.setAttribute('aria-valuetext','第 '+page+' 页，共 '+total+' 页');
    steps.classList.toggle('reversed',preferences.rtl);
    prev.disabled=page<=1;next.disabled=(visible.at(-1)||page)>=total;
    target.dataset.page=page;target.dataset.mode=mode;
  }
  function onGlyph(later){return later?'check':'later';}
  function mark(){
    const n=page,on=!marks.has(n);
    if(local){
      const next=new Set(marks);
      if(on)next.add(n);else next.delete(n);
      return updateReading(local.key,{marks:[...next]}).then(()=>{
        if(on)marks.add(n);else marks.delete(n);
        updateTools();toast(on?'已保存本机书签':'已移除本机书签');
      });
    }
    return bookmark({view:'read',id:b.id,page:n,source},on,()=>{
      if(on)marks.add(n);else marks.delete(n);
      updateTools();
    });
  }
  function menu(){
    sheet('阅读操作',stack(group(
      !local&&menuItem('作品详情','book',()=>go('detail',{id:b.id,source})),
      menuItem('本书书签','bookmark',()=>overview(true),String(marks.size)),
      menuItem('从头阅读','top',()=>{closeSheet();show(1);}),
      menuItem('阅读设置','sliders',configure),
      !local&&menuItem('更多作品操作','more',()=>actions(b,{changed:()=>{closeSheet();updateTools();}}))),
      b.local&&cbz(b),text('点按中央显示或收起工具栏，点按两侧或水平轻扫翻页。双指可缩放，条漫模式上下滚动。')));
  }
  function jump(){
    const box=input('输入页码',page,{type:'number',inputmode:'numeric',min:1,max:total,required:true,enterkeyhint:'go'});
    sheet('跳转到页码',h('form',{class:'stack',onsubmit:e=>{
      e.preventDefault();closeSheet();show(safePage(box.value,total));
    }},field('共 '+total+' 页',box),button('跳转',null,'arrow','primary',{type:'submit'})));
    box.focus();box.select();
  }
  function overview(saved=false){
    const open=n=>{closeSheet();show(n);};
    const clean=[];
    const picture=local&&!saved?localPictures(fn=>clean.push(fn)):null;
    const content=saved?(marks.size?h('div','wrap',[...marks].sort((a,b)=>a-b).map(n=>button('第 '+n+' 页',()=>open(n),'bookmark','outline'))):
      empty('暂无书签','点按右上角书签按钮保存当前页。',null,'bookmark')):thumbnails(b,d.local,open,[...marks],page,picture);
    const body=sheet(saved?'本书书签':'页面预览',content,'large');
    for(const fn of clean)onSheetClose(fn);
    const el=$('.here',body);
    if(el)body.scrollTop=el.offsetTop-body.offsetTop-12;
  }
  function configure(){
    sheet('阅读设置',stack(readerSettings(preferences,key=>{
      if(key==='shade'){target.dataset.shade=preferences.shade;return;}
      if(key==='display')clearCache();
      layout();
    },!!local),button('完成',closeSheet,'check','primary')));
  }

  function acquire(n,preload=false){
    const existing=cache.get(n);
    if(existing){
      if(!preload){
        existing.img.setAttribute('fetchpriority','high');
        existing.seen=true;
      }
      return existing;
    }
    const box=h('div',{class:'page-image','data-number':n},loader('第 '+n+' 页'));
    const img=h('img',{alt:'第 '+n+' 页',draggable:'false',decoding:'async',fetchpriority:preload?'low':'high'});
    const asset={img,box,loaded:false,seen:!preload};cache.set(n,asset);
    const current=()=>!signal.aborted&&cache.get(n)===asset;
    img.onload=()=>{
      if(!current())return;
      asset.loaded=true;
      asset.cost=img.naturalHeight*img.naturalWidth*4;
      queueMicrotask(warm);
      const ratio=img.naturalHeight/Math.max(1,img.naturalWidth);
      if(ratio<1)wide.add(n);
      const delta=Math.abs(ratios[n-1]-ratio);
      ratios[n-1]=ratio;
      box.replaceChildren(img);
      if(mode==='strip'&&delta>.001&&windowPages.has(n))measureStrip(true);
      if(mode==='spread'&&ratio<1&&visible.length>1&&visible.includes(n)){show(page);return;}
      if(visible.includes(n))confirmPage();
    };
    img.onerror=async()=>{
      if(!current())return;
      asset.failed=true;
      queueMicrotask(warm);
      const retry=button('重新加载',async()=>{
        if(!local){
          // Refresh the reader grant after the host has been restarted.
          const currentBook=await read('read',{id:b.id,source},signal);
          if(!current())return;
          if(currentBook.item.pages!==total||currentBook.local!==d.local||
              currentBook.revision!==d.revision)return reload();
        }
        if(asset.url)URL.revokeObjectURL(asset.url);
        cache.delete(n);box.remove();
        if(mode==='strip')renderStrip();
        else show(page);
      },'refresh','outline');
      box.replaceChildren(empty('第 '+n+' 页未能加载','',retry,'offline'));
      if(!local&&asset.seen)try{await read('state',{},signal);}catch{}
    };
    if(local)devicePage(local.key,n).then(part=>{
      if(!current())return;
      if(!part?.blob)return img.onerror();
      asset.url=URL.createObjectURL(part.blob);img.src=asset.url;
    }).catch(()=>img.onerror?.());
    else{
      const display=['auto','fast'].includes(preferences.display)?'?display='+preferences.display:'';
      img.src=media(b.id,kind,n)+display+(preload?(display?'&':'?')+'preload=1':'');
    }
    return asset;
  }
  function release(n){
    const item=cache.get(n);
    item.box.remove();item.img.onload=item.img.onerror=null;
    if(item.url)URL.revokeObjectURL(item.url);
    item.img.removeAttribute('src');cache.delete(n);
  }
  function clearCache(){
    clearTimeout(warmTimer);clearTimeout(expireTimer);
    for(const n of cache.keys())release(n);
    neighbors=[];windowPages.clear();
  }
  const canPreload=()=>preferences.preload&&(ui.state.preload||d.local)&&!document.hidden;
  // Keep recently displayed images detached. Only one request outside the
  // window may finish, so rapid scrubbing cannot fill the connection pool.
  function trim(){
    clearTimeout(expireTimer);
    const now=performance.now();
    let spare=64*1024*1024,count=0,inflight=0,delay=Infinity;
    const recent=[];
    for(const [n,item] of cache){
      if(windowPages.has(n))continue;
      item.box.remove();
      item.leftAt??=now;
      recent.push([n,item]);
    }
    recent.sort((a,b)=>Number(b[1].seen)-Number(a[1].seen)||b[1].leftAt-a[1].leftAt);
    for(const [n,item] of recent){
      const remaining=item.leftAt+(item.loaded?12000:1200)-now;
      if(remaining<=0||item.failed||count>=8||(item.loaded?item.cost>spare:++inflight>1)){
        release(n);continue;
      }
      count++;spare-=item.cost||0;delay=Math.min(delay,remaining);
    }
    if(delay<Infinity)expireTimer=setTimeout(trim,delay+10);
  }
  function warm(){
    if(signal.aborted||!canPreload()||warmTimer)return;
    trim();
    let pending=0;
    for(const item of cache.values())if(!item.loaded&&!item.failed)pending++;
    for(const n of neighbors){
      if(pending>=2)break;
      if(cache.has(n))continue;
      acquire(n,true);pending++;
    }
  }
  function plan(first,last){
    if(lastFirst!==first)backwards=lastFirst>first;
    lastFirst=first;neighbors=[];
    const active=new Set();
    for(let n=first;n<=last;n++)active.add(n);
    const radius=canPreload()?preferences.preloadPages:0;
    for(let k=1;k<=radius;k++){
      const pair=[last+k,first-k];
      for(const n of backwards?pair.reverse():pair)if(n>=1&&n<=total)neighbors.push(n);
    }
    windowPages=new Set([...active,...neighbors]);
    for(const n of windowPages){
      const item=cache.get(n);
      if(!item)continue;
      if(!active.has(n))item.box.remove();
      else if(item.failed&&!item.seen){release(n);continue;}
      item.leftAt=null;
    }
    trim();
    clearTimeout(warmTimer);
    warmTimer=setTimeout(()=>{warmTimer=null;warm();},50);
  }
  const pair=n=>mode==='spread'&&n<total&&!wide.has(n)&&!wide.has(n+1);
  function show(n){
    page=safePage(n,total);
    if(mode==='strip'){
      scene.scrollTop=offsets[page-1]||0;renderStrip();return;
    }
    visible=pair(page)?[page,page+1]:[page];
    const order=preferences.rtl?[...visible].reverse():visible;
    plan(page,visible.at(-1));
    canvas.replaceChildren(...order.map(n=>{
      const asset=acquire(n);asset.box.removeAttribute('style');return asset.box;
    }));
    scene.scrollTop=0;
    updateTools();confirmPage();
  }
  // A strip may contain thousands of originals. Keep a bounded set of decoded
  // images and use measured heights to preserve the reading anchor on resize.
  let offsets=[],stripWidth=0,stripScale=1;
  function pageAt(y){
    let lo=0,hi=total;
    while(lo+1<hi){
      const mid=(lo+hi)>>1;if(offsets[mid]<=y)lo=mid;else hi=mid;
    }
    return lo+1;
  }
  function measureStrip(anchor){
    const top=scene.scrollTop,first=offsets.length?pageAt(top):page;
    const fraction=offsets.length?(top-offsets[first-1])/(offsets[first]-offsets[first-1]):0;
    stripWidth=Math.max(1,preferences.fit?scene.clientWidth:Math.min(scene.clientWidth,930));
    const heights=ratios.map(value=>Math.max(2,Math.round(stripWidth*value))+3);
    const overall=heights.reduce((a,b)=>a+b,0);
    // Keep a virtual scroll origin inside the browser's layout height limit.
    stripScale=Math.min(1,14000000/overall);
    offsets=[0];for(const height of heights)offsets.push(offsets.at(-1)+height*stripScale);
    canvas.style.height=(offsets.at(-1)+Math.max(0,scene.clientHeight-(offsets.at(-1)-offsets.at(-2))))+'px';
    canvas.style.width=stripWidth+'px';
    if(anchor)scene.scrollTop=offsets[first-1]+fraction*(offsets[first]-offsets[first-1]);
    if(anchor)renderStrip();
  }
  function renderStrip(){
    if(mode!=='strip'||!offsets.length||signal.aborted)return;
    const top=scene.scrollTop,height=scene.clientHeight;
    const focus=top+Math.min(height*.36,stripWidth*.42);
    const prior=page;
    page=pageAt(focus);
    visible=[page];
    const first=Math.min(page,pageAt(top+1)),last=Math.max(page,pageAt(top+height-1));
    plan(first,last);
    acquire(page);
    for(let n=first;n<=last;n++){
      const {box}=acquire(n);
      if(!canvas.contains(box))canvas.append(box);
      box.style.top=offsets[n-1]+'px';
      box.style.height=Math.max(1,(offsets[n]-offsets[n-1])/stripScale-3)+'px';
      box.style.transform=stripScale===1?'':`translateY(${(offsets[n-1]-top)*(1/stripScale-1)}px)`;
    }
    updateTools();
    if(page!==prior||loaded!==page)confirmPage();
  }
  function layout(){
    if(signal.aborted)return;
    const auto=scene.clientWidth>=760&&scene.clientWidth>target.clientHeight*1.05;
    mode=preferences.mode==='auto'?(auto?'spread':'single'):preferences.mode;
    target.dataset.mode=mode;target.dataset.shade=preferences.shade;
    target.classList.toggle('fit-width',preferences.fit);
    canvas.removeAttribute('style');canvas.replaceChildren();
    const anchor=page;
    if(mode==='strip')measureStrip(false);
    show(anchor);
  }
  function move(delta){
    if(delta>0&&next.disabled||delta<0&&prev.disabled){
      toast(delta>0?'已经是最后一页':'已经是第一页');return;
    }
    const prevPage=page>2&&pair(page-2)?page-2:page-1;
    show(delta>0?(visible.at(-1)||page)+1:prevPage);
  }
  function direction(delta){move(preferences.rtl?-delta:delta);}
  function toggle(){
    const hiding=target.classList.toggle('hidden-tools');
    toolbar.inert=foot.inert=hiding;
  }
  let gesture=null,skipClick=0;
  listen(scene,'touchstart',e=>{
    gesture=e.touches.length===1?[e.touches[0].clientX,e.touches[0].clientY]:null;
    if(!gesture)skipClick=performance.now()+700;
  },{passive:true});
  listen(scene,'touchcancel',()=>{gesture=null;},{passive:true});
  listen(scene,'touchend',e=>{
    if(!gesture||e.touches.length||e.target.closest('button')||window.visualViewport?.scale>1.015)return;
    const dx=e.changedTouches[0].clientX-gesture[0],dy=e.changedTouches[0].clientY-gesture[1];
    gesture=null;
    if(Math.abs(dx)>44&&Math.abs(dx)>Math.abs(dy)*1.5){
      skipClick=performance.now()+430;
      if(mode!=='strip')direction(dx<0?1:-1);
    }
  },{passive:true});
  listen(scene,'click',e=>{
    if(e.target.closest('button')||performance.now()<skipClick||window.visualViewport?.scale>1.015)return;
    const bounds=scene.getBoundingClientRect();
    const at=(e.clientX-bounds.left)/bounds.width;
    if(mode==='strip'||at>.29&&at<.71)toggle();
    else direction(at<.5?-1:1);
  });
  listen(scene,'scroll',()=>{
    if(mode!=='strip'||frame)return;
    frame=requestAnimationFrame(()=>{frame=null;renderStrip();});
  },{passive:true});
  listen(window,'keydown',e=>{
    if(drawer.open||['INPUT','TEXTAREA','SELECT'].includes(e.target.tagName)||e.metaKey||e.ctrlKey)return;
    const commands={ArrowLeft:()=>direction(-1),ArrowRight:()=>direction(1),PageUp:()=>move(-1),PageDown:()=>move(1),
      Home:()=>show(1),End:()=>show(total),Escape:ui.back,b:mark,g:jump,t:overview,r:configure};
    if(commands[e.key]){e.preventDefault();run(null,commands[e.key]);}
  });
  slider.addEventListener('input',()=>{label.textContent=slider.value+' / '+total;});
  slider.addEventListener('change',()=>show(+slider.value));
  let width=0,height=0;
  function resized(){
    if(signal.aborted||window.visualViewport?.scale>1.015)return;
    const w=scene.clientWidth,h=scene.clientHeight;
    if(w===width&&h===height)return;
    const prev=width;width=w;height=h;
    clearTimeout(resizeTimer);
    resizeTimer=setTimeout(()=>{
      if(mode==='strip'&&prev&&preferences.mode==='strip')measureStrip(true);else layout();
    },80);
  }
  const observer=new ResizeObserver(resized);
  observer.observe(scene);
  listen(window,'resize',resized);
  if(window.visualViewport)listen(visualViewport,'resize',resized);
  listen(document,'visibilitychange',()=>{if(document.hidden)write();else if(!signal.aborted){confirmPage();warm();}});
  listen(window,'pagehide',write);
  listen(window,'online',()=>{if(pending)write();});
  onExit(()=>{
    write();observer.disconnect();clearTimeout(resizeTimer);cancelAnimationFrame(frame);clearCache();
  });
  width=scene.clientWidth;height=scene.clientHeight;
  layout();
}
