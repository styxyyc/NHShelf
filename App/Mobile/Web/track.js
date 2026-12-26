import {ui,$,h,button,tool,icon,text,row,line,stack,group,field,wrap,select,input,check,menuItem,segmented,title,empty,fmt,meta,when,toast,
  confirmAction,closeSheet,drawer,sheet,morePage,loader,art,go,reload,read,api,still,onExit,later,searchForm,storeItems,tabs,run,syncState,progress,pager} from './ui.js';
import {detail,start,bookMeta,followButton,brief,cards,actions,groupTags,favorite,heart,toggleLater,pick,jumpTag,preview} from './books.js';
import {swipeOffer} from './touch.js';

const feeds=[['daily','每日推荐'],['favorites','根据收藏'],['similar','相似作品']];
function exploreChoice(d){
  const create=()=>go('explore',{mode:feeds[d.mode][0],id:d.source,renew:true},true);
  const previous=async()=>{await api('feedback',{view:'previous'});go('explore',{},true);};
  sheet('探索选项',group(
    menuItem('换一批','refresh',create),d.previous&&menuItem(d.reviewing?'返回当前队列':'回顾上批推荐','history',previous),
    menuItem('探索记录','history',()=>go('exploreHistory')),menuItem('推荐偏好','sliders',()=>go('taste'))));
}
async function explore(r,opts,signal){
  const root=h('div','stack explore-page');
  const choices=feeds;
  let busy=false,revision=0;
  const refresh=!!(opts.refresh||r.renew);
  const args={view:r.mode||'',id:r.id||0,refresh};
  ui.updateRoute({renew:false,mode:'',id:0});
  const restart=()=>go('explore',{renew:true},true);
  async function poll(stamp){
    if(signal.aborted||stamp!==revision)return;
    if(document.hidden||drawer.open||busy){later(()=>poll(stamp),1700);return;}
    const d=await read('explore',{},signal);still(signal);
    if(stamp===revision&&!busy)paint(d);
  }
  async function feedback(view,id=0){
    if(busy)return;
    busy=true;
    try{
      const result=await read('feedback',{view,id},signal);
      still(signal);paint(result);
      if(view==='next'||view==='dislike'||view==='back')ui.page.scrollTop=0;
    }finally{busy=false;}
  }
  function paint(d){
    const stamp=++revision;
    const b=d.item;
    const dock=ui.dock;
    dock.replaceChildren();
    const top=stack(line(tabs(choices,choices[d.mode][0],mode=>go('explore',{mode},true)),tool('探索选项','more',()=>exploreChoice(d))),
      line(text(meta(d.reviewing?'上批推荐':'第 '+d.round+' 轮',d.total>0&&Math.min(d.position+1,d.total)+' / '+d.total,
        d.filtered>0&&'已跳过 '+d.filtered+' 个版本')),
        d.busy?button('停止生成',()=>feedback('stop'),'pause','subtle'):button('换一批',restart,'refresh','text-button')));
    const sections=[top];
    if(d.mode===2&&d.source>0)sections.push(button('推荐起点 #'+d.source,()=>go('detail',{id:d.source}),'arrow','soft'));
    if(d.message)sections.push(text(d.message,'hint'));
    if(d.loading||d.busy&&!b)sections.push(loader('正在整理推荐…'));
    else if(!b||d.done)sections.push(empty(d.done?'这一轮已看完':'暂时没有推荐',d.status,
      wrap(d.back&&button('上一本',()=>feedback('back'),'left','outline'),button('再来一批',restart,'refresh','primary')),'sparkle'));
    else{
      storeItems([b]);
      const vote=(op)=>feedback(op,b.id);
      const info=h('div','offer-info stack',
        line(h('small','',bookMeta(b)),tool('作品操作','more',()=>actions(b,{view:'explore'}))),
        h('h2','',b.title),line(b.artist?text(b.artist):h('span'),button('查看详情',()=>detail(b),'right','text-button fixed')),
        d.why.length>0&&wrap(d.why.map(reason=>h('span','flag',reason))));
      const feedbackRow=h('div','votes',
        heart(b,'explore','queue'),
        button(d.liked?'已喜欢':'喜欢',()=>vote('like'),'sparkle',d.liked?'tinted':'soft',{'data-vote':b.id}),
        button('不感兴趣',()=>vote('dislike'),'hide','soft'),
          button(d.edition?'撤销版本标记':'其他版本',()=>vote('edition'),'layers',d.edition?'tinted':'soft'));
      const controls=h('div','directions',button('上一本',()=>vote('back'),'left','outline',{disabled:!d.back}),
        button('开始阅读',()=>start(b),'book','primary'),
        button('下一本',()=>vote('next'),'right','tinted'));
      dock.append(h('div','offer-controls',feedbackRow,controls));
      const illustration=h('div','offer-image',h('button',{class:'plain','aria-label':'快速预览',type:'button',onclick:()=>preview(b)},art(b,'','cover',false)),heart(b,'explore'));
      const article=h('article',{'class':'offer','data-offer':b.id},illustration,info);
      swipeOffer(article,delta=>{if(delta>0||d.back)return vote(delta>0?'next':'back');});
      sections.push(article);
      if(d.tags?.length)sections.push(groupTags(d.tags,6));
      if(d.status)sections.push(text(d.status));
    }
    sections.push(h('div','equal',button('探索记录',()=>go('exploreHistory'),'history','subtle'),
      button('推荐偏好',()=>go('taste'),'sliders','subtle')));
    root.replaceChildren(...sections);
    if(d.busy)later(()=>poll(stamp),1600);
  }
  const data=await read('explore',args,signal);still(signal);paint(data);return root;
}
function selectExclusions(box,signal){
  const kinds=[['','全部'],['tag','标签'],['artist','作者'],['character','角色'],['group','社团'],['parody','原作'],['category','分类'],['language','语言']];
  const selected=new Map(box.value.split('\n').map(s=>s.trim()).filter(Boolean).map(s=>[s.toLowerCase(),s]));
  let category='',query='',serial=0;
  const header=h('div','stack'),content=h('div','stack'),apply=button('完成',()=>{
    const value=[...selected.values()].join('\n');
    if(value.length>16000||selected.size>300)throw new Error('排除条件过多，请减少一些。');
    box.value=value;closeSheet();
  },'check','primary');
  const update=()=>{apply.querySelector('span').textContent='完成 · '+selected.size+' 项';};
  const body=sheet('选择排除项',stack(header,content));
  const form=searchForm('查找作者或标签','',value=>{query=value;return draw(1);});
  function picked(item){
    const key=item.key.toLowerCase();
    const build=()=>{
      const chosen=selected.has(key);
      const el=button(item.name,()=>{
        if(chosen)selected.delete(key);else selected.set(key,item.key);
        el.replaceWith(build());update();
      },chosen?'check':'',chosen?'chip tinted':'chip',{'aria-pressed':String(chosen)});
      return el;
    };
    return build();
  }
  async function draw(page){
    const version=++serial;
    update();
    header.replaceChildren(segmented(kinds,category,k=>{category=k;return draw(1);}),form,
      line(button('全部清除',()=>{selected.clear();return draw(page);},'minus','subtle'),apply));
    content.replaceChildren(loader());
    const data=await read('exclusions',{view:category,query,page},signal);
    if(version!==serial||!drawer.contains(content))return;
    content.replaceChildren(stack(data.items.length?wrap(data.items.map(picked)):text('没有匹配的名称。可在浏览作品后再试。'),
      pager(data.page,data.pages,n=>run(null,()=>draw(n)))));
    body.scrollTop=0;
    const tab=$('.segments',header),active=$('.active',tab);
    if(active)tab.scrollLeft=Math.max(0,active.offsetLeft-26);
  }
  return draw(1);
}
async function taste(signal){
  const d=await read('taste',{},signal);
  const size=select('每轮数量',[[6,'6 本'],[12,'12 本'],[20,'20 本']],d.size);
  const lang=select('推荐语言',['自动偏好语言','仅中文','仅日文','仅英文','全部语言'],d.language);
  const variety=input('探索比例',d.variety,{type:'range',min:0,max:50,step:1});
  const percent=h('b','accent',d.variety+'%');
  variety.addEventListener('input',()=>percent.textContent=variety.value+'%');
  const skip=check('自动跳过已收藏作品的其他版本',d.filterEditions);
  const reading=check('用近期阅读进度调整推荐',d.useReading);
  const exclude=h('textarea',{rows:6,maxlength:16000,'aria-label':'排除的标签或作者',placeholder:'每行一个名称，例 artist:作者名'},d.exclude.join('\n'));
  const save=async()=>{
    const taste={size:+size.value,language:+lang.value,variety:+variety.value,
      filterEditions:$('input',skip).checked,useReading:$('input',reading).checked,
      exclude:exclude.value.split('\n').map(t=>t.trim()).filter(Boolean)};
    await api('taste',{taste});toast('推荐偏好已保存');ui.back();
  };
  return h('section','stack narrow',h('div','equal',field('每轮数量',size),field('推荐语言',lang)),
    h('div','panel stack tight',line(h('strong','','探索比例'),percent),variety,text('提高比例会优先探索新作者，并减少题材重复。')),
    group(skip,reading),field('排除的标签或作者 · 每行一个',exclude),
    button('从作者和标签中选择',()=>selectExclusions(exclude,signal),'tag','outline'),
    text('喜欢、阅读记录和不感兴趣会影响下一批推荐。排除项按完整名称匹配。'),
    button('保存推荐偏好',save,'check','primary'));
}
async function trailHistory(r,signal){
  const scope=r.scope||'';
  const scopes=[['','最近看过'],['like','喜欢'],['dislike','不感兴趣'],['edition','其他版本'],['restore','自动去重']];
  const d=await read('exploreHistory',{view:scope,page:r.page||1},signal);
  return stack(segmented(scopes,scope,v=>go('exploreHistory',{scope:v},true)),
    !scope&&text('近 14 天的探索记录'),d.items.length?d.items.map(e=>{
      const b=e.item;
      const apply=async()=>{
        await api('feedback',{view:scope==='edition'?'unmark':scope==='restore'?'restore':'undo',id:b.id,on:!e.restored});
        toast('记录已更新');reload();
      };
      const label=scope==='restore'?(e.restored?'继续跳过':'允许推荐'):'撤销标记';
      return h('div','panel stack tight',brief(b,bookMeta(b),tool('作品操作','more',()=>actions(b))),
        e.reason&&scope==='restore'&&text(e.reason),
        scope&&line(scope==='restore'&&e.reference?button(e.title||'查看对照版本',()=>go('detail',{id:e.reference}),'arrow','subtle'):
        h('span'),button(label,apply,'refresh','text-button fixed')));
    }):empty('没有符合条件的记录'),morePage(d));
}

