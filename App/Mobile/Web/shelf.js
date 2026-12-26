import {ui,$,h,tool,button,icon,text,row,line,stack,group,field,wrap,select,input,menuItem,segmented,title,empty,fmt,meta,when,
  bytes,toast,confirmAction,closeSheet,drawer,sheet,morePage,loader,go,reload,read,api,still,later,request,searchForm,
  storeItems,tabs,run,check,syncState,progress,savePref,loadPref,preservePosition} from './ui.js';
import {onlineResults} from './filters.js';
import {brief,cards,bookMeta,viewSwitch,actions,cbz,addGroup,detail,preview} from './books.js';
import {downloads} from './transfers.js';
const sourceTabs=[['favorites','收藏'],['archive','本地'],['later','稍后读'],['history','历史'],['grouped','分组']];
const listOrders=['默认顺序','最新发布','收藏最多','页数升序','页数降序','标题排序','最早发布'];
const fields=['artist','include','exclude','min','max','reading','language','state','sort','group','fresh'];
const words=['查询关键词','作者名','包含标签，用逗号分隔','排除标签，用逗号分隔'];
const active=rule=>fields.some(name=>!!rule?.[name]);

function filterSheet(r,d){
  const f={...r.filter};
  const boxes=words.map((name,i)=>input(name,[r.query,f.artist,f.include,f.exclude][i]||'',{maxlength:i===1?256:512}));
  const groupName=select('选择分组',[['','全部分组'],...d.groups.map(n=>[n,n])],f.group||'');
  const language=select('语言',['全部语言','中文','日文','英文','语言未知'],f.language||0);
  const reading=select('阅读进度',['全部进度','未读','阅读中','已读完'],f.reading||0);
  const state=select('下载状态',['全部状态','未下载且未排队','已下载','队列中','已勾选'],f.state||0);
  const sort=select('排序',listOrders,f.sort||0);
  const min=input('最少页数',f.min||'',{type:'number',min:0,max:20000,inputmode:'numeric'});
  const max=input('最多页数',f.max||'',{type:'number',min:0,max:20000,inputmode:'numeric'});
  const fresh=check('只看新收藏',f.fresh);
  const current=()=>{
    const [query,artist,include,exclude]=boxes.map(b=>b.value.trim());
    if(!min.checkValidity()||!max.checkValidity()||+max.value>0&&+min.value>+max.value)throw new Error('请检查页数范围。');
    return {query,filter:{group:groupName.value,language:+language.value,reading:+reading.value,state:+state.value,
      sort:+sort.value,artist,include,exclude,min:+min.value,max:+max.value,fresh:$('input',fresh).checked}};
  };
  const save=()=>{
    const next=current(),name=input('筛选名称','',{maxlength:128});
    const apply=async()=>{
      await api('rule',{...next,name:name.value.trim(),on:true});toast('筛选条件已保存');
      go(r.view,next,true);
    };
    sheet('保存筛选',stack(name,button('保存并应用',()=>{
      if(Object.hasOwn(d.rules,name.value.trim()))confirmAction('覆盖同名筛选','已有同名条件，是否覆盖？','覆盖',apply);
      else return apply();
    },'bookmark','primary')));
  };
  const names=Object.keys(d.rules||{});
  const saved=names.length>0&&stack(title('已保存的筛选'),group(names.map(n=>line(button(n,()=>{
    const {query='',...filter}=d.rules[n];go(r.view,{query,filter},true);
  },'bookmark','text-button'),tool('删除筛选 '+n,'trash',()=>confirmAction('删除筛选','删除「'+n+'」的筛选条件？','删除',async()=>{
    await api('rule',{name:n,on:false,confirm:true});delete d.rules[n];filterSheet(r,d);
  },true),'subtle',18)))));
  sheet('筛选书架',stack(
    boxes[0],h('div','equal',field('分组',groupName),field('语言',language)),
    h('div','equal',field('阅读进度',reading),field('下载状态',state)),
    field('排序',sort),boxes[1],boxes[2],boxes[3],h('div','equal',min,max),fresh,
    h('div','equal',button('重置',()=>go(r.view,{},true),'','outline'),
    button('保存条件',save,'','soft'),button('应用',()=>go(r.view,current(),true),'check','primary')),saved));
}
export function organizeGroups(){
  const box=input('输入新分组名称','',{maxlength:128});
  const names=ui.state.groups;
  sheet('我的分组',stack(row(box,button('新建',async()=>{
    const name=box.value.trim();
    if(names.includes(name))throw new Error('已有同名分组。');
    await api('group',{name,on:true});await syncState();organizeGroups();
  },'plus','primary fixed')),text('在作品的更多操作里添加或移出分组。'),
    names.length>0&&group(names.map(n=>line(button(n,()=>go('grouped',{filter:{group:n}}),'folder','text-button'),
      tool('删除分组 '+n,'trash',()=>confirmAction('删除分组','删除「'+n+'」分组会保留作品。','删除分组',async()=>{
        await api('group',{name:n,view:'delete',confirm:true});
        await syncState();go('grouped',{},true);
      },true),'subtle',19))))));
}
export function importIds(){
  const box=h('textarea',{rows:6,maxlength:16000,placeholder:'粘贴作品编号或作品链接','aria-label':'作品编号或链接'});
  const inspect=async()=>{
    const value=box.value;
    const found=await read('importIds',{text:value});
    const ids=found.ids;
    if(!ids.length)throw new Error('没有可添加的作品，请检查是否已选、已下载或在队列中。');
    confirmAction('加入已选清单',`可添加 ${ids.length} 本，已跳过 ${found.skipped} 本。\n${ids.slice(0,10).map(i=>'#'+i).join('  ')}${ids.length>10?'…':''}`,'确认添加',async()=>{
      const result=await api('importIds',{text:value,confirm:true});
      toast('已加入 '+result.changed+' 本');go('selected',{},ui.route.view==='selected');
    });
  };
  sheet('批量导入编号',stack(text('支持多行，最多 1,000 本。已下载、已选和排队中的作品会自动跳过。'),box,button('查看结果',inspect,'next','primary')));
}
export function importFile(){
  const file=h('input',{type:'file',multiple:true,'aria-label':'选择书本文件'});
  const status=h('div','');
  let controller;
  const cancel=button('取消上传',()=>controller?.abort(),'close','soft');
  const send=button('导入到电脑',async()=>{
    const books=Array.from(file.files);
    if(!books.length||books.length>16||books.some(item=>!/\.(cbz|zip)$/i.test(item.name)||!item.size||item.size>512*1024*1024))
      throw new Error('请选择 1 至 16 本 CBZ 或图片 ZIP，单本不超过 512 MB。');
    controller=new AbortController();
    const stop=()=>controller.abort();
    drawer.addEventListener('close',stop,{once:true});
    const signal=ui.signal;
    signal.addEventListener('abort',stop,{once:true});
    send.disabled=file.disabled=true;
    const results=[];
    try{
      for(const item of books){
        status.replaceChildren(loader('正在检查并导入 '+(results.length+1)+' / '+books.length+' · '+item.name),cancel);
        const data=await request('/api/import',{},controller.signal,{file:item,
          headers:{'Content-Type':'application/octet-stream','X-Book-Name':encodeURIComponent(item.name)}});
        results.push(data);
      }
      if(!drawer.contains(status)||signal.aborted)return;
      if(results.length===1){
        toast(results[0].duplicate?'此书已在书库':'已导入电脑书库');go('detail',{id:results[0].id,source:'local'});
      }else{
        const existing=results.filter(t=>t.duplicate).length;
        toast('已导入 '+(results.length-existing)+' 本，跳过重复 '+existing+' 本');go('archive');
      }
    }catch(e){
      if(results.length&&drawer.contains(status))throw new Error('已处理 '+results.length+' 本。'+(e.name==='AbortError'?'后续上传已取消。':e.message));
      throw e;
    }finally{
      drawer.removeEventListener('close',stop);signal.removeEventListener('abort',stop);
      status.replaceChildren();send.disabled=file.disabled=false;
    }
  },'upload','primary');
  sheet('导入本地文件',stack(text('可一次选择 1 至 16 本 CBZ 或图片 ZIP，每本最多 512 MB。电脑保留副本，上传完成前请保持窗口打开。'),file,send,status));
}
function selectedActions(r,d){
  const count=ui.state.counts.selected;
  const add=filtered=>confirmAction('加入下载队列',`将${filtered?'筛选出的 '+d.total:'已选的 '+count} 本作品加入电脑下载队列？`,'加入队列',async()=>{
    const result=await api('enqueue',{source:filtered?'filtered':'',query:r.query||'',filter:r.filter||{},confirm:true});
    toast('已加入队列 '+result.changed+' 本');go('queue');
  });
  return h('div','quick-links',button('导入编号',importIds,'plus','outline'),
    count>0&&button('全部入队',()=>add(false),'queue','primary'),
    d.total>0&&d.total<count&&button('筛选结果入队',()=>add(true),'filter','outline'),
    count>0&&button('清空已选',()=>confirmAction('清空已选作品','清空全部 '+count+' 本已选作品？','清空',async()=>{
      await api('selection',{view:'clear',confirm:true});reload();
    },true),'trash','soft'));
}

