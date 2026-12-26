import {ui,h,$,$$,go,read,api,reload,still,syncState,loadPref,savePref,button,tool,icon,text,row,line,stack,wrap,title,field,
  input,group,menuItem,sheet,closeSheet,drawer,confirmAction,copy,art,loadPicture,media,progress,meta,fmt,when,bytes,
  empty,loader,toast,run,storeItems,morePage,onExit,listen} from './ui.js';
import {saveOnDevice} from './device.js';

export const bookNumber=b=>b.independent?'本地':'#'+b.id;
export const bookMeta=b=>meta(bookNumber(b),b.language,b.pages>0&&b.pages+' 页',b.local&&!b.independent&&'本地可读');
export const bookLink=b=>'https://nhentai.net/g/'+b.id+'/';
export const detail=b=>go('detail',{id:b.id});
export const start=(b,page=0,source='')=>go('read',{id:b.id,page:page||b.page||1,source});
export const jumpTag=t=>go('tag',{id:t.id,name:t.name,type:t.type,order:'date'});
export const cbz=b=>h('a',{href:'/book/'+b.id,class:'outline',download:'',title:'直接保存电脑副本为 CBZ 文件'},icon('queue',19),'另存 CBZ 文件');
export function followButton(t,compact=false){
  const draw=()=>{
    const label=t.following?'已关注':'关注';
    const act=async()=>{
      await api('follow',{id:t.id,on:!t.following,confirm:t.following});
      t.following=!t.following;
      const next=draw();node.replaceWith(next);toast(t.following?'已关注 '+t.name:'已取消关注');
      if(ui.route.view==='following')await reload();
    };
    const click=()=>t.following?confirmAction('取消关注','不再接收 '+t.name+' 的更新？','取消关注',act,true):act();
    const glyph=t.following?'check':'plus',cls=t.following?'soft':'tinted';
    const node=compact?tool(label+' '+t.name,glyph,click,cls,18):button(label,click,glyph,cls);
    return node;
  };
  return draw();
}
export async function toggleLater(b,changed){
  const on=!b.later;
  await api('later',{id:b.id,on});
  b.later=on;
  toast(on?'已加入稍后阅读':'已移出稍后阅读');
  if(changed)await changed();
}
// Key edits by work, not by screen. A late response can arrive after opening
// the reader or another grid. Only matching live controls may change.
const hearts=new Map();
ui.resetHearts=()=>hearts.clear();
const likeCount=n=>n>9999?(n/10000).toFixed(1)+'万':fmt(n);
function reconcile(b,stamp){
  const edit=hearts.get(b?.id);
  if(edit&&(edit.busy||edit.stamp>stamp)){
    b.favorite=edit.on;
    if(edit.likes!=null)b.likes=edit.likes;
  }
}
ui.reconcileHearts=(data,stamp)=>{
  if(!hearts.size)return;
  for(const list of [data.items,data.related,data.resume])if(Array.isArray(list))
    for(const row of list)reconcile(row?.item||row,stamp);
  reconcile(data.item,stamp);
  if(data.counts&&stamp<ui.revision&&ui.state.counts)data.counts.favorites=ui.state.counts.favorites;
};
function drawHeart(node,b,pending){
  const on=!!b.favorite,kind=node.dataset.heart;
  const label=kind==='queue'?(on?'已收藏':'官网收藏'):kind==='detail'?(on?'已收藏':'收藏'):on?'取消官网收藏':'官网收藏';
  node.setAttribute('aria-pressed',String(on));
  node.setAttribute('aria-busy',String(pending));
  node.setAttribute('aria-label',pending?(on?'正在收藏':'正在取消收藏'):label);
  node.title=pending?'等待官网确认':label;
  node.disabled=pending;
  if(kind==='detail'||kind==='queue'){
    node.classList.toggle('tinted',on);node.classList.toggle('soft',!on);
    node.replaceChildren(icon('heart',18,on),h('span','',label));
  }else{
    node.classList.toggle('active',on);
    node.replaceChildren(icon('heart',kind==='reader'?22:20,on));
  }
}
export function heart(b,view='',kind='cover'){
  if(b.independent)return null;
  const click=()=>favorite(b,null,view);
  const node=kind==='detail'||kind==='queue'?button('收藏',click):tool('官网收藏','heart',click,kind==='cover'?'cover-heart':'');
  node.dataset.favorite=b.id;node.dataset.heart=kind;node.shelfBook=b;
  const edit=hearts.get(b.id);
  if(edit?.busy)b.favorite=edit.on;
  drawHeart(node,b,!!edit?.busy);
  return node;
}
function paintFavorite(b,edit){
  const update=item=>{
    if(item?.id!==b.id)return;
    item.favorite=edit.on;
    if(edit.likes!=null)item.likes=edit.likes;
  };
  update(b);update(ui.items.get(b.id));ui.state.resume?.forEach(update);
  for(const node of $$('[data-favorite="'+b.id+'"]')){
    update(node.shelfBook);drawHeart(node,node.shelfBook,edit.busy);
  }
  for(const el of $$('[data-likes="'+b.id+'"]')){
    el.classList.toggle('accent',edit.on);
    el.replaceChildren(icon('heart',13,edit.on),likeCount(b.likes));
  }
  for(const el of $$('[data-like-count="'+b.id+'"]'))el.textContent=fmt(b.likes)+' 收藏';
}
export function favorite(b,changed,view=''){
  if(b.independent||hearts.get(b.id)?.busy)return;
  if(ui.state.offline||!ui.state.connected){
    toast(ui.state.offline?'离线模式下无法修改官网收藏。':'请先在主机上连接官网账号。');return;
  }
  const prior=b.favorite,signal=ui.signal;
  const act=async()=>{
    if(hearts.get(b.id)?.busy||b.favorite!==prior)return;
    if(drawer.open)closeSheet();
    const edit={on:!prior,likes:b.likes,busy:true,stamp:++ui.revision};
    hearts.set(b.id,edit);paintFavorite(b,edit);
    let result;
    try{
      result=await api('favorite',{id:b.id,on:edit.on,confirm:!!prior,view});
    }catch(e){
      if(hearts.get(b.id)===edit){
        Object.assign(edit,{on:prior,busy:false,stamp:++ui.revision});
        paintFavorite(b,edit);ui.invalidateLists?.();
      }
      throw e;
    }
    if(hearts.get(b.id)!==edit)return;
    Object.assign(edit,{on:result.favorite,busy:false,likes:result.likes??edit.likes,stamp:++ui.revision});
    paintFavorite(b,edit);ui.invalidateLists?.(b.id,edit);
    if(result.counts&&ui.state.counts)ui.state.counts.favorites=result.counts.favorites;
    ui.refreshChrome();
    if(hearts.size>200)for(const [id,state] of hearts)if(!state.busy&&hearts.size>160)hearts.delete(id);
    toast(b.favorite?'已在官网收藏':'已取消官网收藏');
    if(!signal?.aborted){
      const like=$('[data-vote="'+b.id+'"]');
      if(like&&typeof result.liked==='boolean'){
        const label=result.liked?'已喜欢':'喜欢';
        like.lastChild.textContent=label;like.setAttribute('aria-label',label);
        like.classList.toggle('tinted',result.liked);like.classList.toggle('soft',!result.liked);
      }
      if(changed)await changed();
    }
  };
  if(prior)confirmAction('取消官网收藏','从官网移除「'+b.title+'」？已下载的文件和队列会保留。','取消收藏',act,true);
  else return act();
}
export async function pick(b,changed){
  const on=!b.picked;
  const result=await api('selection',{id:b.id,on});
  b.picked=on&&result.changed>0;
  ui.state.counts.selected=result.selected;ui.refreshChrome();
  toast(result.changed?(on?'已加入清单':'已移出清单'):'清单已更新，请刷新查看');
  if(changed)await changed();
}
export function enqueue(b,changed){
  if(b.queued)return go('queue');
  const send=async(now,pages=false)=>{
    await api('enqueue',{id:b.id,confirm:true,on:now,view:pages?'pages':''});
    b.queued=true;b.picked=false;
    closeSheet();toast(now?'已提交下载':'已加入电脑下载队列');
    if(changed)await changed();
    await syncState();
  };
  sheet('下载到电脑',stack(brief(b),text(ui.state.downloadHint),
    button('加入下载队列',()=>send(false),'plus','primary'),
    !ui.state.cannotDownload&&button('立即下载',()=>send(true),'queue','soft'),
    !ui.state.cannotDownload&&!ui.state.pageOnly&&button('逐页下载',()=>send(true,true),'layers','soft')));
}
export function addGroup(ids,groups=[],changed){
  const inputName=input('新分组名称','',{maxlength:128});
  const act=async(name,on)=>{
    if(!name?.trim())throw new Error('请填写分组名称。');
    const result=await api('group',{name,ids,on});
    closeSheet();toast(`${on?'加入':'移出'}分组 · ${result.changed} 本${result.changed?'':'（无变化）'}`);
    await syncState();if(changed)await changed();
  };
  sheet('管理分组',stack(row(inputName,button('新建',()=>act(inputName.value,true),'plus','primary fixed')),
    ui.state.groups.length?group(ui.state.groups.map(n=>menuItem(n,groups.includes(n)?'check':'folder',
      ()=>act(n,!groups.includes(n)),groups.includes(n)?'移出':'加入'))):text('新建分组后会把选中的作品加入其中。')));
}
export function brief(b,subtitle=bookMeta(b),right=null,action=()=>detail(b)){
  const link=h('button',{type:'button',class:'brief plain','aria-label':b.title,onclick:action},art(b),
    h('div','grow',h('strong','clamp',b.title),h('small','',subtitle)));
  return h('div','book-line',link,right);
}
export function groupTags(tags,limit=0){
  const map=new Map();
  for(const t of tags){
    if(!map.has(t.category))map.set(t.category,[]);
    map.get(t.category).push(t);
  }
  return h('div','book-tags',[...map].map(([name,list])=>h('div','tag-line',
    h('small','',name),wrap(list.slice(0,limit||undefined).map(t=>[
      t.id>0?button(t.name,()=>jumpTag(t),'','chip'):h('span','chip',t.name),t.type==='artist'&&t.id>0&&followButton(t,true)])))));
}
export function thumbnails(b,local,open,marks=[],current=0,picture=null){
  const root=h('div','thumbnails');
  const places=Array.from({length:Math.max(0,b.pages)},(_,i)=>i+1);
  const pages=places.length>96?places.slice(0,72):places;
  function tile(page){
    const element=h('button',{class:'thumb plain'+(current===page?' here':''),type:'button','aria-label':'第 '+page+' 页',onclick:()=>open(page)},
      picture?picture(b.key,page):h('span','art',icon('book',20),loadPicture(media(b.id,local?'mini':'thumb',page),'第 '+page+' 页')),
      h('span','thumb-index',marks.includes(page)&&icon('bookmark',14,true),page));
    return element;
  }
  // Keep only a window of previews for especially long books.
  function show(start){
    root.replaceChildren();
    if(places.length<=96)root.append(...pages.map(tile));
    else{
      const controls=h('div','thumb-window');
      for(let i=0;i<places.length;i+=72){
        const node=h('option',{value:i,selected:i===start},(i+1)+' – '+Math.min(i+72,places.length)+' 页');
        controls.append(node);
      }
      const range=h('select',{'aria-label':'预览范围',onchange:e=>show(Number(e.target.value))},...controls.children);
      root.append(h('div','thumb-window',range),...places.slice(start,start+72).map(tile));
    }
  }
  show(Math.floor(Math.max(0,current-1)/72)*72);
  return root;
}
export async function preview(b){
  const signal=ui.signal;
  const body=sheet('快速预览',loader(),'large');
  try{
    const data=await read('preview',{id:b.id},signal);
    still(signal);if(!drawer.contains(body))return;
    const item=data.item;
    body.replaceChildren(stack(brief(item),h('div','equal',button('查看详情',()=>detail(item),'info','outline'),
      button(item.page?'继续阅读':'开始阅读',()=>start(item),'book','primary')),
      thumbnails(item,data.local,n=>start(item,n,data.local?'local':'online'),data.marks,item.page)));
  }catch(e){if(!signal.aborted&&drawer.contains(body))body.replaceChildren(empty('暂时无法预览',e.message,button('重试',()=>preview(b),'refresh','outline')));}
}
ui.quickPreview=preview;
export function actions(b,opts={}){
  const changed=opts.changed||(()=>{closeSheet();return reload();});
  const link=!b.independent;
  sheet('作品操作',stack(brief(b),group(
    menuItem(b.page?'继续阅读':'开始阅读','book',()=>start(b),b.page?'第 '+b.page+' 页':''),
    h('a',{class:'menu-item',href:'/#book-'+b.id,target:'_blank',rel:'noopener'},icon('arrow',21),
      h('span','grow','在新标签页打开'),icon('right',17)),
    menuItem('快速预览','eye',()=>preview(b)),
    menuItem(b.later?'移出稍后阅读':'稍后阅读','later',()=>toggleLater(b,changed)),
    link&&menuItem(b.favorite?'取消官网收藏':'加入官网收藏','heart',()=>favorite(b,null,opts.view)),
    menuItem('下载到此设备','phone',()=>saveOnDevice(b)),
    link&&!b.local&&!b.queued&&menuItem(b.picked?'移出已选清单':'加入已选清单','select',()=>pick(b,changed)),
    !b.local&&link&&menuItem(b.queued?'查看下载队列':'下载到电脑','queue',()=>enqueue(b,changed)),
    menuItem('管理分组','folder',async()=>{
      const info=await read('preview',{id:b.id}).catch(()=>({groups:[]}));
      if(drawer.open)addGroup([b.id],info.groups,changed);
    }),
    link&&menuItem('查找同系列','layers',()=>go('series',{id:b.id})),
    link&&menuItem('探索相似作品','sparkle',()=>go('explore',{id:b.id,mode:'similar'})),
    link&&menuItem('复制作品链接','copy',()=>copy(bookLink(b))),
    menuItem('复制标题','copy',()=>copy(b.title))),b.local&&cbz(b)));
}
export function viewSwitch(){
  const list=loadPref('layout',ui.state.listView?'list':'grid')==='list';
  const node=tool(list?'网格视图':'列表视图',list?'grid':'list',()=>{
    savePref('layout',list?'grid':'list');
    for(const grid of $$('.book-grid',ui.page)){
      grid.classList.toggle('list',!list);grid.classList.toggle('grid',list);
    }
    node.replaceWith(viewSwitch());
  },'layout-tool',21);
  return node;
}
export function cover(b,options={}){
  const image=art(b);
  const flags=h('span','flags',b.language&&h('span','lang',b.language),b.pages>0&&h('span','pg',b.pages+'P'));
  image.append(flags);
  if(b.local||b.queued||b.fresh||b.picked){
    image.append(h('span','corner',b.local?icon('queue',15):b.queued?icon('later',15):b.picked?icon('check',15):'新'));
  }
  if(b.page>0&&b.pages>0)image.append(progress(b.page,b.pages));
  const sub=options.subtitle||meta(bookNumber(b),b.page>0?'读至 '+b.page+' 页':b.artist);
  const open=h('button',{class:'open-book plain',type:'button','aria-label':b.title,
    onclick:()=>options.open?options.open(b):detail(b)},image,
    h('span','card-text',h('strong','clamp',b.title),
      h('span','card-meta',h('span','ellipsis',sub),!b.independent&&!b.page&&h('span',{class:'likes'+(b.favorite?' accent':''),'data-likes':b.id},
        icon('heart',13,b.favorite),likeCount(b.likes))),
      h('span','list-extra',bookMeta(b))));
  return h('article',{class:'book-card','data-book':b.id},open,heart(b,options.view),tool('更多操作','more',()=>actions(b,options),'more',19));
}
export function cards(items,options={}){
  storeItems(items);
  return h('div','book-grid '+(options.layout||loadPref('layout',ui.state.listView?'list':'grid')),items.map(b=>cover(b,options)));
}
export function resumeKey(){
  return (ui.state.resume||[]).map(b=>b.id+'-'+b.page+'-'+b.pages+'-'+Number(b.local)).join(',');
}
export function resume(){
  const list=ui.state.resume;
  const attrs={class:'resume','data-resume-key':resumeKey(),hidden:!list?.length};
  if(!list?.length)return h('section',attrs);
  return h('section',attrs,title('继续阅读',button('历史记录',()=>go('history'),'history','subtle')),
    h('div','horizontal',list.map(b=>h('button',{class:'resume-card',type:'button',onclick:()=>start(b),'aria-label':'继续阅读 '+b.title},
      art(b),h('div','grow',h('strong','clamp',b.title),h('small','',`第 ${b.page} / ${b.pages||'–'} 页`),progress(b.page,b.pages))))));
}
export function bookmark(args,on,changed){
  return api('bookmark',{...args,on}).then(()=>{
    toast(on?'书签已保存':'书签已移除');
    if(changed)return changed();
  });
}