function authorRow(e){
  const a=e.artist;
  const mark=async(ref=0)=>{
    await api('readArtist',{id:a.id,ref});toast('已标记为读过');reload();
  };
  return h('section','watch-block stack',line(button(a.name,()=>jumpTag(a),'user','text-button'),followButton(a)),
    line(text(meta(when(e.checked),e.unread.length+' 个未读')),e.unread.length>0&&button('全部已读',()=>mark(),'check','subtle')),
    e.items.length>0&&h('div','horizontal',e.items.map(b=>h('div','watched',
      h('button',{class:'plain',type:'button',onclick:()=>detail(b)},art(b),h('strong','clamp',b.title)),
      e.unread.includes(b.id)&&button('标为已读',()=>mark(b.id),'check','text-button')))));
}
function seriesRow(e,muted){
  const b=e.item;
  const toggle=async()=>{await api('seriesEdit',{id:b.id,view:'mute',on:!muted});reload();};
  const open=()=>go('series',{id:b.id});
  const count=meta('已收藏 '+e.owned,e.needed>0&&'可补 '+e.needed,e.versions>0&&e.versions+' 个版本',e.review>0&&'待核对 '+e.review);
  return h('div','panel stack tight',brief({...b,title:e.title||b.title},meta(e.artist,count),
    tool('系列操作','more',()=>sheet('系列操作',group(
      menuItem('查看系列','layers',open),menuItem('检查更新','refresh',()=>go('series',{id:b.id,check:true})),
      menuItem(muted?'恢复检查':'忽略此系列',muted?'eye':'hide',toggle)))),open),
    e.missing&&text(e.missing,'warning'),line(h('small','',meta(when(e.checked),e.partial&&'部分结果')),
      button('查看系列',open,'right','text-button')));
}
async function watching(r,opts,signal){
  const following=r.view==='following',scope=r.scope||'';
  const choices=following?[['','全部关注'],['unread','仅有未读']]:
    [['','全部系列'],['needed','待补全'],['versions','版本与合集'],['review','待核对'],['muted','已忽略']];
  const args={query:r.query||'',view:scope,page:r.page||1};
  const data=await read(r.view,{...args,refresh:!!opts.refresh},signal);still(signal);
  const filter=segmented(choices,scope,v=>go(r.view,{scope:v,query:r.query},true));
  const result=h('div','stack');
  const search=searchForm(following?'搜索作者或作品':'搜索系列、作者或标题',r.query,query=>go(r.view,{query,scope},true));
  const runCheck=async d=>{
    await api('check',{view:r.view,on:!d.busy});
    toast(d.busy?'已请求暂停':'正在检查更新');reload();
  };
  const paint=d=>{
    const children=[line(text(meta(following?'关注 '+d.total+' 人':d.total+' 个系列',
      !following&&d.missingTotal>0&&'待补 '+d.missingTotal+' 本')),
      button(d.busy?'暂停检查':'检查更新',()=>runCheck(d),d.busy?'pause':'refresh','tinted')),
      d.status&&text(d.status,'hint'),
      d.items.length>0?d.items.map(e=>following?authorRow(e):seriesRow(e,scope==='muted')):empty(
        following?'没有匹配的关注':'没有匹配的系列',
        following?'可从作品详情或分类中的作者页添加关注。':'系列会根据收藏与已知作品资料整理。',
        button(following?'浏览作者':'打开收藏',()=>following?go('tags',{type:'artist'}):go('favorites'),following?'user':'heart','outline')),
      morePage(d)];
    result.replaceChildren(...children.flat().filter(Boolean));
    if(d.busy)later(poll,2400);
  };
  async function poll(){
    if(drawer.open||document.hidden){later(poll,2000);return;}
    const next=await read(r.view,args,signal);still(signal);paint(next);
  }
  paint(data);return stack(search,filter,result);
}
const kindNames={Source:'查找起点',Episode:'分集',Extra:'番外或续篇',Edition:'其他版本',Collection:'合集',Possible:'待核对'};
async function series(r,opts,signal){
  const d=await read('series',{id:r.id,refresh:!!(opts.refresh||r.check)},signal);
  still(signal);ui.updateRoute({check:false});
  const scope=r.scope||'all',all=d.items;
  const change=async(view,ref=0,on=false)=>{
    const result=await api('seriesEdit',{id:r.id,ref,view,on});
    toast(view==='select'?'已选择 '+result.changed+' 本':'系列已更新');
    reload();
  };
  function menu(e){
    const b=e.item,siblings=all.filter(s=>s.group===e.group&&!s.hidden);
    const prefer=e.preferred||siblings.length>1&&!siblings.some(s=>s.saved||s.kind==='Source')&&!e.hidden;
    sheet('系列操作',stack(brief(b),text(e.reason),group(
      menuItem('快速预览','eye',()=>preview(b)),menuItem('作品操作','more',()=>actions(b,{view:'series'})),
      !b.independent&&menuItem(e.saved?'取消官网收藏':'收藏到官网','heart',()=>favorite(b,()=>reload(),'series')),
      !b.local&&!b.queued&&menuItem(b.picked?'移出已选':'加入已选','select',()=>pick(b,()=>reload())),
      prefer&&menuItem(e.preferred?'取消首选':'设为首选版本','pin',()=>change('prefer',b.id,!e.preferred)),
      e.correctable&&menuItem('标记为同一集','layers',()=>change('same',b.id)),
      e.correctable&&menuItem('标记为不同集','book',()=>change('separate',b.id)),
      e.corrected&&menuItem('撤销分集修正','refresh',()=>change('undo',b.id)),
      e.kind!=='Source'&&menuItem(e.hidden?'取消隐藏':'隐藏此版本',e.hidden?'eye':'hide',()=>change('hide',b.id,!e.hidden)))));
  }
  const filters=[['all','全部'],['need','可补全'],['owned','已收藏'],['version','版本与合集'],['review','待核对'],['hidden','已隐藏']];
  const matched=all.filter(e=>scope==='hidden'?e.hidden:!e.hidden&&(scope==='all'||scope==='need'&&e.suggest||
    scope==='owned'&&e.saved||scope==='version'&&['Edition','Collection'].includes(e.kind)||scope==='review'&&e.kind==='Possible'));
  const list=h('div','stack');
  function fill(start=0){
    const entries=matched.slice(start,start+40).map(e=>{
      const b=e.item;
      return h('div','panel stack tight',line(h('span','flag',e.partName||kindNames[e.kind]),text(meta(e.suggest&&'建议补全',e.preferred&&'首选',e.saved&&'已收藏',e.local&&'本地',b.picked&&'已选'))),
        brief(b,meta(bookMeta(b),e.editionText),tool('系列操作','more',()=>menu(e))),text(e.reason));
    });
    list.append(...entries);
    if(start+40<matched.length){
      const further=button('加载更多',()=>{further.remove();fill(start+40);},'down','soft');list.append(further);
    }
  }
  fill();
  return stack(h('div','stack tight',h('h2','',d.title),text(meta(d.artist,when(d.checked),d.partial&&'部分结果')),
      wrap(d.artists.map(t=>[button(t.name,()=>jumpTag(t),'user','chip'),followButton(t,true)]))),
    text(meta('已收藏 '+d.owned,'可补 '+d.needed,'版本 '+d.versions,'合集 '+d.collections,'待核对 '+d.reviews),'hint'),
    text(d.missing||d.status),
    h('div','quick-links',
      button('重新查找',()=>reload(true),'refresh','outline'),
      d.needed>0&&button('选择可补全作品',()=>confirmAction('选择可补全作品','将 '+d.needed+' 本推荐作品加入已选清单？','加入清单',()=>change('select')),'select','primary')),
    segmented(filters,scope,v=>go('series',{...r,scope:v},true)),matched.length?list:empty('没有符合该条件的作品'));
}
export function tracking(r,opts,signal){
  if(r.view==='taste')return taste(signal);
  if(r.view==='exploreHistory')return trailHistory(r,signal);
  if(r.view==='explore')return explore(r,opts,signal);
  if(r.view==='series')return series(r,opts,signal);
  return watching(r,opts,signal);
}
