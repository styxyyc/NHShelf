import {ui,$,$$,h,tool,button,icon,text,row,line,stack,group,field,wrap,select,input,menuItem,segmented,title,empty,
  fmt,meta,when,toast,confirmAction,closeSheet,drawer,sheet,morePage,loader,art,go,reload,read,api,still,onExit,listen,
  searchForm,storeItems,tabs,pager,run,copy,syncState,onlinePage} from './ui.js';
import {onlineResults} from './filters.js';
import {detail,start,bookMeta,bookLink,followButton,viewSwitch,bookmark,brief,cards,actions,cbz,groupTags,thumbnails,resume,
  heart,toggleLater,pick,enqueue,jumpTag,addGroup,preview,bookNumber,cover} from './books.js';
import {saveOnDevice} from './device.js';

const orders=[['date','最近更新'],['popular-today','今日热门'],['popular-week','本周热门'],['popular-month','本月热门'],['popular','全部热门']];
const types=[['tag','标签'],['artist','作者'],['group','社团'],['parody','原作'],['character','角色'],['language','语言'],['category','分类']];
const homeTabs=[['latest','最新上架'],['hot','今日热门'],['tags','分类']];
async function random(){
  const data=await read('random');go('detail',{id:data.id});
}
export async function search(query,order='date'){
  if(!query.trim()){go('latest');return;}
  const r=await read('parse',{query:query.trim()});
  go(r.view,{query:r.query,id:r.id,page:r.page,order});
}
function advanced(query=''){
  let lang='',min='',max='';
  const term=query.replace(/(?:^|\s)(language:(chinese|japanese|english)|pages:>=(\d+)|pages:<=(\d+))(?=\s|$)/ig,
    (_,match,l,a,b)=>{if(l)lang=l.toLowerCase();if(a)min=a;if(b)max=b;return ' ';}).trim();
  const word=input('标题、关键词或搜索语法',term,{type:'search',maxlength:480}),
    language=select('语言',[['','不限语言'],['chinese','中文'],['japanese','日文'],['english','英文']],lang),
    order=select('排序',orders,ui.route.order||'date'),
    low=input('最少页数',min,{type:'number',inputmode:'numeric',min:1,max:20000}),
    high=input('最多页数',max,{type:'number',inputmode:'numeric',min:1,max:20000});
  const send=button('开始搜索',null,'search','primary wide',{type:'submit'});
  sheet('高级搜索',h('form',{class:'stack',onsubmit:e=>{
    e.preventDefault();
    run(send,async()=>{
      if(low.value&&high.value&&+low.value>+high.value)throw new Error('最少页数不能超过最多页数。');
      const q=[word.value.trim(),language.value&&'language:'+language.value,low.value&&'pages:>='+low.value,high.value&&'pages:<='+high.value].filter(Boolean).join(' ');
      if(!q)throw new Error('请至少输入一个搜索条件。');
      await search(q,order.value);
    });
  }},field('关键词',word),h('div','equal',field('语言',language),field('排序',order)),
  h('div','equal',field('最少页数',low),field('最多页数',high)),send));
}
function lookup(r){
  const form=searchForm('搜作品、作者、编号或粘贴链接',r.query,search);
  const box=$('input',form);
  ui.page.replaceChildren(stack(form,h('div','quick-links',
    button('高级搜索',()=>advanced(box.value),'sliders','outline'),button('随机一本',random,'shuffle','outline'),
    button('分类浏览',()=>go('tags'),'grid','outline')),
    ui.state.recent.length>0&&stack(title('最近搜索',tool('清空搜索记录','trash',()=>confirmAction('清空最近搜索','将同时清空电脑和其他设备的搜索记录。','清空',async()=>{
      await api('forget',{view:'recent',confirm:true});await syncState();reload();
    },true),'subtle',19)),wrap(ui.state.recent.map(q=>button(q,()=>search(q),'','chip')))),
    title('在书架中查找'),
    group([['favorites','我的收藏','heart'],['archive','本地书库','folder'],['history','阅读历史','history'],['later','稍后阅读','later']].map(
      ([key,name,glyph])=>menuItem(name,glyph,()=>go(key,{query:box.value.trim()}),fmt(ui.state.counts[key==='archive'?'local':key]))))));
  box.focus({preventScroll:true});
}
function nav(r){
  return h('div','line discover-tabs',tabs(homeTabs,r.view,view=>go(view,{},true)),
    h('div','row tight',tool('随机一本','shuffle',random,'',21),r.view!=='tags'&&viewSwitch()));
}
async function directory(r,opts,signal){
  const type=r.type||'tag',order=r.order||'popular';
  const d=await read('tags',{view:type,page:r.page||1,order,refresh:!!opts.refresh},signal);
  const items=d.items.map(t=>h('div','dir-tag',button(t.name,()=>jumpTag(t),'','plain'),
    h('small','',fmt(t.count)),t.type==='artist'&&t.id>0&&followButton(t,true)));
  const search=input('筛选本页名称','',{type:'search',oninput:e=>{
    const q=e.target.value.trim().toLowerCase();
    items.forEach((el,i)=>el.hidden=!d.items[i].name.toLowerCase().includes(q));
  }});
  return stack(nav(r),segmented(types,type,key=>go('tags',{type:key,order},true)),
    row(search,select('分类顺序',[['popular','人气顺序'],['name','名称顺序']],order,v=>go('tags',{type,order:v},true))),
    d.notice&&text(d.notice),items.length?h('div','tag-grid',items):empty('没有分类结果'),morePage(d));
}
function listInput(r,page,refresh=false,on=false){
  return {view:r.view,id:r.id||0,page,query:r.query||'',order:r.order||'date',refresh,on};
}
function listActions(r,items){
  const name=(r.name||'').slice(0,256);
  const params={view:r.view,id:r.id||0,query:r.query||'',order:r.order||'date',page:r.page||1,name};
  sheet('列表操作',group(
    ['search','tag','latest'].includes(r.view)&&menuItem('保存当前页为书签','bookmark',async()=>{closeSheet();await bookmark(params,true);}),
    menuItem('选择本页可下载作品','select',async()=>{
      const ids=items.filter(x=>!x.local&&!x.queued&&!x.independent).map(x=>x.id);
      if(!ids.length)throw new Error('本页没有可添加的作品。');
      const result=await api('selection',{ids,on:true});toast('已选中 '+result.changed+' 本');reload();
    }),menuItem('刷新列表','refresh',()=>reload(true))));
}
async function listings(r,opts,signal){
  const home=r.view==='latest'||r.view==='hot', page=r.page||1;
  const d=await onlinePage(listInput(r,page,!!opts.refresh,!opts.back),signal,opts.back);
  still(signal);
  const results=onlineResults(r,d.items,signal);
  const header=home?nav(r):stack(
    r.view==='search'&&row(searchForm('更改搜索内容',r.query,q=>search(q,r.order)),tool('高级搜索','sliders',()=>advanced(r.query),'soft')),
    line(r.view==='related'?h('strong','',d.total?fmt(d.total)+' 本作品':'相关作品'):
      select('结果排序',orders,r.order||'date',order=>go(r.view,{...r,order,page:1,through:1},true)),
      d.artist&&followButton(d.artist),h('div','grow'),h('div','row tight',viewSwitch(),tool('列表操作','more',()=>listActions(r,results.shown())))));
  const main=stack(home&&resume(),header,d.notice&&text(d.notice,'hint'));
  if(!d.items.length){
    main.append(empty('没有找到作品','尝试减少筛选条件，或换个关键词。',button('重新搜索',()=>go('lookup',{query:r.query}),'search','outline')));return main;
  }
  const extra=h('div','stack');
  main.append(results.box,extra);
  let last=page,loading=false,pages=d.pages,failed=false;
  let observer;
  const automatic=ui.state.autoLoad&&['latest','search','tag'].includes(r.view);
  async function next(){
    if(loading||last>=pages)return;
    loading=true;failed=false;observer?.disconnect();extra.replaceChildren(loader('正在载入下一页…'));
    try{
      const data=await onlinePage(listInput(r,last+1),signal,opts.back);
      still(signal);
      const before=results.count();
      await results.append(data.items);
      still(signal);
      last++;pages=data.pages;ui.updateRoute({through:last});
      if(results.count()===before)pages=last;
    }catch(e){
      failed=true;
      if(!signal.aborted)extra.replaceChildren(text(e.message,'warning'));
    }finally{loading=false;if(!signal.aborted)foot();}
  }
  function foot(){
    observer?.disconnect();if(!failed)extra.replaceChildren();
    if(automatic&&last<pages&&last-page<9){
      const more=button(failed?'重试加载下一页':'加载下一页',next,failed?'refresh':'down','soft wide');
      extra.append(more);
      if(!failed&&'IntersectionObserver' in window){
        observer=new IntersectionObserver(entries=>{
          if(entries.some(e=>e.isIntersecting)&&!loading&&!signal.aborted&&!results.filtered()){
            observer.disconnect();run(more,next);
          }
        },{rootMargin:'220px'});
        observer.observe(more);
      }
    }
    const items=[pager(last,pages,p=>go(r.view,{...r,page:p,through:p},true)),
      r.view==='latest'&&button('本页操作',()=>listActions({...r,page:last},results.shown()),'more','subtle')].filter(Boolean);
    extra.append(...items);
  }
  onExit(()=>observer?.disconnect());
  const through=Math.min(r.through||page,page+9);
  await results.ready;
  while(last<through&&last<pages&&!failed)await next();
  foot();return main;
}
async function comments(r,opts,signal){
  const data=await read('comments',{id:r.id,page:r.page||1,refresh:!!opts.refresh},signal);
  return stack(data.notice&&text(data.notice),data.items.length>0?data.items.map(c=>
    h('article','panel stack tight',line(h('strong','',c.name),h('small','',when(c.postDate))),text(c.body,'copy'))):
    empty('还没有评论','','','chat'),morePage(data));
}

