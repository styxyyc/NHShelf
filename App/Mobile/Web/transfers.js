import {ui,$,h,button,tool,row,line,wrap,text,stack,group,select,field,input,check,menuItem,segmented,title,empty,fmt,meta,when,
  bytes,toast,confirmAction,closeSheet,drawer,sheet,go,reload,read,api,still,later,searchForm,morePage,preservePosition} from './ui.js';
import {brief,actions,bookMeta} from './books.js';
import {destination} from './device.js';

async function transfer(view,params={}){
  await api('transfer',{view,...params,confirm:true});
  closeSheet();await reload();
}
const runQueue=(d,view)=>confirmAction(view==='retry'?'重试失败任务':'开始下载',
  `在电脑端${view==='pages'||d.pageOnly?'逐页':''}下载 ${view==='retry'?d.errors:d.total} 本作品。${d.downloadHint||''}`,'开始下载',()=>transfer(view));
function queueTools(d){
  sheet('下载管理',stack(group(
    menuItem('已选清单','select',()=>go('selected'),fmt(d.selected)),
    menuItem('下载记录','history',()=>go('downloadLog')),menuItem('下载命名','edit',()=>go('naming'),d.smartNames?'智能命名':'自定义模板'),
    menuItem('下载诊断','activity',()=>go('diagnostics'))),
    d.total>0&&!d.queueBusy&&group(
      !d.pageOnly&&!d.cannotDownload&&menuItem('逐页续传','layers',()=>runQueue(d,'pages')),
      d.errors>0&&menuItem('重试失败任务','refresh',()=>runQueue(d,'retry'),fmt(d.errors)),
      menuItem('补全资料并预览命名','tag',()=>transfer('prepare')),
      menuItem('恢复自动排序','sort',()=>transfer('automatic')),
      menuItem('清空下载队列','trash',()=>confirmAction('清空队列','移除全部 '+d.total+' 个排队任务，已下载的文件会保留。','清空队列',()=>transfer('clear'),true),'','danger')),
    d.waiting&&group(menuItem('结束本地等待','start',()=>transfer('endWait')))));
}
function rename(task){
  const edit=task.edit,id=task.item.id;
  const authors=input('作者',edit.author,{maxlength:320}),series=input('系列',edit.series,{maxlength:320}),
    part=input('集数',edit.part,{maxlength:60}),work=input('作品名',edit.work,{maxlength:320});
  const save=async on=>{
    await api('rename',{id,on,edit:{author:authors.value,series:series.value,part:part.value,work:work.value}});
    toast('已更新文件名');reload();
  };
  sheet('编辑文件名',stack(text(task.filename),field('作者',authors),field('作品名',work),
    h('div','equal',field('系列',series),field('集数',part)),text('系列和集数同时填写或同时留空。集数支持小数或番外篇。'),
    button('保存',()=>save(true),'check','primary'),task.custom&&button('恢复自动命名',()=>save(false),'refresh','soft')));
}
function manage(task,d){
  const b=task.item,id=b.id,active=d.active===id;
  const position=input('队列位置',task.index+1,{type:'number',inputmode:'numeric',min:1,max:d.total});
  const move=()=>{
    if(!position.value||!position.checkValidity())throw new Error('请填写 1 到 '+d.total+' 之间的位置。');
    return transfer('position',{id,index:Number(position.value)-1});
  };
  sheet('管理下载任务',stack(brief(b),text(task.filename),text(task.error,'warning'),
    !d.queueBusy&&row(position,button('移动到此位置',move,'sort','outline fixed')),
    group(!active&&task.index>0&&menuItem('优先下载','top',()=>transfer('first',{id})),
      !d.queueBusy&&menuItem('编辑文件名','edit',()=>rename(task)),
      menuItem('作品操作','book',()=>actions(b)),
      !d.queueBusy&&menuItem('移出队列','trash',()=>confirmAction('移出队列','移除「'+b.title+'」的下载任务？','移除',()=>transfer('remove',{id}),true),'','danger'))));
}
function queueContent(d){
  const busy=d.queueBusy||d.preparingNames;
  const controls=line(h('div','grow',h('h2','',busy?d.preparingNames?'正在补全资料':'正在下载':d.total+' 个任务'),
    text(meta(d.errors>0&&d.errors+' 个失败',d.eta,d.autoOrder?'自动排序':'手动排序'))),
    busy?button('暂停',()=>transfer('pause'),'pause','tinted'):
      d.total>0&&!d.cannotDownload&&button('开始下载',()=>runQueue(d,'start'),'start','primary'),
    tool('下载管理','more',()=>queueTools(d),'outline'));
  const status=h('div','panel stack tight',controls,busy&&text(d.progress),busy&&h('progress',{'aria-label':'电脑任务进行中'}),
    d.waiting&&button('结束本地等待',()=>transfer('endWait'),'start','outline'),
    (d.total>0||d.cannotDownload)&&text(d.downloadHint),!busy&&text(d.message||d.prepared));
  const list=h('div','stack',d.items.map(task=>h('article',{'data-book':task.item.id,class:'task panel stack tight'+(task.item.id===d.active?' current':'')},
    brief(task.item,meta('第 '+(task.index+1)+' 位',task.custom&&'自定义',task.item.id===d.active?'正在下载':bookMeta(task.item)),
      tool('管理任务 '+(task.index+1),'more',()=>manage(task,d))),
    text(task.filename),text(task.error,'warning'))));
  return stack(status,h('div','quick-links',
    button('已选 '+d.selected,()=>go('selected'),'select','outline'),
    button('下载记录',()=>go('downloadLog'),'history','outline'),
    button('本地书库',()=>go('archive'),'folder','outline')),
    d.items.length?list:empty('队列空空如也','可以从作品详情加入队列，或将已选作品批量加入。',button('查看已选',()=>go('selected'),'select','tinted'),'queue'),
    morePage(d));
}
async function naming(signal){
  const d=await read('naming',{},signal);
  const smart=check('智能命名',d.smart,null,'根据作者、系列与集数整理下载文件名。');
  const sort=check('自动排序',d.sort),cn=check('中文版本优先',d.chineseFirst);
  const pattern=input('文件名模板',d.pattern,{maxlength:150});
  const aliases=h('textarea',{rows:6,maxlength:16000,'aria-label':'作者别名',placeholder:'原署名 = 统一名'},d.aliases);
  const save=async()=>{
    await api('naming',{naming:{smart:$('input',smart).checked,sort:$('input',sort).checked,chineseFirst:$('input',cn).checked,
      pattern:pattern.value,aliases:aliases.value}});
    toast('命名设置已保存');ui.back();
  };
  return h('section','narrow stack',group(smart,sort,cn),field('作者别名 · 每行一个',aliases),
    field('关闭智能命名时的文件名模板',pattern),text('可使用 {id} 编号、{title} 标题和 {artist} 作者。保存时会重新排列等待中的队列。'),
    button('保存命名设置',save,'check','primary'));
}
async function log(r,signal){
  const d=await read('downloadLog',{page:r.page||1,query:r.query||'',order:r.order||''},signal);
  return stack(row(searchForm('查找作品、作者或文件名',r.query,query=>go('downloadLog',{query,order:r.order},true)),
    select('记录排序',[['','按时间'],['name','按名称']],r.order||'',order=>go('downloadLog',{query:r.query,order},true))),
    text('共 '+d.total+' 本'),d.items.length?d.items.map(e=>h('div','panel stack tight',
      brief(e.item,meta(when(e.time),e.mode,bytes(e.bytes)),tool('作品操作','more',()=>actions(e.item))),text(e.filename))):
      empty('没有下载记录'),morePage(d));
}
export async function downloads(r,opts,signal){
  if(r.view==='downloadLog')return log(r,signal);
  if(r.view==='naming')return naming(signal);
  const diagnose=r.view==='diagnostics';
  let last,signature='';
  const root=h('div','stack');
  async function load(){
    if(!drawer.open&&!document.hidden&&!root.contains(document.activeElement)||!last){
      const d=await read(diagnose?'diagnostics':'queue',{page:r.page||1},signal);
      still(signal);
      const hash=JSON.stringify(d);
      if(hash!==signature){
        if(diagnose)root.replaceChildren(stack(text(d.hint,'hint'),d.recover&&button('尝试续传',()=>transfer('recover'),'refresh','primary'),
          d.items.length?d.items.map(t=>text(t,'copy panel')):empty('暂无下载诊断记录','','','activity'),
          button('更新诊断',()=>reload(),'refresh','outline')));
        else{
          preservePosition(()=>root.replaceChildren(...queueContent(d).children));
          ui.state.counts.queue=d.total;ui.state.counts.selected=d.selected;ui.refreshChrome();
        }
        signature=hash;last=d;
      }
    }
    later(load,last?.queueBusy||last?.preparingNames||diagnose?2000:7000);
  }
  await load();return diagnose?root:stack(destination(),root);
}
