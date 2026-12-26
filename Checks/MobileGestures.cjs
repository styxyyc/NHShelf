'use strict';
// Synthesize directional touch sequences in both engines. Actual button taps
// use Playwright's touch input, including the cover on the current offer.
module.exports=async function gestures(p,engine,{check,show,nav,home,modal}){
  const touch=(selector,kind='left')=>p.locator(selector).first().evaluate((node,kind)=>{
    const finger=(x,y)=>({clientX:x,clientY:y,identifier:0});
    const event=(name,touches,changed=touches)=>{
      const e=new Event('touch'+name,{bubbles:true,cancelable:true});
      Object.assign(e,{touches,changedTouches:changed});node.dispatchEvent(e);
    };
    const start=finger(kind==='edge'?10:188,142);
    event('start',[start]);
    if(kind==='hold')return;
    const end=finger(kind==='edge'||kind==='right'?338:kind==='vertical'?178:54,kind==='vertical'?305:150);
    event('move',kind==='pinch'?[end,finger(233,189)]:[end]);
    event('end',[],[end]);
  },kind);
  const art='[data-book="820001"] .open-book .art';
  await touch(art,'hold');await show(p,'#drawer[open] .thumb');
  await touch('.sheet-heading','vertical');
  await p.waitForFunction(()=>!document.querySelector('#drawer[open]'));
  check(await p.locator(art).isVisible(),engine+' long press opens preview and a downward pull closes it in place');
  await nav(p,'探索');await show(p,'.offer .cover-heart');
  await p.waitForFunction(()=>!document.querySelector('[aria-label="停止生成"]'));
  const id=await p.locator('[data-offer]').getAttribute('data-offer');
  const button='[data-offer="'+id+'"] .cover-heart';
  if(await p.locator(button).getAttribute('aria-pressed')==='true'){
    await p.locator(button).tap();await modal(p,'取消收藏');
    await show(p,button+'[aria-pressed=false][aria-busy=false]');
  }
  const queue=p.locator('.action-dock [data-heart="queue"]');
  check(await queue.innerText()==='官网收藏',engine+' explicit website favorite in queue controls');
  await queue.tap();
  await show(p,button+'[aria-pressed=true][aria-busy=false]');
  const feedback=()=>p.evaluate(()=>eventsForChecks.filter(e=>e[1]==='feedback').length);
  const count=await feedback();
  for(const kind of ['vertical','pinch','edge'])await touch('.offer .art',kind);
  check(count===await feedback()&&await p.locator(button).isVisible(),engine+' favorite remains the current offer, vertical, pinch and edge gestures do not advance');
  await touch('.offer .art','left');
  await p.waitForFunction(id=>{
    const el=document.querySelector('[data-offer]');return el&&el.dataset.offer!==id;
  },id);
  await touch('.offer .art','right');
  await show(p,button+'[aria-pressed=true][aria-busy=false]');
  check(count+2===await feedback(),engine+' one swipe per step, swiping back recovers the same favorited title');
  await nav(p,'发现');await home(p);
};
