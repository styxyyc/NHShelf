import {ui,h,text,button,line,wrap,stack,field,input,select,read,still,run,sheet,closeSheet,empty,storeItems,icon} from './ui.js';
import {cards,cover} from './books.js';

const languages=[['','全部语言'],...['中文','日文','英文','韩文','无文字','其他','未知'].map(l=>[l,l])];
const order=[['','原始顺序'],['long','页数从多到少'],['short','页数从少到多'],['popular','收藏数从多到少'],['title','按标题']];
const reading=[['','不限进度'],['new','未读'],['part','阅读中'],['end','已读完']];
const library=[['','不限状态'],['favorite','已收藏'],['notFavorite','未收藏'],['later','稍后阅读'],
  ['local','电脑已有'],['absent','电脑未下载'],['queued','已排队'],['picked','已选择']];
const words=s=>(s||'').toLowerCase().split(/[,，、\n]+/).map(x=>x.trim()).filter(Boolean);
const active=rule=>Object.values(rule||{}).some(x=>x!=null&&x!=='');
const needsLabels=r=>r.author||r.include||r.exclude;
function matches(book,f){
  const labels=book.labels;
  const title=(book.title+' '+(book.original||'')+' #'+book.id).toLowerCase();
  if(f.keyword&&!title.includes(f.keyword.toLowerCase()))return false;
  const language=labels?.language&&!labels.language.includes('未知')?labels.language:book.language||'未知';
  if(f.language==='其他'){
    if(/中文|日文|英文|韩文|无文字|未知/.test(language))return false;
  }else if(f.language&&!language.includes(f.language))return false;
  if(f.min&&book.pages<+f.min||f.max&&book.pages>+f.max||f.likes&&book.likes<+f.likes||f.ceiling&&book.likes>+f.ceiling)return false;
  if(f.status&&!({favorite:book.favorite,notFavorite:!book.favorite,later:book.later,local:book.local,
    absent:!book.local,queued:book.queued,picked:book.picked})[f.status])return false;
  if(f.progress&&(book.page>0?book.page>=book.pages?'end':'part':'new')!==f.progress)return false;
  if(f.author&&![book.artist,...(labels?.authors||[])].some(a=>a?.toLowerCase().includes(f.author.toLowerCase())))return false;
  const contains=word=>labels?.tags.some(t=>t.toLowerCase().includes(word));
  if(f.include&&!words(f.include).every(contains))return false;
  if(f.exclude&&(!labels?.complete||words(f.exclude).some(contains)))return false;
  return true;
}
function editor(rule,apply){
  const number=(key,label,min,max=20000)=>input(label,rule[key],{type:'number',min,max,inputmode:'numeric',placeholder:label});
  const lang=select('作品语言',languages,rule.language);
  const keyword=input('标题或编号',rule.keyword,{type:'search',maxlength:180,placeholder:'标题、原文或编号'});
  const author=input('筛选作者',rule.author,{maxlength:100,placeholder:'作者名'});
  const include=input('包含标签',rule.include,{maxlength:240,placeholder:'全部包含，逗号分隔'});
  const exclude=input('排除标签',rule.exclude,{maxlength:240,placeholder:'任一命中即排除'});
  const min=number('min','最少页数',1),max=number('max','最多页数',1);
  const likes=number('likes','最少收藏',0,2147483647),ceiling=number('ceiling','最多收藏',0,2147483647);
  const status=select('书库状态',library,rule.status);
  const progress=select('阅读状态',reading,rule.progress);
  const sort=select('已加载结果排序',order,rule.sort);
  const fields={keyword,language:lang,author,include,exclude,min,max,likes,ceiling,status,progress,sort};
  const warning=text('','warning');
  const submit=button('应用筛选',null,'check','primary',{type:'submit',form:'online-criteria'});
  const save=async()=>{
    const next=Object.fromEntries(Object.entries(fields).map(([k,el])=>[k,el.value.trim()]).filter(([,v])=>v!==''));
    if(next.min&&next.max&&+next.min>+next.max||next.likes&&next.ceiling&&+next.likes>+next.ceiling){
      warning.textContent='最大值不能小于最小值。';
      (next.min&&next.max&&+next.min>+next.max?max:ceiling).focus();
      return;
    }
    closeSheet();await apply(next);
  };
  const form=h('form',{id:'online-criteria',class:'stack online-form',onsubmit:e=>{e.preventDefault();run(submit,save);}},
    text('筛选已加载的作品。继续翻页时沿用条件，作者和标签按需批量补全。'),
    h('div','equal',field('作品语言',lang),field('结果排序',sort)),
    field('标题或编号',keyword),
    field('页数范围',h('div','filter-range',min,'至',max)),
    field('收藏数',h('div','filter-range',likes,'至',ceiling)),
    h('div','equal',field('书库状态',status),field('阅读状态',progress)),
    field('作者',author),field('包含标签',include),field('排除标签',exclude));
  form.addEventListener('input',()=>warning.textContent='');
  const body=sheet('详细筛选',form,'filter-drawer');
  body.after(h('div','apply-online',warning,
    h('div','equal',button('重置',()=>{closeSheet();return apply({});},'refresh','soft'),submit)));
}

