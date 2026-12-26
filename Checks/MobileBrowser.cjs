/* Local, offline browser integration checks. Both the desktop and the site
 * session are disposable. No API keys, real browser profiles or LAN listener. */
'use strict';
const pw=require('playwright'),fs=require('node:fs'),path=require('node:path');
const service=require('./TestDesktop.cjs');
const assert=require('node:assert/strict');
const output=path.resolve(process.env.NHSHELF_MOBILE_OUTPUT||'verification/screens');
const engines=process.argv.filter(v=>['chrome','webkit'].includes(v));
if(!engines.length)engines.push('chrome','webkit');
const quick=process.argv.includes('--quick'),report=[];
const shotFile=name=>path.join(output,'mobile-'+name+'.png');
let count=0,currentPage;
fs.mkdirSync(output,{recursive:true});
function check(result,name){
  assert.ok(result,name);console.log('PASS',++count,name);report.push(name);
}
async function open(browser,engine,width,height,scale=2){
  const context=await browser.newContext({viewport:{width,height},screen:{width,height},deviceScaleFactor:scale,isMobile:true,
    hasTouch:true,locale:'zh-CN',timezoneId:'Asia/Singapore',colorScheme:'light',reducedMotion:'reduce',acceptDownloads:true});
  const page=await context.newPage();currentPage=page;
  page.setDefaultTimeout(11000);
  const errors=[];
  page.errors=errors;
  page.on('pageerror',e=>{console.error('[pageerror]',e);errors.push(String(e));});
  page.on('response',async r=>{
    const u=new URL(r.url());
    if(r.status()>=400&&r.status()!==401){
      console.error('[HTTP]',r.status(),u.pathname,await r.text().catch(()=>''));
      errors.push('HTTP '+r.status()+' '+u.pathname);
    }
  });
  page.on('console',m=>{if(m.type()==='error'&&!/401|Unauthorized/i.test(m.text()))console.log('[console]',m.text());});
  return page;
}
const by=(p,l)=>p.getByRole('button',{name:l,exact:true}).filter({visible:true}).first();
const tap=(p,l)=>by(p,l).tap();
const show=(p,sel)=>p.locator(sel).first().waitFor({state:'visible'});
const text=(p,label)=>p.getByText(label,{exact:true}).filter({visible:true}).first().waitFor();
const settle=async p=>{
  await p.waitForFunction(()=>!document.querySelector('.page > .loading')&&Array.from(document.querySelectorAll('.art img')).every(img=>{
    const b=img.getBoundingClientRect();
    const clip=img.closest('.page,.sheet-body')?.getBoundingClientRect();
    const row=img.closest('.horizontal')?.getBoundingClientRect();
    return b.top>=Math.min(innerHeight,clip?.bottom??innerHeight)||b.bottom<=Math.max(0,clip?.top??0)||
      b.left>=Math.min(innerWidth,row?.right??innerWidth)||b.right<=Math.max(0,row?.left??0)||!b.width||img.classList.contains('broken')||
      (img.hasAttribute('src')&&img.complete);
  })).catch(async error=>{
    console.error('Pending images',await p.evaluate(()=>Array.from(document.querySelectorAll('.art img:not(.ready,.broken)')).slice(0,6)
      .map(i=>({image:i.getBoundingClientRect().toJSON(),row:i.closest('.horizontal')?.getBoundingClientRect().toJSON(),
        clip:i.closest('.page,.sheet-body')?.getBoundingClientRect().toJSON(),src:i.hasAttribute('src')}))));
    throw error;
  });
  await p.evaluate(()=>document.fonts.ready);
};
async function snap(p,name){
  await settle(p);
  await p.screenshot({path:shotFile(name),scale:'css',animations:'disabled'});
}
async function geometry(p,label){
  await settle(p);
  const details=await p.evaluate(()=>{
    const result=[];
    const html=document.documentElement;
    if(html.scrollWidth>innerWidth+1)result.push({scroll:html.scrollWidth,innerWidth});
    if(window.visualViewport.scale<.99)result.push({zoom:window.visualViewport.scale});
    for(const el of document.querySelectorAll('.app-bar,.main-nav,.page,.reader-root,.reading-foot,.reading-top,dialog[open],.book-grid,.pair-form,.detail-controls,.task,.panel,.sheet-body')){
      const b=el.getBoundingClientRect();
      if(b.width&&(b.left<-.5||b.right>innerWidth+.5||el.scrollWidth>el.clientWidth+2))
        result.push({e:el.className,x:b.left,right:b.right,width:el.scrollWidth,expected:el.clientWidth});
    }
    return result;
  });
  check(!details.length,label+' fit '+(details.length?JSON.stringify(details):''));
}
async function home(p){
  await show(p,'.open-book .art img.ready');
  await settle(p);
}
const waitForBody=(p,word)=>p.waitForFunction(q=>document.body.innerText.includes(q),word);
const noToast=async p=>p.locator('#notice.visible').waitFor({state:'hidden'});
const phone=(p,w=440,h=956)=>p.setViewportSize({width:w,height:h});
const nav=(p,name)=>p.locator('.main-nav').getByRole('button',{name,exact:true}).tap();
const modal=(p,name)=>p.locator('#drawer').getByRole('button',{name,exact:true}).tap();
const goBack=async p=>{await p.goBack();await settle(p);};
async function fitSafe(p,top,right,bottom,left){
  await p.evaluate(values=>{
    ['sat','sar','sab','sal'].forEach((key,i)=>document.documentElement.style.setProperty('--'+key,values[i]+'px'));
  },[top,right,bottom,left]);
}
async function checkDock(p,engine){
  const title=p.locator('.offer-info h2');
  const original=await title.textContent();
  await title.evaluate(el=>el.textContent+=' · 带有特别长的标题和额外信息'.repeat(24));
  for(const [w,h,top,right,bottom,left] of [[320,510,25,0,22,0],[375,667,22,0,24,0],[390,844,47,0,34,0],[440,956,62,0,34,0],
    [568,320,0,0,16,0],[690,390,0,40,21,40],[956,390,0,62,21,62],[820,1180,24,0,20,0],[1180,820,24,0,20,0]]){
    await phone(p,w,h);await fitSafe(p,top,right,bottom,left);
    await geometry(p,engine+' explore '+w+'x'+h);
    const problems=await p.evaluate(async insets=>{
      const rect=sel=>document.querySelector(sel).getBoundingClientRect();
      const errors=[],page=document.querySelector('.page');
      const bounds=()=>['.app-bar','.main-nav','.action-dock'].map(s=>[rect(s).top,rect(s).bottom,rect(s).left]);
      const base=JSON.stringify(bounds());
      for(const position of [0,page.scrollHeight,0]){
        page.scrollTop=position;
        await new Promise(requestAnimationFrame);
        if(JSON.stringify(bounds())!==base||window.scrollY!==0)errors.push('moved chrome');
        const dock=rect('.action-dock'),nav=rect('.main-nav');
        if(rect('.page').height<128||rect('.page').bottom>dock.top+.5||dock.bottom>innerHeight+.5||
          nav.width>innerWidth/2&&dock.bottom>nav.top+.5||nav.width<innerWidth/2&&dock.left<nav.right-.5)errors.push('overlap');
        const buttons=[...document.querySelectorAll('.action-dock button')];
        if(buttons.length!==7)errors.push('controls');
        for(const btn of buttons){
          const b=btn.getBoundingClientRect();
          if(b.top<insets[0]||b.bottom>innerHeight-insets[2]+.5||b.left<insets[3]-.5||b.right>innerWidth-insets[1]+.5||
              b.height<43.9||b.width<43.9||!btn.contains(document.elementFromPoint(b.x+b.width/2,b.y+b.height/2)))errors.push(btn.innerText);
        }
      }
      return errors;
    },[top,right,bottom,left]);
    check(!problems.length,'fixed toolbar, navigation and seven reachable explore actions at '+w+'×'+h+' '+problems.join(','));
  }
  await title.evaluate((el,value)=>el.textContent=value,original);
  for(const [w,h,side,bottom] of [[690,390,40,21],[568,320,0,16]]){
    await phone(p,w,h);await fitSafe(p,0,side,bottom,side);
    await p.locator('.page').evaluate(page=>page.scrollTop=0);
    await snap(p,engine+'-explore-landscape'+(w===568?'':'-wide'));
    check(await p.evaluate(()=>{
      const y=document.querySelector('.page').getBoundingClientRect().bottom;
      const art=document.querySelector('.offer-image').getBoundingClientRect();
      const title=document.querySelector('.offer-info h2').getBoundingClientRect();
      return art.top+Math.min(90,art.height*.8)<y&&title.top+20<y;
    }),engine+' landscape opens with visible artwork and title at '+w+'×'+h);
  }
  await phone(p);await fitSafe(p,62,0,34,0);
  await snap(p,engine+'-explore-safe');
  await fitSafe(p,0,0,0,0);
}
async function checkReader(p,engine){
  await phone(p);
  await fitSafe(p,62,0,34,0);
  const pages=[];
  const record=req=>{
    const m=new URL(req.url()).pathname.match(/\/page\/(\d+)$/);
    if(m)pages.push(+m[1]);
  };
  p.on('request',record);
  await p.locator('.resume-card').first().tap();
  await show(p,'[data-page="4"] [data-number="4"] img');
  await geometry(p,'iPhone safe insets');
  const waitForPages=async numbers=>{
    for(let i=0;i<100&&!numbers.every(n=>pages.includes(n));i++)await p.waitForTimeout(50);
    check(numbers.every(n=>pages.includes(n)),engine+' preloaded '+numbers+' (requested '+pages+')');
  };
  await waitForPages([2,3,4,5,6]);
  check(pages[0]===4&&!pages.includes(1)&&!pages.includes(7),engine+' visible page first and default two on each side');
  await tap(p,'阅读设置');await modal(p,'3 页');await modal(p,'完成');
  await waitForPages([1,7]);
  await tap(p,'阅读设置');await modal(p,'1 页');await modal(p,'完成');
  await p.evaluate(()=>window.recentImage=document.querySelector('[data-number="4"] img'));
  for(const n of [5,6,7,6,5,4]){
    await tap(p,n>Number(await p.locator('.reader-root').getAttribute('data-page'))?'下一页':'上一页');
    await show(p,'[data-number="'+n+'"] img');
  }
  check(pages.filter(n=>n===4).length===1&&await p.evaluate(()=>window.recentImage===document.querySelector('[data-number="4"] img')&&localStorage.getItem('nhs.preloadPages')==='1'),engine+' fast backtracking reuses the displayed image outside one-page window');
  p.off('request',record);
  await p.touchscreen.tap(220,500);
  await show(p,'.reader-root.hidden-tools');
  await p.touchscreen.tap(415,460);
  await show(p,'[data-page="5"] [data-number="5"] img');
  await p.touchscreen.tap(220,500);
  await tap(p,'页码');
  await p.evaluate(()=>{
    const v=window.visualViewport;
    Object.defineProperty(v,'height',{value:535,configurable:true});
    v.dispatchEvent(new Event('resize'));
  });
  check(await p.locator('#drawer').evaluate(el=>el.getBoundingClientRect().bottom<=536),'keyboard viewport leaves jump actions visible');
  await p.evaluate(()=>{delete visualViewport.height;visualViewport.dispatchEvent(new Event('resize'));});
  await p.getByLabel('输入页码').fill('8');await modal(p,'跳转');
  await show(p,'[data-page="8"] [data-number="8"] img');
  await fitSafe(p,0,62,21,62);await phone(p,956,390);
  await show(p,'[data-mode="spread"] [data-number="9"] img');
  await geometry(p,'landscape shortened browser with safe areas');
  await snap(p,engine+'-landscape-read');
  check(await p.locator('.page-image img').count()===2,'orientation keeps page 8 and forms spread');
  await tap(p,'下一页');await show(p,'[data-page="10"] [data-number="10"] img');
  await tap(p,'阅读设置');await modal(p,'右起');
  await show(p,'#drawer [aria-label="右起"][aria-pressed="true"]');
  check(await p.locator('.page-image').first().getAttribute('data-number')==='11','right-to-left ordering');
  await modal(p,'条漫');await modal(p,'完成');
  await show(p,'[data-mode="strip"] [data-number="10"] img');
  await fitSafe(p,0,0,0,0);await phone(p,440,768);
  await p.waitForFunction(()=>document.querySelector('.page-image')?.clientWidth===440);
  await p.locator('.reading-stage').evaluate(el=>el.scrollBy(0,620));
  await show(p,'.reader-root[data-page="11"] [data-number="11"] img');
  await tap(p,'页码');await p.getByLabel('输入页码').fill('20');await modal(p,'跳转');
  await show(p,'[data-page="20"] [data-number="20"] img');
  check(await p.locator('.page-image').count()<7,'strip virtualization bounds number of decoded pages');
  await tap(p,'页面预览');await modal(p,'第 16 页');await show(p,'[data-number="16"] img');
  await tap(p,'阅读设置');await modal(p,'左起');
  await p.locator('#drawer').getByRole('group',{name:'阅读模式',exact:true}).getByRole('button',{name:'自动',exact:true}).tap();
  await modal(p,'完成');
  await show(p,'[data-mode="single"] [data-number="16"] img');
  await tap(p,'保存页码书签');await by(p,'移除页码书签').waitFor();
  await tap(p,'返回');await home(p);
  check((await p.locator('.resume-card').first().innerText()).includes('16 / 22'),'progress reflects visible page only');
  await phone(p);
}
async function tabletPair(browser,server,engine){
  const t=await open(browser,engine,820,1180,2);
  const qr=await server.pair();
  await t.goto(qr.scan);await home(t);
  check(t.url()===qr.url,'scan consumed and URL fragment erased');
  check((await t.locator('.resume-card').first().innerText()).includes('16 / 22'),'second browser resumes phone position');
  for(const [w,h,cols] of [[820,1180,4],[1180,820,5],[1024,1366,5],[1366,1024,6],[440,720,2],[375,590,2]]){
    await phone(t,w,h);await t.locator('.page').evaluate(el=>el.scrollTop=0);
    if([820,1180,1024,1366].includes(w))await snap(t,engine+'-tablet-'+w);
    const actual=await t.locator('.book-grid').evaluate(el=>getComputedStyle(el).gridTemplateColumns.split(' ').length);
    check(actual===cols,engine+' '+w+'x'+h+' grid '+actual+' columns');
  }
  await phone(t,1180,820);
  await t.locator('.resume-card').first().tap();
  await show(t,'.reader-root[data-mode="spread"] [data-number="17"] img');
  await snap(t,engine+'-tablet-reader');
  await geometry(t,'tablet reader');
  await tap(t,'阅读设置');await modal(t,'单页');await modal(t,'完成');
  await show(t,'.reader-root[data-mode="single"] [data-number="16"] img');
  await tap(t,'返回');await home(t);
  await t.reload();await home(t);
  check(!t.errors.length,'paired tablet reload, no page errors');return t;
}
async function lookAround(p,engine){
  await tap(p,'今日热门');await home(p);
  check(await p.locator('.open-book').count()===12,'hot list');
  await tap(p,'列表视图');await show(p,'.book-grid.list .open-book');await geometry(p,'list layout');
  await tap(p,'网格视图');await show(p,'.book-grid.grid .open-book');
  await tap(p,'分类');await show(p,'.dir-tag');
  await tap(p,'作者');await show(p,'.dir-tag .tool');
  await tap(p,'关注 studio echo');await by(p,'已关注 studio echo').waitFor();
  await tap(p,'studio echo');await home(p);await geometry(p,'author page');
  await tap(p,'搜索');await show(p,'.page input[type=search]');
  await p.locator('.page input[type=search]').fill('/g/820001/8/');
  await tap(p,'提交搜索');await show(p,'[data-mode=single] [data-number="8"] img');
  check(true,'link search opens exact page, tablet reading settings are separate');
  await tap(p,'返回');await tap(p,'高级搜索');
  await p.getByLabel('语言',{exact:true}).selectOption('chinese');
  await p.getByLabel('最少页数').fill('22');
  await modal(p,'开始搜索');await home(p);
  await geometry(p,'search results');
  const langs=await p.locator('.book-grid .lang').allTextContents();
  check(langs.length>0&&langs.every(s=>s==='中文'),'advanced query applied');
  await tap(p,'列表操作');await modal(p,'保存当前页为书签');
  await p.locator('.book-grid .more').first().tap();
  const opened=p.context().waitForEvent('page');
  await p.getByRole('link',{name:'在新标签页打开'}).tap();
  const other=await opened;
  await show(other,'.detail-controls');await other.close();await p.bringToFront();
  check(true,'independent gallery tab uses the same paired browser');
  await modal(p,'快速预览');await show(p,'#drawer .thumb img.ready');
  await geometry(p,'preview sheet');await modal(p,'关闭');
  await nav(p,'发现');await home(p);
  await p.locator('[data-book="820001"] .open-book').tap();await show(p,'.detail-controls');
  await p.locator('.detail-buttons').getByRole('button',{name:'收藏',exact:true}).tap();
  await by(p,'已收藏').waitFor();
  await tap(p,'已收藏');await modal(p,'取消收藏');await show(p,'.detail-buttons [aria-label="收藏"]');
  await tap(p,'稍后阅读');await by(p,'已加入').waitFor();
  await tap(p,'分组');await p.getByLabel('新分组名称').fill('手机分组');
  await modal(p,'新建');await by(p,'手机分组').waitFor();
  await tap(p,'手机分组');await home(p);
  check(await p.locator('.open-book').count()===1,'new group, website favorite, later');
  await tap(p,'返回');await show(p,'.detail-controls');
  await tap(p,'评论');await waitForBody(p,'评论');
  await show(p,'article.panel');await geometry(p,'comments');
  await tap(p,'返回');await show(p,'.detail-controls');
  await tap(p,'相似作品');await show(p,'.book-grid');await tap(p,'查看全部相似作品');await home(p);
  check(true,'comments and related galleries');
}
async function deep(p,server,engine,browser){
  await checkReader(p,engine);
  const tablet=await tabletPair(browser,server,engine);currentPage=p;
  await lookAround(p,engine);
  await moreTests(p,tablet,server,engine);
}
async function shelfTests(p,t,engine){
  await nav(p,'书架');await show(p,'.shelf-tools');
  await show(p,'.book-grid .open-book');await geometry(p,'desktop favorites on phone');
  await tap(p,'筛选书架');await show(p,'#drawer select');
  await p.getByLabel('阅读进度',{exact:true}).selectOption('2');
  await modal(p,'保存条件');await p.getByLabel('筛选名称').fill('有进度');
  await modal(p,'保存并应用');await show(p,'.shelf-tools [aria-label="更改筛选"]');
  await tap(p,'更改筛选');await show(p,'#drawer [aria-label="有进度"]');await geometry(p,'advanced filters');
  await modal(p,'重置');await show(p,'.shelf-tools [aria-label="筛选书架"]');
  await tap(p,'稍后读');await show(p,'[data-book="820001"]');
  await tap(p,'历史');await show(p,'[aria-label="全部浏览"]');
  await tap(p,'全部浏览');await show(p,'.book-grid .open-book');
  await tap(p,'分组');await show(p,'[aria-label="手机分组"]');
  await tap(p,'手机分组');await show(p,'[data-book="820001"]');
  check(true,'saved filters, visits, later, grouped books');
  await tap(p,'已选作品');await tap(p,'导入编号');
  await p.getByLabel('作品编号或链接').fill('#820003 /g/820009/ 820009');
  await modal(p,'查看结果');await modal(p,'确认添加');
  await show(p,'[data-book="820003"]');await show(p,'[data-book="820009"]');
  await tap(p,'全部入队');await modal(p,'加入队列');await show(p,'.task');
  check(await p.locator('.task').count()===2,'deduplicate import and enqueue');
  await geometry(p,'download queue');await snap(p,engine+'-queue');
  await tap(p,'管理任务 2');await modal(p,'优先下载');
  await p.waitForFunction(()=>document.querySelector('.task')?.innerText.includes('820009'));
  await tap(p,'管理任务 1');await modal(p,'编辑文件名');
  await p.getByLabel('作者',{exact:true}).fill('移动书架');
  await p.getByLabel('作品名',{exact:true}).fill('示例作品');
  await modal(p,'保存');await waitForBody(p,'示例作品');
  await tap(p,'管理任务 1');await modal(p,'移出队列');await modal(p,'移除');
  await p.waitForFunction(()=>document.querySelectorAll('.task').length===1);
  await tap(p,'下载管理');await modal(p,'下载命名');await show(p,'[aria-label="作者别名"]');
  await geometry(p,'naming');await tap(p,'保存命名设置');
  await show(p,'.task');await tap(p,'开始下载');await modal(p,'开始下载');
  await p.waitForFunction(()=>document.body.innerText.includes('队列空空如也'),undefined,{timeout:30000});
  await tap(p,'下载记录');await show(p,'.book-line');await geometry(p,'transfer log');
  await p.locator('.brief').first().tap();await show(p,'.detail-controls');
  const file=p.waitForEvent('download');
  await p.getByRole('link',{name:'另存 CBZ 文件'}).tap();
  const dl=await file;
  const cbz=fs.readFileSync(await dl.path());
  check(cbz.readUInt32LE(0)===0x04034b50&&cbz.readUInt16LE(cbz.length-12)===22,'browser downloads 22 page CBZ');
  await nav(t,'书架');await tap(t,'本地');await show(t,'[data-book="820003"]');
  await t.locator('[data-book="820003"] .open-book').tap();await show(t,'.detail-controls');
  await t.locator('.thumb').nth(5).tap();await show(t,'[data-number="6"] img');
  await t.waitForFunction(()=>document.querySelector('[data-number="6"] img')?.naturalWidth>0);
  const localPage=new URL(await t.locator('[data-number="6"] img').getAttribute('src'),t.url());
  check(localPage.origin===new URL(t.url()).origin&&localPage.pathname==='/media/820003/local/6'&&localPage.searchParams.get('display')==='auto',
    'second device decodes local desktop copy at automatic display quality');
  await tap(t,'返回');await show(t,'.detail-controls');
  await nav(p,'我的');await tap(p,'导入本地文件');
  await p.locator('input[type=file]').setInputFiles({name:'来自浏览器.cbz',mimeType:'application/vnd.comicbook+zip',buffer:cbz});
  await modal(p,'导入到电脑');await show(p,'.detail-controls');
  await p.getByRole('link',{name:'另存 CBZ 文件'}).waitFor();
  check(true,'CBZ selected by browser, imported on desktop');
  await nav(p,'我的');await tap(p,'导入本地文件');
  await p.locator('input[type=file]').setInputFiles(['副本一.cbz','副本二.zip'].map(name=>({name,mimeType:'application/zip',buffer:cbz})));
  await modal(p,'导入到电脑');await show(p,'.book-grid [data-book="820003"]');
  check(await p.locator('.book-grid .book-card').count()===2,'multiple uploads skip duplicates, preserve earlier local copies');
  await nav(p,'我的');await show(p,'.account');
  await geometry(p,'profile');await snap(p,engine+'-mine');
  await p.locator('.stats button').nth(3).tap();await show(p,'.saved-row');
  check(await p.locator('.saved-row').count()>=3,'shared bookmarks persisted');
  await p.locator('.saved-row .tool').first().tap();await modal(p,'移除');
  await show(p,'.saved-row');await nav(p,'我的');
}
async function readerRetention(p,t){
  await nav(t,'发现');await home(t);
  await t.locator('.book-grid [data-book="820001"] .open-book').tap();
  await show(t,'.detail-controls');await t.locator('.thumb').nth(1).tap();
  await show(t,'.reader-root[data-mode="single"] [data-number="2"] img');
  await t.waitForFunction(()=>history.state?.book?.page===2);
  // Use the two live paired profiles to exercise the same API as the tabs.
  const manyBooks=async otherDevice=>{
    const {api}=await import(document.querySelector('script[type=module]').src);
    for(let id=820004;id<820028;id++){
      await api(otherDevice&&id>=820020?'read':'preview',{id});
    }
    return true;
  };
  await p.evaluate(manyBooks,true);
  const available=async n=>(await fetch('/media/820001/page/'+n)).ok;
  check(await t.evaluate(available,12),'tablet reader survives 24 phone previews and reads');
  await t.evaluate(manyBooks,false);
  check(await t.evaluate(available,13),'tablet reader survives 24 previews in its own session');
  // Rapid page changes used to hit WebKit's history limit and interrupt saves.
  await t.evaluate(async()=>{
    const {ui}=await import(document.querySelector('script[type=module]').src);
    for(let n=0;n<150;n++)ui.updateRoute({page:n%64+1});
  });
  await t.waitForFunction(()=>history.state?.book?.page===22);
  check(true,'150 rapid page updates retain final locator');
  await tap(t,'页码');await t.getByLabel('输入页码').fill('13');await modal(t,'跳转');
  await show(t,'[data-page="13"] [data-number="13"] img');
  await tap(t,'返回');await show(t,'.detail-controls');
  await waitForBody(t,'续读 · 第 13 页');
  check(true,'tablet progress committed after sustained browsing');
}
async function moreTests(p,t,server,engine){
  await shelfTests(p,t,engine);
  await trackTests(p,t,engine);
  await settingsTests(p,t,engine);
  await readerRetention(p,t);
  await server.revoke();
  await p.reload();await show(p,'.pin');
  await t.reload();await show(t,'.pin');
  check(true,'desktop revocation locks both devices');
  const renewed=await server.pair();
  await p.goto(renewed.scan);await home(p);
  await nav(p,'我的');await tap(p,'断开此设备');await modal(p,'断开配对');await show(p,'.pin');
  await p.reload();await show(p,'.pin');
  check(true,'browser sign-out persists after reload');
  check(!p.errors.length&&!t.errors.length,'two paired profiles without errors');
}
async function trackTests(p,t,engine){
  await tap(p,'关注更新');await show(p,'.watch-block');await geometry(p,'following');
  const rail=p.locator('.watch-block .horizontal').first();
  if(await rail.count()){
    const last=rail.locator('.art img').last();
    await last.scrollIntoViewIfNeeded();
    await settle(p);
    check(await last.evaluate(img=>img.complete&&img.naturalWidth>0),engine+' end of horizontal author list renders after scrolling');
  }
  await tap(p,'检查更新');await by(p,'检查更新').waitFor();
  await nav(p,'发现');await home(p);
  await p.locator('[data-book="820003"] .open-book').tap();await tap(p,'同系列');
  await show(p,'.page article.panel,.page .panel .brief');await geometry(p,'series');
  await snap(p,engine+'-series');
  await tap(p,'可补全');await show(p,'.page .panel .brief');
  await tap(p,'系列操作');await modal(p,'关闭');
  await tap(p,'选择可补全作品');await modal(p,'加入清单');
  await show(p,'.selection-tool .count-tag:not(:empty)');
  await nav(p,'我的');await tap(p,'系列补全');
  await show(p,'.page .segments');await geometry(p,'completion');
  check(true,'follow, inspect series, batch selection and overview');
  await nav(p,'探索');await tap(p,'推荐偏好');
  await p.getByLabel('每轮数量').selectOption('6');await p.getByLabel('推荐语言').selectOption('4');
  await p.getByLabel('排除的标签或作者').fill('artist:样例');
  await tap(p,'从作者和标签中选择');await modal(p,'作者');await modal(p,'tide press');
  await modal(p,'完成');
  check((await p.getByLabel('排除的标签或作者').inputValue()).includes('artist:tide press'),'named author exclusion picker');
  await p.getByLabel('排除的标签或作者').fill('artist:样例');await tap(p,'保存推荐偏好');
  await show(p,'.offer-info');await geometry(p,'explore');await noToast(p);await snap(p,engine+'-explore');
  await checkDock(p,engine);
  const id=await p.locator('.offer-info h2').textContent();
  await tap(p,'喜欢');await by(p,'已喜欢').waitFor();
  await p.locator('.action-dock').getByRole('button',{name:'其他版本',exact:true}).tap();
  await by(p,'撤销版本标记').waitFor();await tap(p,'撤销版本标记');
  await by(p,'其他版本').waitFor();
  await tap(p,'下一本');await p.waitForFunction(s=>document.querySelector('.offer-info h2')?.textContent!==s,id);
  await tap(p,'上一本');await p.waitForFunction(s=>document.querySelector('.offer-info h2')?.textContent===s,id);
  await tap(p,'探索记录');await tap(p,'喜欢');await show(p,'.brief');
  await tap(p,'撤销标记');await show(p,'.empty');
  check(true,'taste settings, feedback, next/back and undo');
}
async function settingsTests(p,t,engine){
  await nav(p,'我的');await tap(p,'设置');await show(p,'.settings-grid');
  await p.getByLabel('外观',{exact:true}).selectOption('dark');
  await p.waitForFunction(()=>document.documentElement.dataset.theme==='dark');
  check(await p.locator('link[rel="icon"]').getAttribute('href')==='/mark-dark.png' &&
    await p.locator('link[rel="apple-touch-icon"]').getAttribute('href')==='/mark-dark.png',
    'manual dark appearance updates the mobile tab and Home Screen artwork');
  await geometry(p,'shared settings');await snap(p,engine+'-settings');
  await tap(p,'联网功能');await show(p,'#drawer input[type=checkbox]');
  check(await p.locator('#drawer input[type=checkbox]').count()>10,'desktop network feature switches');
  await modal(p,'关闭');await tap(p,'下载间隔');await modal(p,'保存间隔');
  await p.locator('#drawer').waitFor({state:'hidden'});await show(p,'.settings-grid');
  await tap(p,'创建书库备份');await modal(p,'创建备份');
  await p.locator('#drawer').waitFor({state:'hidden'});
  await p.getByRole('switch',{name:'离线模式',exact:true}).tap();
  await p.waitForFunction(()=>document.querySelector('input[aria-label="离线模式"]')?.checked&&!document.querySelector('input[aria-label="离线模式"]')?.disabled);
  await t.reload();await show(t,'.detail-controls');
  check((await t.locator('.detail-overview').innerText()).includes('#820003'),'tablet reload restores active gallery');
  await nav(t,'书架');await tap(t,'本地');await show(t,'[data-book="820003"]');
  check(await t.locator('html').getAttribute('data-theme')==='light','theme remains local to phone');
  await p.reload();await show(p,'[data-book="820003"]');await snap(p,engine+'-offline');
  await p.locator('[data-book="820003"] .open-book').tap();await show(p,'.detail-controls');
  await p.locator('.thumb').nth(2).tap();await show(p,'[data-number="3"] img');
  check((await p.locator('.page-image img').first().getAttribute('src')).includes('/local/'),'offline local reading');
  await p.waitForFunction(()=>history.state?.book?.page===3);
  await p.reload();await show(p,'[data-page="3"] [data-number="3"] img');
  check(!new URL(p.url()).hash&&!new URL(p.url()).search,'browser reload restores reader without exposing page URL');
  await tap(p,'返回');await show(p,'.detail-controls');
  await nav(p,'我的');await tap(p,'设置');
  await p.getByRole('switch',{name:'离线模式',exact:true}).tap();
  await p.waitForFunction(()=>!document.querySelector('input[aria-label="离线模式"]')?.checked&&!document.querySelector('input[aria-label="离线模式"]')?.disabled);
  await nav(p,'发现');await home(p);await snap(p,engine+'-dark');
  await p.locator('.page').evaluate(el=>el.scrollTop=el.scrollHeight);
  await show(p,'[data-book="820025"]');await p.locator('[data-book="820025"] .open-book').tap();
  await show(p,'.detail-controls');await tap(p,'返回');await show(p,'[data-book="820025"]');
  check(await p.locator('.page').evaluate(el=>el.scrollTop>1800),'automatic next page and scroll restoration');
  for(const [w,h] of [[320,522],[375,724],[440,850],[507,800],[674,820],[820,1060],[956,350],[1024,1280],[1180,700],[1366,925]]){
    await phone(p,w,h);
    if(w===956)await fitSafe(p,0,62,21,62);else await fitSafe(p,0,0,0,0);
    await nav(p,'我的');await show(p,'.account');
    await geometry(p,engine+' profile '+w);
    await p.locator('.account').getByRole('button',{name:'设置',exact:true}).first().tap();await show(p,'.settings-grid');
    await geometry(p,engine+' settings '+w);
    await nav(p,'书架');await show(p,'.shelf-tools');await geometry(p,engine+' favorites '+w);
    await tap(p,'筛选书架');await show(p,'#drawer .sheet-body');await geometry(p,engine+' filters '+w);await modal(p,'关闭');
  }
  await phone(p);await nav(p,'发现');await home(p);
}
async function mobileUpdates(engine,browser){
  const server=await service();
  try{
    const p=await open(browser,engine,375,748,2);
    await p.goto(server.start.scan);await home(p);
    const tools={check,by,tap,show,home,nav,modal,geometry,snap,waitForBody,settle,phone,stopHost:server.close};
    await require('./MobileUpdates.cjs')(p,engine,tools);
    check(!p.errors.length,engine+' updates clean browser console');
    await p.context().close();
  }finally{assert.equal(await server.close(),0);}
}
async function run(engine){
  const server=await service();let browser;
  try{
    browser=engine==='chrome'?await pw.chromium.launch({channel:'chrome',headless:true}):await pw.webkit.launch({headless:true});
    console.log('Browser',engine,browser.version());report.push(engine+' '+browser.version());
    if(process.argv.includes('--trust')||!quick&&!process.argv.includes('--dock')&&!process.argv.includes('--plus')){
      const temporary=await service();
      try{await require('./LanTrust.cjs')({server:temporary,browser,engine,check,show,tap,modal,nav,shotFile});}
      finally{assert.equal(await temporary.close(),0);}
      if(process.argv.includes('--trust'))return;
    }
    if(!quick&&!process.argv.includes('--dock'))await mobileUpdates(engine,browser);
    if(process.argv.includes('--plus'))return;
    const p=await open(browser,engine,440,956,3);
    const root=server.start.url;
    await p.goto(root);
    await show(p,'.pin');await geometry(p,engine+' 440x956 pair');await snap(p,engine+'-pair');
    await p.locator('.pin').fill(server.start.code);
    await tap(p,'连接书架');await home(p);
    check(await p.locator('.book-grid .open-book').count()>=24,'manual pairing, current catalog');
    if(process.argv.includes('--dock')){
      await nav(p,'探索');await show(p,'.offer-info');
      await p.waitForFunction(()=>!document.querySelector('[aria-label="停止生成"]'));
      await checkDock(p,engine);
      await p.context().close();return;
    }
    await snap(p,engine+'-phone');await geometry(p,engine+' 440x956 home');
    await p.locator('.book-grid .open-book').nth(2).tap();
    await show(p,'.detail-controls img.ready');await snap(p,engine+'-detail');
    await geometry(p,'book detail');
    await p.locator('.thumb').nth(2).tap();
    await show(p,'.reader-root[data-page="3"] .page-image img');
    await snap(p,engine+'-read');await geometry(p,'single page');
    await tap(p,'下一页');await show(p,'[data-number="4"] img');
    await tap(p,'保存页码书签');await by(p,'移除页码书签').waitFor();
    await tap(p,'返回');await show(p,'.detail-controls');
    await p.waitForFunction(()=>document.body.innerText.includes('续读 · 第 4 页'));
    check(true,'loaded page committed on exit');
    await tap(p,'返回');await home(p);
    for(const [w,h] of [[956,440],[820,1180],[1180,820],[1024,1366],[1366,1024],[674,820],[507,770],[375,680],[320,540]]){
      await p.setViewportSize({width:w,height:h});
      await geometry(p,engine+' '+w+'x'+h+' catalog');
      if([956,820,1180,320].includes(w))await snap(p,engine+'-'+w);
    }
    check(!p.errors.length,engine+' clean browser console');
    if(!quick)await deep(p,server,engine,browser);
    currentPage=null;
  }catch(e){
    if(currentPage&&!currentPage.isClosed()){
      console.error((await currentPage.locator('body').innerText().catch(()=>'-')).substring(0,620));
      await currentPage.screenshot({path:shotFile(engine+'-failure'),scale:'css'}).catch(()=>{});
    }
    throw e;
  }finally{
    await browser?.close();
    assert.equal(await server.close(),0);
  }
}
(async()=>{
  for(const engine of engines)await run(engine);
  const tag=quick?'quick':engines.length>1?'full':engines.join('-');
  const target=process.env.NHSHELF_MOBILE_REPORT||path.join(output,'..','mobile-browser-'+tag+'.txt');
  fs.writeFileSync(target,'SUITE mobile-browser\n'+report.map(t=>t.trimEnd()).join('\n')+'\nOK '+count+' checks\n');
  console.log(count+' browser checks passed');
})().catch(e=>{console.error(e);process.exitCode=1;});
