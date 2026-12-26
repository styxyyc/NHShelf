import {ui,drawer,closeSheet,listen,run,onExit} from './ui.js';

// Commit only deliberate one-finger horizontal movement. Never intercept
// pinch zoom, vertical swipes, text fields or horizontal carousels.
function horizontal(el,allowed,commit){
  let start,blockClick=0;
  el.addEventListener('touchstart',e=>{
    const t=e.touches[0];
    start=e.touches.length===1&&allowed(t,e.target)&&!drawer.open&&!(window.visualViewport?.scale>1.01)?
      {x:t.clientX,y:t.clientY,at:performance.now()}:null;
  },{passive:true});
  el.addEventListener('touchmove',e=>{
    if(!start)return;
    const t=e.touches[0];
    if(e.touches.length!==1||Math.abs(t.clientY-start.y)>Math.max(18,Math.abs(t.clientX-start.x)*.7))start=null;
  },{passive:true});
  el.addEventListener('touchcancel',()=>start=null,{passive:true});
  el.addEventListener('touchend',e=>{
    const origin=start;start=null;
    if(!origin||e.touches.length||!el.isConnected||drawer.open||window.visualViewport?.scale>1.01)return;
    const t=e.changedTouches[0],dx=t.clientX-origin.x,dy=t.clientY-origin.y;
    if(Math.abs(dx)<Math.min(90,Math.max(54,el.clientWidth*.16))||Math.abs(dx)<Math.abs(dy)*1.8||performance.now()-origin.at>760)return;
    blockClick=performance.now()+430;
    run(null,()=>commit(dx<0?1:-1));
  },{passive:true});
  el.addEventListener('click',e=>{
    if(performance.now()<blockClick&&e.detail){e.preventDefault();e.stopImmediatePropagation();}
  },true);
}
export function swipeOffer(article,move){
  horizontal(article,(t,node)=>t.clientX>28&&t.clientX<innerWidth-24&&!node.closest('button:not(.plain),a,input,select,textarea'),move);
}
export function attachGestures(page,canGoBack){
  if(canGoBack&&(navigator.standalone||matchMedia('(display-mode: standalone)').matches)){
    horizontal(page,(t,node)=>t.clientX<28&&!node.closest('input,select,textarea,.segments,.tab-row,.horizontal'),
      delta=>{if(delta===-1)ui.back();});
  }
  let timer,stopUntil=0;
  const stop=()=>clearTimeout(timer);
  listen(page,'touchstart',e=>{
    stop();
    const book=e.target.closest('.open-book .art')?.closest('[data-book]');
    if(e.touches.length!==1||!book||drawer.open||window.visualViewport?.scale>1.01)return;
    timer=setTimeout(()=>{
      const item=ui.items.get(Number(book.dataset.book));
      if(!item||!book.isConnected||drawer.open)return;
      stopUntil=performance.now()+800;
      run(null,()=>ui.quickPreview?.(item));
    },480);
  },{passive:true});
  for(const event of ['touchend','touchmove','touchcancel','scroll'])listen(page,event,stop,{passive:true});
  listen(page,'click',e=>{
    if(performance.now()<stopUntil&&e.detail){e.preventDefault();e.stopImmediatePropagation();}
  },true);
  onExit(stop);
}

let drag=null;
drawer.addEventListener('touchstart',e=>{
  drag=innerWidth<600&&e.touches.length===1&&e.target.closest('.sheet-heading')&&!e.target.closest('button')?
    {y:e.touches[0].clientY,delta:0,time:performance.now()}:null;
},{passive:true});
function finishDrag(cancel){
  drawer.style.removeProperty('translate');
  if(!cancel&&drag&&(drag.delta>Math.min(110,drawer.clientHeight*.32)||drag.delta>44&&performance.now()-drag.time<240))
    closeSheet();
  drag=null;
}
drawer.addEventListener('touchmove',e=>{
  if(!drag)return;
  if(e.touches.length!==1)return finishDrag(true);
  drag.delta=Math.max(0,e.touches[0].clientY-drag.y);
  drawer.style.translate='0 '+drag.delta+'px';
},{passive:true});
drawer.addEventListener('touchend',()=>finishDrag(false),{passive:true});
drawer.addEventListener('touchcancel',()=>finishDrag(true),{passive:true});
drawer.addEventListener('close',()=>finishDrag(true));