// Keep a single set of card elements across paging, filtering and sorting.
// No detail or image requests for hidden cards when adding a filtered page.
export function onlineResults(r,initial,signal){
  const books=[],elements=new Map(),byId=new Set();
  const list=cards([]),summary=text(''),status=h('div','results-status'),tools=h('div','row tight');
  const bar=line(summary,tools);bar.classList.add('online-bar');
  const box=h('div','stack online-results',bar,status,list);
  let rule=r.refine||{},shown=[],ticket=0;
  function paint(){
    const enabled=active(rule);
    shown=enabled?books.filter(book=>matches(book,rule)):[...books];
    const compare={long:(a,b)=>b.pages-a.pages,short:(a,b)=>a.pages-b.pages,popular:(a,b)=>b.likes-a.likes,
      title:(a,b)=>a.title.localeCompare(b.title,'zh-CN',{numeric:true})}[rule.sort];
    if(compare)shown.sort(compare);
    summary.textContent=enabled?'符合 '+shown.length+' / '+books.length+' 本':'已加载 '+books.length+' 本';
    tools.replaceChildren(...[enabled&&button('清除',()=>change({}),'close','subtle'),
      button(enabled?'已筛选':'详细筛选',()=>editor(rule,change),'filter',enabled?'tinted':'soft')].filter(Boolean));
    status.replaceChildren();
    if(needsLabels(rule)&&books.some(b=>!b.labels?.complete))
      status.append(text('部分标签不完整。设置排除标签时会跳过这些作品。'));
    if(!shown.length)status.append(empty('本页没有匹配的作品','可清除条件或继续翻页。',button('清除条件',()=>change({}),'refresh','outline'),'filter'));
    const visible=new Set(shown.map(b=>b.id));
    for(const [id,el] of elements)if(!visible.has(id))el.remove();
    shown.forEach((book,index)=>{
      let el=elements.get(book.id);
      if(!el){el=cover(book,{view:r.view});elements.set(book.id,el);}
      if(list.children[index]!==el)list.insertBefore(el,list.children[index]||null);
    });
    list.hidden=!shown.length;
  }
  async function refresh(){
    const revision=++ticket;
    if(needsLabels(rule)){
      const pending=books.filter(b=>!b.labels);
      if(pending.length){
        status.replaceChildren(text('正在补全已加载作品的标签…'));
        try{
          for(let i=0;i<pending.length;i+=60){
            const batch=pending.slice(i,i+60);
            const {items}=await read('labels',{ids:batch.map(b=>b.id)},signal);
            if(revision!==ticket||signal.aborted)return;
            const map=new Map(items.map(l=>[l.id,l]));
            for(const b of batch)b.labels=map.get(b.id);
          }
        }catch(e){
          if(revision!==ticket||signal.aborted)return;
          status.replaceChildren(text(e.message,'warning'),wrap(button('重试补全',refresh,'refresh','outline'),
            button('清除条件',()=>change({}),'close','soft')));return;
        }
      }
    }
    if(!signal.aborted&&revision===ticket)paint();
  }
  async function change(next){
    rule=next;r.refine=rule;
    const y=bar.getBoundingClientRect().top-ui.page.getBoundingClientRect().top;
    if(y<0)ui.page.scrollTop+=y;
    await refresh();
  }
  function append(items){
    storeItems(items);
    for(const book of items)if(!byId.has(book.id)){byId.add(book.id);books.push(book);}
    return refresh();
  }
  const ready=append(initial);
  return {box,append,ready,shown:()=>shown,count:()=>books.length,filtered:()=>active(rule)};
}
