import {ui,$,h,tool,button,icon,text,row,line,stack,group,field,wrap,select,input,check,menuItem,segmented,title,empty,
  fmt,bytes,toast,confirmAction,closeSheet,sheet,go,reload,read,api,still,searchForm,syncState,loadPref,savePref,brand} from './ui.js';
import {resume} from './books.js';
import {organizeGroups,importIds,importFile} from './shelf.js';
import {devicePreferences,readerSettings} from './reader.js';

function disconnect(){
  confirmAction('断开此设备','将撤销当前配对和设备信任。再次连接需要新配对码，已存到手机的书会保留。','断开配对',ui.logout,true);
}
function me(){
  const s=ui.state,c=s.counts;
  const stat=(label,value,view,glyph)=>h('button',{type:'button',onclick:()=>go(view)},icon(glyph,21),
    h('b','',fmt(value)),h('small','',label));
  return h('div','account stack',
    h('div','panel device',line(row(h('span','device-icon',icon('desktop',24)),h('div','grow',
      h('strong','',s.demo?'演示书库':s.offline?'离线书库':s.connected?'已连接账号':'访客模式'),
      text('NHShelf '+s.version+' · 局域网'),
      s.permanent?text('此设备已永久信任'):s.trustedUntil&&text('此设备已信任至 '+new Date(s.trustedUntil).toLocaleDateString('zh-CN')))),tool('设置','settings',()=>go('settings'),'soft')),
      h('div','stats',stat('收藏',c.favorites,'favorites','heart'),stat('本地',c.local,'archive','folder'),
        stat('稍后阅读',c.later,'later','later'),stat('书签',c.bookmarks,'bookmarks','bookmark'))),
    resume(),h('div','account-grid',
      stack(title('阅读与整理'),group(
        menuItem('此设备书库','phone',()=>go('device'),'下载和导入'),
        menuItem('阅读历史','history',()=>go('history'),fmt(c.history)),menuItem('浏览记录','eye',()=>go('visits'),fmt(c.visits)),
        menuItem('我的分组','folder',()=>go('grouped'),fmt(s.groups.length)),menuItem('已选作品','select',()=>go('selected'),fmt(c.selected)),
        menuItem('下载记录','queue',()=>go('downloadLog')))),
      stack(title('关注与探索'),group(
        menuItem('关注更新','user',()=>go('following'),c.unread?c.unread+' 个未读':c.following+' 位'),
        menuItem('系列补全','layers',()=>go('completion'),c.missing?c.missing+' 本待补':''),
        menuItem('探索记录','sparkle',()=>go('exploreHistory')),menuItem('推荐偏好','sliders',()=>go('taste')))),
      stack(title('导入与设置'),group(menuItem('导入本地文件','upload',importFile,'上传到电脑'),
        menuItem('批量导入编号','plus',importIds),menuItem('设置','settings',()=>go('settings')),
        menuItem('断开此设备','exit',disconnect,'','danger')))));
}
const map={reader:'read',saved:'later',downloads:'queue',collection:'favorites',management:'settings',
  visitlog:'visits',index:'tags',advanced:'lookup',downloadlog:'downloadLog',mobile:'mine',random:'latest'};