function selectionOptions(r,d){
  async function set(on,all=false){
    const options=all?{view:r.view,source:'all',query:r.query||'',filter:r.filter||{},confirm:true}:{ids:d.items.map(b=>b.id)};
    const result=await api('selection',{...options,on});toast((on?'已选择 ':'已移出 ')+result.changed+' 本');reload();
  }
  const sync=async (view)=>{await api('sync',{view});reload();};
  const files=async view=>{await api('files',{view});reload();};
  const info=d.check||{};
  sheet('书架操作',stack(group(
    d.items.length>0&&menuItem('选择本页可下载作品','select',()=>set(true)),
    d.items.length>0&&menuItem('取消本页选择','minus',()=>set(false)),
    d.total>d.items.length&&r.view!=='selected'&&menuItem('选择所有符合条件的作品','layers',()=>
      confirmAction('批量选择',`筛选结果共 ${d.total} 本，会自动跳过已下载和已排队的作品。`,'选择全部',()=>set(true,true))),
    d.items.length>0&&menuItem('本页加入分组','folder',()=>addGroup(d.items.map(b=>b.id),[],()=>reload())),
    menuItem('查看已选清单','select',()=>go('selected'),fmt(ui.state.counts.selected)),
    menuItem('管理分组','folder',organizeGroups),menuItem('批量导入编号','plus',importIds),menuItem('导入本地文件','upload',importFile)),
    r.view==='favorites'&&group(
      d.canRead&&menuItem('在官网收藏中搜索','search',()=>go('official',{query:r.query})),
      menuItem(d.syncing?'暂停同步':d.paused?'继续同步':'更新收藏','refresh',()=>sync(d.syncing?'pause':d.paused?'resume':'refresh')),
      !d.syncing&&menuItem('完整同步收藏','layers',()=>confirmAction('完整同步','将从第一页开始检查官网收藏，可能需要较长时间。','开始同步',()=>sync('full'))),
      menuItem(info.labels?'停止补全':'补全作者与标签','tag',async()=>{await api('labels',{on:!info.labels});reload();})),
    r.view==='archive'&&group(menuItem('重新扫描下载目录','refresh',()=>files('rescan')),
      menuItem(info.verifying?'停止校验':'校验本地文件','select',()=>files(info.verifying?'stop':'verify'))),
    ['history','visits'].includes(r.view)&&group(
      menuItem('清空历史与阅读进度','trash',()=>confirmAction('清空历史与进度','这会清除所有设备共用的浏览记录、阅读历史和续读位置。','清空',async()=>{
        await api('forget',{view:'history',confirm:true});reload();
      },true),'','danger'))));
}
function destinations(r){
  return tabs(sourceTabs,r.view==='visits'?'history':r.view,view=>go(view,{},r.view!=='favorites'));
}
function toolbar(r,d){
  return line(h('small','',fmt(d.total??d.items.length)+' 本'+(d.pages>1?' · '+d.page+' / '+d.pages:'')),
    h('div','row tight',
      r.view==='archive'&&tool('导入本地文件','upload',importFile),
      r.view==='grouped'&&tool('管理分组','folder',organizeGroups),
      viewSwitch(),tool('书架操作','more',()=>selectionOptions(r,d))));
}
function emptyList(r,d){
  if(r.query||active(r.filter))return empty('没有匹配的作品','试试其他关键词或筛选条件。',button('清除筛选',()=>go(r.view,{},true),'refresh','outline'),'filter');
  if(r.view==='archive')return empty('还没有本地作品','可从此设备导入 CBZ 或图片 ZIP，也可以在电脑端扫描下载目录。',button('导入文件',importFile,'upload','primary'),'folder');
  if(r.view==='grouped')return empty('还没有分组作品','可在作品的更多操作里将作品加入分组。',button('管理分组',organizeGroups,'folder','outline'),'folder');
  if(r.view==='selected')return empty('没有已选作品','在作品详情中点按「选择」，可在这里批量管理。',button('浏览作品',()=>go('latest'),'discover','primary'),'select');
  if(r.view==='favorites'&&d.syncing)return loader('正在同步收藏…');
  return empty(r.view==='favorites'?'还没有收藏':r.view==='later'?'还没有稍后阅读的作品':'这里暂时是空的',
    r.view==='favorites'&&!ui.state.connected?'请在电脑端连接官网账号。':'',button('浏览作品',()=>go('latest'),'discover','outline'));
}
function listBody(r,d){
  const special=r.view==='selected'||r.view==='official',live=r.view==='official';
  const status=d.check||{};
  const filterOn=active(r.filter);
  const controls=stack(!special&&destinations(r),r.view==='selected'&&selectedActions(r,d),
    ['history','visits'].includes(r.view)&&segmented([['history','阅读记录'],['visits','全部浏览']],r.view,v=>go(v,{},true)),
    r.view==='grouped'&&segmented([['','全部'],...d.groups.map(n=>[n,n])],r.filter?.group||'',name=>
      go(r.view,{...r,filter:{...r.filter,group:name},page:1},true)),
    row(searchForm(live?'搜索官网收藏':'搜索标题、编号、作者或标签',r.query,query=>go(r.view,{...r,query,page:1},true)),
      live?select('官网收藏排序',[['favorited','最近收藏'],['newest','最新发布'],['oldest','最早发布'],['popular','收藏最多']],
        r.order||'favorited',order=>go(r.view,{...r,order,page:1},true)):
        tool(filterOn?'更改筛选':'筛选书架','filter',()=>filterSheet(r,d),filterOn?'tinted':'soft')),
    (filterOn||r.query)&&wrap(button('清除筛选',()=>go(r.view,{},true),'close','text-button'),
      r.filter?.group&&button(r.filter.group,()=>filterSheet(r,d),'folder','chip')),
    r.view==='favorites'&&(d.syncing||d.paused||d.notice||status.labels||status.labelStatus)&&
      line(text(meta(d.notice,status.labelStatus)),(d.syncing||d.paused)&&button(d.syncing?'暂停':'继续',async()=>{
        await api('sync',{view:d.syncing?'pause':'resume'});reload();
      },d.syncing?'pause':'start','soft fixed')),
    r.view==='archive'&&(status.verifying||status.verification)&&text(status.verification||'正在校验文件…','hint'),
    live?line(text('官网收藏 · '+fmt(d.total??d.items.length)+' 本'),viewSwitch()):toolbar(r,d));
  controls.classList.add('shelf-tools');
  return stack(controls,d.items.length?(live?onlineResults(r,d.items,ui.signal).box:cards(d.items)):emptyList(r,d),morePage(d));
}
export async function library(r,opts,signal){
  if(['queue','diagnostics','downloadLog','naming'].includes(r.view))return downloads(r,opts,signal);
  const args={view:r.view,query:r.query||'',filter:r.filter||{},order:r.order||'favorited',page:r.page||1};
  const data=await read('list',{...args,on:!opts.back,refresh:!!opts.refresh},signal);
  still(signal);
  const root=listBody(r,data);
  const watch=d=>(r.view==='favorites'&&(d.syncing||d.check?.labels))||(r.view==='archive'&&d.check?.verifying);
  async function poll(){
    if(drawer.open||document.hidden||root.contains(document.activeElement)){later(poll,1800);return;}
    const next=await read('list',args,signal);
    still(signal);
    preservePosition(()=>root.replaceChildren(...listBody(r,next).children));
    if(watch(next))later(poll,2200);else await syncState(signal);
  }
  if(watch(data))later(poll,1800);
  return root;
}
