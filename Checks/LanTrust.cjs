'use strict';
// A real loopback LAN listener and protected per-user ledger. The reduced
// dynamic CSS viewport simulates the iOS Home Screen status-bar discrepancy.
module.exports=async function testLAN({server,browser,engine,check,show,tap,modal,nav,shotFile}){
  const test=(ok,label)=>check(ok,engine+' LAN '+label);
  const calls=[],errors=[];
  const ctx=await browser.newContext({viewport:{width:430,height:932},screen:{width:430,height:932},
    hasTouch:true,isMobile:true,deviceScaleFactor:3,locale:'zh-CN',reducedMotion:'reduce',serviceWorkers:'block'});
  await ctx.addInitScript(()=>Object.defineProperty(navigator,'standalone',{value:true,configurable:true}));
  const open=async url=>{
    const p=await ctx.newPage();p.setDefaultTimeout(14000);
    p.on('pageerror',e=>errors.push(String(e)));
    p.on('request',r=>{if(new URL(r.url()).pathname==='/api/pair')calls.push(r.postDataJSON());});
    await p.goto(url);
    await p.addStyleTag({content:':root{--browser-height:calc(100vh - 59px);--sat:59px;--sab:34px}'});
    return p;
  };
  const grounded=p=>p.evaluate(()=>{
    const rect=s=>document.querySelector(s)?.getBoundingClientRect();
    const bottom=rect('.reading-foot')||rect('.main-nav'),top=rect('.reading-top')||rect('.app-bar');
    return document.documentElement.classList.contains('home-screen')&&!!bottom&&Math.abs(bottom.bottom-innerHeight)<1&&
      Math.abs(top.top)<1&&scrollY===0&&Math.abs(rect('body').height-innerHeight)<1;
  });
  try{
    let host=await server.trust();
    let p=await open(host.scan);
    const trust=p.getByRole('switch',{name:'信任此设备'});
    await trust.waitFor();
    test(host.scan.startsWith(host.url+'#trust=')&&p.url()===host.url&&!calls.length&&!await trust.isChecked()&&
      await p.locator('.pin').isHidden(),'trusted-capable QR is consumed locally and waits for opt-in');
    await trust.tap();
    const duration=p.getByLabel('信任时长');
    test(await duration.inputValue()==='30'&&await duration.locator('option:enabled').count()===7,
      'duration selection defaults to 30 days with permanent trust available');
    await duration.selectOption('0');
    await p.screenshot({path:shotFile(engine+'-lan-device'),scale:'css',animations:'disabled'});
    await tap(p,'连接书架');await show(p,'.book-grid .open-book');
    test(calls.length===1&&calls[0].trustDays===0&&calls[0].remember&&calls[0].code===host.scan.split('=')[1]&&await grounded(p),
      'one scan grants permanent trust and installed home navigation reaches the bottom despite a 59px short dynamic viewport');
    const key=(await ctx.cookies(host.url)).find(c=>c.name.startsWith('nhs_'));
    test(key&&key.httpOnly&&key.expires>Date.now()/1000+360*86400,'LAN browser retains only a host-issued HTTP-only credential');
    await nav(p,'我的');await p.getByText(/此设备已永久信任/).first().waitFor();
    await p.close();
    host=await server.trust();p=await open(host.url);await show(p,'.book-card img.ready');
    test(calls.length===1&&!await p.locator('.pin').count(),'same phone reopens after the server restarts without a second code');
    await nav(p,'书架');await show(p,'.page > :not(.loading)');
    test(await grounded(p),'installed bookshelf navigation stays flush at the bottom');
    await nav(p,'发现');await show(p,'.book-grid .open-book');
    await p.locator('[data-book="820003"] .open-book').first().tap();
    await show(p,'.detail-controls');await tap(p,'开始阅读');await show(p,'[data-number="1"] img');
    test(await grounded(p),'installed reader toolbar reaches the bottom on the reported title');
    await p.screenshot({path:shotFile(engine+'-lan-reader'),scale:'css',animations:'disabled'});
    await tap(p,'下一页');await show(p,'[data-number="2"] img');
    await tap(p,'阅读设置');await modal(p,'流畅');await modal(p,'完成');
    await show(p,'[data-page="2"] [data-number="2"] img[src*="display=fast"]');
    await tap(p,'阅读设置');await modal(p,'原图');await modal(p,'完成');
    await show(p,'[data-page="2"] [data-number="2"] img:not([src*="display="])');
    test(await grounded(p),'screen quality changes preserve page number and toolbar geometry');
    await p.setViewportSize({width:932,height:430});
    await p.addStyleTag({content:':root{--sat:0px;--sab:21px;--sal:59px;--sar:59px}'});
    await p.waitForFunction(()=>document.querySelector('.reader-root')?.dataset.mode==='spread');
    test(await grounded(p),'landscape reader remains anchored');
    await p.setViewportSize({width:430,height:932});await p.addStyleTag({content:':root{--sat:59px;--sab:34px;--sal:0px;--sar:0px}'});
    await p.waitForFunction(()=>document.querySelector('.reader-root')?.dataset.mode==='single');
    await tap(p,'页码');await p.getByLabel('输入页码').focus();
    await p.evaluate(()=>{
      const v=window.visualViewport;
      Object.defineProperty(v,'height',{value:490,configurable:true});
      v.dispatchEvent(new Event('resize'));
      delete v.height;v.dispatchEvent(new Event('resize'));
    });
    await modal(p,'关闭');
    test(await grounded(p),'portrait reader returns to full height after keyboard dismissal');
    await server.revoke();await p.reload();await show(p,'.pin');
    test(calls.length===1&&await p.locator('.pin').isVisible(),'revoked phone must pair again');
    await p.locator('.pin').fill((await server.pair()).code);
    await p.getByRole('switch',{name:'信任此设备'}).tap();
    await p.getByLabel('信任时长').selectOption('7');
    await tap(p,'连接书架');await show(p,'.book-card img.ready');
    test(calls.length===2&&calls[1].trustDays===7,'manual six-digit code supports a chosen fixed duration');
    await nav(p,'探索');await show(p,'[data-offer]');
    const dock=await p.locator('.action-dock').boundingBox(),bar=await p.locator('.main-nav').boundingBox();
    test(dock.y+dock.height<=bar.y+.5&&await grounded(p),'explore controls and navigation use separate rows in an installed app');
    await server.ordinary();
    await p.reload();await show(p,'.pin');
    test(!await p.getByRole('switch',{name:'信任此设备'}).isVisible()&&errors.length===0,
      'disabling trust returns phone to the ordinary LAN pairing screen with no script errors');
  }finally{await ctx.close();}
};