function copyBook(b,d){
  const items=[['标题',b.title],['原文标题',b.original!==b.title&&b.original],['作者',b.artist],
    ['全部标签',d.tags.map(t=>t.name).join(', ')],['编号',!b.independent&&String(b.id)],['作品链接',!b.independent&&bookLink(b)]];
  sheet('复制信息',group(items.filter(([,value])=>value).map(([name,value])=>menuItem('复制'+name,'copy',()=>copy(value)))));
}
async function book(r,opts,signal){
  const d=await read('detail',{id:r.id,source:r.source||'',refresh:!!opts.refresh},signal);
  still(signal);
  const b=d.item,online=!b.independent,source=d.local?'local':'online';
  storeItems([b]);
  const root=h('section','book-detail stack');
  const controls=h('div','detail-controls');
  const refresh=()=>{closeSheet();draw();};
  function draw(){
    const mark=async()=>{
      await bookmark({id:b.id,view:'detail',source},!d.bookmarked);
      d.bookmarked=!d.bookmarked;draw();
    };
    const buttons=h('div','detail-buttons',
      online&&heart(b,'detail','detail'),
      button(b.later?'已加入':'稍后阅读',()=>toggleLater(b,refresh),b.later?'check':'later',b.later?'tinted':'soft'),
      (b.local?cbz(b):button(b.queued?'已排队':'下载到电脑',()=>enqueue(b,refresh),'desktop',b.queued?'tinted':'soft')),
      online&&!b.local&&!b.queued&&button(b.picked?'已选择':'选择',()=>pick(b,refresh),'select',b.picked?'tinted':'soft'));
    const goRead=button(b.page?'续读 · 第 '+b.page+' 页':'开始阅读',()=>start(b,0,source),'book','primary grow');
    controls.replaceChildren(
      h('div','detail-cover',h('button',{type:'button',class:'plain','aria-label':'打开阅读器',onclick:()=>start(b,0,source)},
        art(b,'',d.local?'cover':'poster',false))),
      h('div','detail-overview',h('div','eyebrow',b.language&&h('span','flag',b.language),bookNumber(b)),
        h('h2','',b.title),b.original&&b.original!==b.title&&text(b.original),
        b.artist&&h('p','author',b.artist),h('p','muted',b.pages+' 页',
          online&&[' · ',h('span',{'data-like-count':b.id},fmt(b.likes)+' 收藏')],
          d.uploadDate>0&&' · '+new Date(d.uploadDate*1000).toLocaleDateString('zh-CN'))),
      h('div','detail-primary stack',row(goRead,tool(d.bookmarked?'移除详情书签':'保存详情书签','bookmark',mark,d.bookmarked?'tinted':'outline',22,d.bookmarked),
        tool('复制信息','copy',()=>copyBook(b,d),'outline')),buttons,
        button('下载到此设备',()=>saveOnDevice(b,source),'phone','outline device-download')));
  }
  draw();
  const sourceToggle=b.local&&online&&!ui.state.offline&&segmented([['local','本地文件'],['online','官网详情']],source,
    src=>go('detail',{id:r.id,source:src},true));
  root.append(controls);
  if(d.notice)root.append(text(d.notice,'hint'));
  if(sourceToggle)root.append(sourceToggle);
  if(b.independent&&d.match>0)root.append(button('查看匹配的官网作品 #'+d.match,()=>go('detail',{id:d.match}),'arrow','outline'));
  if(d.tags.length)root.append(groupTags(d.tags));
  root.append(h('div','quick-links',
    button('分组'+(d.groups.length?' · '+d.groups.length:''),()=>addGroup([b.id],d.groups,()=>reload()),'folder','outline'),
    online&&button('同系列',()=>go('series',{id:b.id}),'layers','outline'),
    online&&button('找相似',()=>go('explore',{mode:'similar',id:b.id}),'sparkle','outline'),
    online&&button('评论',()=>go('comments',{id:b.id}),'chat','outline')));
  if(d.groups.length)root.append(wrap(d.groups.map(name=>button(name,()=>go('grouped',{filter:{group:name}}),'folder','chip'))));
  const panel=h('div','stack');
  function sub(view){
    const choices=[['pages','页面预览'],['marks','书签'+(d.marks.length?' '+d.marks.length:'')]];
    if(online)choices.push(['related','相似作品']);
    const content=view==='pages'?thumbnails(b,d.local,n=>start(b,n,source),d.marks,b.page):
      view==='marks'?(d.marks.length?wrap(d.marks.map(n=>button('第 '+n+' 页',()=>start(b,n,source),'bookmark','outline'))):empty('暂无页码书签','阅读时点按书签按钮，即可保存当前页。',null,'bookmark')):
      stack(d.related.length>0&&onlineResults(r,d.related,signal).box,
        button('查看全部相似作品',()=>go('related',{id:b.id,refine:r.refine}),'next','outline'));
    panel.replaceChildren(tabs(choices,view,v=>{ui.updateRoute({sub:v});sub(v);}),content);
  }
  sub(r.sub||'pages');root.append(panel);return root;
}
export async function browse(r,opts,signal){
  if(r.view==='lookup')return lookup(r);
  if(r.view==='detail')return book(r,opts,signal);
  if(r.view==='comments')return comments(r,opts,signal);
  if(r.view==='tags')return directory(r,opts,signal);
  return listings(r,opts,signal);
}