async function bookmarks(signal){
  const d=await read('bookmarks',{},signal);
  const list=h('div','group');
  const remove=m=>confirmAction('移除书签','从电脑和所有已配对设备移除「'+m.name+'」？','移除',async()=>{
    await api('removeBookmark',{index:m.index,id:m.id,page:m.page,text:m.name});reload();
  },true);
  const entries=d.items.map(m=>{
    const view=map[m.view]||m.view,reader=view==='read';
    const open=()=>go(view,{id:m.id,page:m.page,query:m.query||m.filter||'',name:view==='tag'?m.caption:'',
      source:m.localCopy?'local':'',type:view==='tags'?m.caption||'tag':'',order:m.sort});
    return h('div','line saved-row',h('button',{class:'plain',type:'button',onclick:open},icon(reader?'book':'bookmark'),
      h('div','grow',h('strong','clamp',m.name),h('small','',reader?'第 '+m.page+' 页':view==='detail'?'作品详情':'第 '+m.page+' 页'))),
      tool('移除书签','trash',()=>remove(m),'subtle',19));
  });
  list.append(...entries);
  const box=input('在书签中查找','',{type:'search',oninput:e=>{
    const q=e.target.value.trim().toLowerCase();entries.forEach((el,i)=>el.hidden=!d.items[i].name.toLowerCase().includes(q));
  }});
  return d.items.length?stack(box,list):empty('还没有书签','可以在详情页和阅读器右上角添加书签，也可保存搜索结果页。',null,'bookmark');
}
async function settings(signal){
  const data=await read('settings',{},signal);still(signal);
  const set=async(view,args)=>{
    await api('setting',{view,...args});
    toast('已更新电脑端设置');await syncState(signal);
  };
  const toggle=(name,label,on,hint)=>check(label,on,on=>set(name,{on}),hint);
  const cacheSize=select('图片缓存上限',[128,256,512,1024,2048,4096,8192].map(n=>[n,n>=1024?n/1024+' GB':n+' MB']),
    data.diskMB,v=>set('disk',{level:+v}));
  const theme=select('外观',[['auto','跟随系统'],['light','浅色'],['dark','深色']],loadPref('theme','auto'),
    v=>{savePref('theme',v);ui.applyTheme();});
  const mode=select('列表显示',[['grid','网格'],['list','列表']],loadPref('layout',ui.state.listView?'list':'grid'),v=>savePref('layout',v));
  const network=h('div','stack',text('这些开关会影响桌面和全部已配对设备。'),
    group(data.network.map(entry=>check(entry.title,entry.on,on=>set('network',{name:entry.name,on})))));
  const pace=()=>{
    const gap=input('请求间隔',data.gap,{type:'number',inputmode:'numeric',min:4,max:300});
    const between=input('每本间隔',Math.max(15,data.between),{type:'number',inputmode:'numeric',min:15,max:3600});
    sheet('下载间隔',stack(data.demo&&data.between===0&&text('演示书库默认无需等待，保存后会采用填写的间隔。'),
      field('请求间隔（4–300 秒）',gap),field('每本间隔（15–3600 秒）',between),
      button('保存间隔',async()=>{
        if(!gap.checkValidity()||!between.checkValidity())throw new Error('请检查间隔范围。');
        await set('interval',{level:+gap.value,index:+between.value});reload();
      },'check','primary')));
  };
  const backup=()=>confirmAction('备份电脑书库','在电脑端保存一份资料快照。备份包含书库记录，不包含漫画原图。','创建备份',async()=>{
    await api('backup',{confirm:true});toast('已在电脑端创建备份');
  });
  const clear=()=>confirmAction('清理电脑缓存','清理图片与浏览数据缓存。书架、记录和已下载文件将继续保留。','清理缓存',async()=>{
    await set('clear',{confirm:true});reload();
  },true);
  const device=stack(title('此浏览器'),group(line(h('span','','外观'),theme),line(h('span','','书架显示'),mode),
    menuItem('阅读设置','book',()=>sheet('阅读设置',readerSettings(devicePreferences())))));
  const shared=stack(title('电脑端共用设置'),
    group(toggle('offline','离线模式',data.offline,'打开后会暂停联网任务，保留本地书库访问。'),
      toggle('resume','显示继续阅读',data.resumeShelf),toggle('autoLoad','自动加载下一页',data.autoLoad),
      menuItem('联网功能','wifi',()=>sheet('联网功能',network),data.network.filter(n=>n.on).length+' 项已开启')),
    group(toggle('autoResume','重启后恢复下载',data.autoResume),toggle('covers','在电脑书库显示封面',data.covers),
      toggle('cacheSamples','全库缓存时保存预览图',data.cacheSamples,'同时保存每本前 3 张内页缩略图。'),menuItem('下载间隔','later',pace,data.gap+' 秒 / '+data.between+' 秒'),
      menuItem('下载命名','edit',()=>go('naming'))));
  const disk=stack(title('电脑存储'),group(line(h('span','','图片缓存上限'),cacheSize),menuItem('清理缓存','trash',clear,bytes(data.usage)),
      menuItem('创建书库备份','copy',backup)),text('账号密钥、下载目录、备份恢复和局域网开关在电脑端管理。'));
  return h('div','settings-grid',stack(device,disk),stack(shared,group(menuItem('断开此设备','exit',disconnect,'','danger')),
    text('NHShelf '+ui.state.version+' · '+(data.demo?'演示书库':'已配对')+' · 仅在可信的局域网内使用。')));
}
export function profile(r,opts,signal){
  return r.view==='settings'?settings(signal):r.view==='bookmarks'?bookmarks(signal):me();
}
