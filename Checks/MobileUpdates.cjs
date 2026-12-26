'use strict';
const fs=require('node:fs/promises');
module.exports=async function updates(p,engine,{check,by,tap,show,home,nav,modal,geometry,snap,waitForBody,settle,phone,stopHost}){
  await p.evaluate(()=>{
    const original=window.fetch;
    window.eventsForChecks=[];
    window.fetch=async function(path,opts){
      const message=typeof opts?.body==='string'?JSON.parse(opts.body):{};
      window.eventsForChecks.push([path,message.op,message.page||0]);
      if(window.breakPreview&&/\/cover\//.test(path))throw new TypeError('fixture offline');
      if(message.op==='favorite'){
        if(window.nextFailed){
          window.nextFailed=false;return new Response(JSON.stringify({error:'演示失败，已恢复'}));
        }
        if(window.holdSave)await new Promise(resolve=>window.savedForChecks=resolve);
      }
      if(message.op==='deviceBook'&&window.holdPlan)await new Promise(resolve=>window.gotPlan=resolve);
      if(message.op==='devicePage'&&message.page===2&&window.holdDownload){
        window.holdDownload=false;
        await new Promise((resolve,reject)=>opts.signal.addEventListener('abort',()=>reject(new DOMException('','AbortError'))));
      }
      return original.call(this,path,opts);
    };
    window.holdSave=true;
  });
  const heart='.book-grid [data-favorite="820001"]';
  const firstLoad=await p.evaluate(()=>({
    covers:performance.getEntriesByType('resource').filter(e=>/\/media\/\d+\/cover\//.test(e.name)).length,
    cards:document.querySelectorAll('.book-grid .book-card').length
  }));
  check(firstLoad.covers>0&&firstLoad.covers<firstLoad.cards,
    engine+' first view requests only nearby covers ('+firstLoad.covers+' requests, '+firstLoad.cards+' cards)');
  const distant=p.locator('.book-grid .book-card').nth(14).locator('img');
  await p.evaluate(()=>window.breakPreview=true);
  await distant.evaluate(img=>img.scrollIntoView({block:'center'}));
  await p.waitForFunction(()=>document.querySelector('.book-grid .book-card:nth-child(15) img.broken'));
  await p.evaluate(()=>{window.breakPreview=false;window.dispatchEvent(new Event('online'));});
  await show(p,'.book-grid .book-card:nth-child(15) img.ready');
  check(await distant.evaluate(img=>img.naturalWidth&&!img.classList.contains('broken')),engine+' visible cover recovers after network reconnect');
  await p.locator('.page').evaluate(page=>page.scrollTop=0);await settle(p);
  await tap(p,'详细筛选');
  await p.getByLabel('作品语言',{exact:true}).selectOption('中文');
  await p.getByLabel('最少页数',{exact:true}).fill('60');
  await p.getByLabel('最多页数',{exact:true}).fill('10');
  await modal(p,'应用筛选');await waitForBody(p,'最大值不能小于最小值');
  await p.getByLabel('最多页数',{exact:true}).fill('80');
  await p.getByLabel('最少收藏',{exact:true}).fill('1200');
  await p.getByLabel('筛选作者',{exact:true}).fill('studio echo');
  await p.getByLabel('包含标签',{exact:true}).fill('landscape, travel');
  await p.getByLabel('排除标签',{exact:true}).fill('architecture');
  await p.getByLabel('已加载结果排序',{exact:true}).selectOption('long');
  check(await p.evaluate(async()=>{
    const sheet=document.querySelector('#drawer .sheet-body'),footer=document.querySelector('#drawer .apply-online');
    const pos=footer.getBoundingClientRect().top;
    for(const y of [0,sheet.scrollHeight,0]){
      sheet.scrollTop=y;await new Promise(requestAnimationFrame);
      if(footer.getBoundingClientRect().top!==pos||sheet.getBoundingClientRect().bottom>pos+.5)return false;
    }
    return true;
  }),engine+' filter input region ends above its fixed action row at every scroll position');
  await snap(p,engine+'-filters');
  await modal(p,'应用筛选');await by(p,'已筛选').waitFor();
  check(await p.locator(heart).count()===1&&await p.locator('.book-grid .open-book').count()<10&&
    await p.evaluate(()=>eventsForChecks.filter(x=>x[1]==='labels').length===1&&!eventsForChecks.some(x=>x[1]==='detail')),
    engine+' mixed online criteria use one batch, no per-book details');
  await p.locator('[data-book="820001"] .open-book').tap();await show(p,'.detail-buttons');
  await tap(p,'返回');await by(p,'已筛选').waitFor();
  check(await p.evaluate(()=>!eventsForChecks.some(x=>x[1]==='list')),engine+' filtered list restored without repeated list requests');
  await show(p,'[data-book="820001"] img.ready');
  check(await p.evaluate(()=>!eventsForChecks.some(x=>x[0]==='/media/820001/cover/1')),engine+' returning reuses recently visible cover without another network request');
  await tap(p,'清除');await show(p,'.book-grid .book-card:nth-child(15)');
  await tap(p,'今日热门');await by(p,'详细筛选').waitFor();
  await tap(p,'最新上架');await home(p);
  await p.locator(heart).tap();
  await show(p,heart+'[disabled][aria-pressed=true][aria-busy=true]');
  check(await p.locator(heart).evaluate(el=>{el.click();return window.eventsForChecks.filter(x=>x[1]==='favorite').length===1;}),
    engine+' heart paints before delayed write, double tap suppressed');
  await p.locator('[data-book="820001"] .open-book').tap();
  await show(p,'.detail-buttons [aria-pressed=true][disabled]');
  check(await p.locator('.detail-buttons [data-favorite]').evaluate(el=>getComputedStyle(el,'::after').content==='none'),engine+' no rotating border on pending detail favorite');
  await p.evaluate(()=>{window.holdSave=false;window.savedForChecks();});
  await by(p,'已收藏').waitFor();await tap(p,'返回');await home(p);
  await show(p,heart+'[aria-pressed=true][aria-busy=false]');
  await p.locator(heart).tap();await modal(p,'取消');await show(p,heart+'[aria-pressed=true]');
  await p.locator(heart).tap();await modal(p,'取消收藏');await show(p,heart+'[aria-pressed=false][aria-busy=false]');
  await p.evaluate(()=>window.nextFailed=true);
  await p.locator(heart).tap();await waitForBody(p,'演示失败');
  check(await p.locator(heart).getAttribute('aria-pressed')==='false',engine+' cover keeps state across navigation, cancel and failed writes');
  await require('./MobileGestures.cjs')(p,engine,{check,show,nav,home,modal});
  await p.locator('[data-book="820001"] .open-book').tap();
  await show(p,'.detail-controls');
  await p.evaluate(()=>window.holdPlan=window.holdDownload=true);
  await tap(p,'下载到此设备');await modal(p,'开始保存');
  await show(p,'.device-card[data-status="busy"]');
  check((await p.locator('.device-card').innerText()).includes('正在获取下载清单')&&await by(p,'暂停保存').isVisible(),
    engine+' pending download shows its title and can be paused before manifest arrives');
  await p.evaluate(()=>{window.holdPlan=false;window.gotPlan();});
  await p.waitForFunction(()=>window.eventsForChecks.some(x=>x[1]==='devicePage'&&x[2]===2));
  await tap(p,'暂停保存');await show(p,'.device-card[data-status="paused"]');
  check(await p.locator('.device-card progress').evaluate(el=>el.value===1),engine+' paused device transfer checkpoints first page');
  await tap(p,'继续下载');
  await p.locator('.device-card[data-status="ready"]').waitFor({timeout:60000});
  check(await p.evaluate(()=>window.eventsForChecks.filter(x=>x[1]==='devicePage'&&x[2]===1).length===1),engine+' resume skips previously saved page');
  await geometry(p,engine+' device page');await snap(p,engine+'-device');
  await tap(p,'电脑队列');await waitForBody(p,'队列空空如也');
  await tap(p,'此设备');await show(p,'[data-status="ready"]');
  const logs=()=>p.evaluate(()=>window.eventsForChecks.filter(x=>String(x[0]).startsWith('/api/')||String(x[0]).startsWith('/media/')).length);
  const before=await logs();
  await tap(p,'离线阅读');await show(p,'.reader-root [data-number="1"] img[src^="blob:"]');
  await tap(p,'下一页');await show(p,'[data-number="2"] img[src^="blob:"]');
  await tap(p,'保存页码书签');await by(p,'移除页码书签').waitFor();
  await tap(p,'页面预览');await show(p,'.thumb.here img[src^="blob:"]');await modal(p,'关闭');
  await tap(p,'返回');await waitForBody(p,'读到第 2 页');
  check(await logs()===before,engine+' phone-only read, page preview, bookmark and progress send no server action');
  const download=p.waitForEvent('download');
  await tap(p,'导出 CBZ');await p.locator('#drawer a[download]').tap();
  const file=await download,buffer=await fs.readFile(await file.path());
  check(buffer.length>1000&&buffer.readUInt32LE()===0x04034b50&&buffer.readUInt32LE(buffer.length-22)===0x06054b50,
    engine+' device export handed to the browser as CBZ');
  await modal(p,'关闭');
  const choose=async data=>{
    await tap(p,'导入文件');
    await p.locator('input[aria-label="本机文件"]').setInputFiles({name:'测试画册.cbz',mimeType:'application/zip',buffer:data});
    await modal(p,'仅导入此设备');
  };
  await choose(Buffer.from('not a ZIP'));await waitForBody(p,'失败 1 本');
  await p.locator('.sheet-heading button').tap();
  await require('./MobileFiles.cjs')(p,engine,buffer,{tap,show,modal,check,choose,waitForBody});
  await choose(buffer);await show(p,'[data-device^="file:"][data-status="ready"]');
  await p.waitForFunction(()=>!document.querySelector('#drawer[open]'));
  await choose(buffer);await p.waitForFunction(()=>!document.querySelector('#drawer[open]'));
  check(await p.locator('[data-device^="file:"]').count()===1&&before===await logs(),engine+' broken archives rejected, local import de-duplicated, no upload');
  const hasWorker=await p.evaluate(()=>'serviceWorker' in navigator);
  if(hasWorker){
    await p.waitForFunction(()=>navigator.serviceWorker.controller!=null);
    await waitForBody(p,'已缓存阅读界面');
    check(await p.evaluate(async()=>{
      const keys=await caches.keys(),paths=[];
      for(const name of keys)for(const req of await (await caches.open(name)).keys())paths.push(new URL(req.url).pathname);
      return paths.includes('/')&&paths.some(path=>path.endsWith('/main.js'))&&paths.some(path=>path.endsWith('/main.css'))&&
        paths.filter(path=>path.startsWith('/static/')).length===2&&paths.every(path=>!/^\/(api|media|book)\//.test(path));
    }),engine+' service worker stores only the application shell');
    const slow=await p.context().newPage();
    await slow.addInitScript(()=>{
      const fetch=window.fetch;
      window.fetch=async(...args)=>{
        if(args[0]==='/api/action'&&JSON.parse(args[1].body).op==='state'){
          await new Promise(resolve=>window.sendLateState=resolve);
          window.receivedLateState=true;
          return new Response(JSON.stringify({error:'已断开'}),{status:401});
        }
        return fetch(...args);
      };
    });
    await slow.goto(p.url(),{waitUntil:'domcontentloaded'});
    await slow.waitForFunction(()=>!!window.sendLateState);
    await slow.locator('.loading button').tap({timeout:3800});await show(slow,'[data-status="ready"]');
    await slow.evaluate(()=>window.sendLateState());
    await slow.waitForFunction(()=>window.receivedLateState);
    await slow.evaluate(()=>new Promise(requestAnimationFrame));
    check(await slow.locator('[data-status="ready"]').count()>=1&&await slow.locator('.pin').count()===0,
      engine+' local shortcut bypasses slow startup and ignores late session expiry');
    await slow.close();await p.bringToFront();
    // Stop the actual application. This keeps the browser's SW pipeline
    // intact even on WebKit ports that intercept offline requests before it.
    await stopHost();
    await p.reload({waitUntil:'domcontentloaded'});
    await tap(p,'打开此设备书库');
  }else{
    await p.context().setOffline(true);
  }
  await show(p,'[data-device^="site:"]');
  await tap(p,'继续阅读');await show(p,'[data-number="2"] img[src^="blob:"]');
  await by(p,'移除页码书签').waitFor();
  await tap(p,'返回');
  await p.locator('[data-device^="file:"] [aria-label="移除本机副本"]').tap();
  await modal(p,'移除副本');
  await p.locator('[data-device^="file:"]').waitFor({state:'detached'});
  await show(p,'[data-device^="site:"]');
  check(await p.locator('[data-device^="file:"]').count()===0,engine+' offline '+(hasWorker?'cold start':'open tab')+' retains phone book, progress and bookmarks');
  await p.context().setOffline(false);
};
