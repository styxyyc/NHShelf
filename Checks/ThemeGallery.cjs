// Generate a standalone file:// comparison from native test fixtures, then
// exercise every view without a visible window, profile or network connection.
'use strict';
const fs=require('node:fs'),path=require('node:path'),{pathToFileURL}=require('node:url');
const assert=require('node:assert/strict');
const base=path.resolve(__dirname,'..','verification');
const shots=['home','small','Detail','Reader','Collection','Explore','Queue','settings'];
const expected=['classic','comic','night','sea','aurora','ink','dock','refraction'];
const times={},assets=['主题对照.html','mark.png'];
const dest=file=>path.join(base,file);
const readText=file=>fs.readFileSync(file,'utf8');
let frameCount=0;
for(const key of expected){
  const file='frames/'+key+'.json';
  const t=JSON.parse(readText(dest(file)));
  assert(t.length>5 && t.every((n,i)=>Number.isSafeInteger(n) && (i===0 ? n>=0 : n>t[i-1])),key+' timestamps');
  times[key]=t;
  assets.push(file);
  t.forEach((_,i)=>assets.push('frames/'+key+'-'+String(i).padStart(2,'0')+'.jpg'));
  frameCount+=t.length;
}
for(let i=0;i<6;i++)for(const tone of ['light','dark']){
  const small=tone==='light'?'-light-small':'-small';
  const variant=tone==='light'?'':'-dark';
  assets.push('screens/theme-'+i+'-'+tone+'.png','screens/theme-'+i+small+'.png','screens/theme-settings-'+i+variant+'.png');
  for(const page of shots.slice(2,-1))assets.push('screens/design-'+i+'-'+page+'-'+tone+'.png');
}
const template=readText(path.join(__dirname,'ThemeGallery.html'));
const sizes=readText(dest('cover-sizes.csv')).trim().split(/\r?\n/).slice(1).map(row=>row.split(','));
assert.equal(sizes.length,240);
const columns={};
for(const [style,view,width,level,count] of sizes){
  if(width!=='1340' && !(style==='4' && width==='850' && view==='grid'))continue;
  const key=[style,width,view,level].join('-');
  assets.push('screens/cover-'+key+'.png');
  columns[key]=Number(count);
}
assert.equal(Object.keys(columns).length,65);
assets.push('封面大小对照.html');
const covers=readText(path.join(__dirname,'CoverGallery.html'));
fs.writeFileSync(dest('封面大小对照.html'),covers.replace('__COLUMN_COUNTS__',JSON.stringify(columns)));
assert(template.includes('__FRAME_TIMES__'));
fs.copyFileSync(path.resolve(__dirname,'..','App','Branding','mark-light.png'),dest('mark.png'));
fs.writeFileSync(dest(assets[0]),template.replace('__FRAME_TIMES__',JSON.stringify(times)));
assert.equal(new Set(assets).size,assets.length);
for(const file of assets)assert(fs.statSync(dest(file)).size>0,'Missing '+file);
fs.writeFileSync(dest('gallery-files.json'),JSON.stringify(assets,null,2));
console.log('BUILT offline gallery with',shots.length*12,'stills and',frameCount,'frames');
if(process.argv.includes('--build-only'))process.exit(0);
if(!/^NHShelfTest_[a-f0-9]{32}$/.test(process.env.NHSHELF_TEST_DESKTOP||''))throw Error('Use Checks/PrivateDesktop.ps1 -Task Gallery');
const {chromium}=require('playwright');
async function test(){
 const browser=await chromium.launch({channel:'chrome',headless:true});
 try{
  const page=await browser.newPage({viewport:{width:1760,height:1000},reducedMotion:'reduce',colorScheme:'light',locale:'zh-CN',offline:true});
  page.setDefaultTimeout(7500);
  const errors=[],seen=new Set();
  page.on('pageerror',e=>errors.push(String(e)));
  page.on('request',req=>{
    if(req.url().startsWith('file:'))seen.add(decodeURIComponent(req.url().split('/').pop()));
    else if(!req.url().startsWith('data:'))errors.push('unexpected connection '+req.url().split(':')[0]);
  });
  page.on('console',m=>{if(m.type()==='error')errors.push(m.text())});
  const fit=()=>page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1&&
    Array.from(document.querySelectorAll('main,.legend,dialog[open]')).every(e=>e.scrollWidth<=e.clientWidth+2));
  const ready=async()=>{await page.locator('#current').waitFor({state:'visible'});await page.locator('#current').evaluate(el=>el.decode());};
  const loaded=async()=>{assert.equal(await page.locator('article').count(),6);
    await page.locator('main img').evaluateAll(imgs=>Promise.all(imgs.map(img=>img.decode())));};
  const shot=(name)=>page.screenshot({path:dest(name+'.png'),fullPage:true});
  await page.goto(pathToFileURL(dest(assets[0])).href);
  await loaded();await page.evaluate(()=>document.fonts.ready);
  assert(await fit());await shot('主题总览');
  for(const which of ['dark','light']){
    await page.locator('[data-mode='+which+']').click();
    for(const kind of shots){
      await page.selectOption('#page',kind);await loaded();assert(await fit());
      const unique=new Set(await page.locator('.still img').evaluateAll(arr=>arr.map(item=>item.src)));
      assert.equal(unique.size,6);
    }
  }
  console.log('PASS six distinct screens at each of eight destinations in both brightness modes');
  await page.selectOption('#page','home');
  await page.locator('.still').nth(2).click();await ready();
  assert((await page.getAttribute('#current','src')).endsWith('theme-2-light.png'));
  await page.keyboard.press('ArrowRight');await ready();
  assert((await page.getAttribute('#current','src')).endsWith('theme-3-light.png'));
  await page.keyboard.press('ArrowLeft');await ready();
  await page.click('#tone');await ready();
  assert((await page.getAttribute('#current','src')).endsWith('theme-2-dark.png'));
  await page.keyboard.press('ArrowRight');await ready();
  assert((await page.getAttribute('#current','src')).endsWith('theme-3-dark.png'));
  await page.keyboard.press('ArrowLeft');await ready();
  assert((await page.getAttribute('#current','src')).endsWith('theme-2-dark.png'));
  await page.keyboard.press('Escape');await page.locator('dialog').waitFor({state:'hidden'});
  await page.locator('.zoom').click();await ready();
  assert((await page.getAttribute('#current','src')).endsWith('refraction-00.jpg'));
  await page.locator('#slider').press('End');
  await page.locator('#slider').press('Home');
  assert.equal(await page.inputValue('#slider'),'0');
  await page.click('#close');
  const replay=async name=>{
    await ready();const n=times[name].length;
    assert.equal(await page.locator('#slider').getAttribute('max'),String(n-1));
    assert.equal(await page.inputValue('#slider'),'0','reduced motion starts paused');
    await page.click('#toggle');
    await page.waitForFunction(()=>Number(document.querySelector('#slider').value)>1);
    await page.click('#toggle');const val=await page.inputValue('#slider');
    await page.waitForTimeout(190);assert.equal(await page.inputValue('#slider'),val);
    await page.locator('#slider').press('End');
    assert.equal(await page.inputValue('#slider'),String(n-1));
    await page.locator('#slider').press('ArrowLeft');
    assert.equal(await page.inputValue('#slider'),String(n-2));
    await page.selectOption('#rate','0.5');await page.click('#toggle');
    await page.waitForFunction(()=>document.querySelector('#toggle').textContent==='重播');
    await page.selectOption('#rate','1');await page.click('#toggle');
    await page.waitForFunction(()=>Number(document.querySelector('#slider').value)<4);await page.click('#toggle');
    assert(await fit());console.log('PASS controls, slow playback, seek, restart:',name,n);
  };
  for(const [i,key] of expected.slice(0,6).entries()){
    await page.locator('.play:not(.zoom)').nth(i).click();await replay(key);
    if(i===3)for(const detail of ['refraction','dock']){
      await page.selectOption('#scene',detail);await replay(detail);
    }
    await page.click('#close');
  }
  await page.locator('[data-mode=mix]').click();await loaded();
  await page.emulateMedia({colorScheme:'dark',reducedMotion:'no-preference'});
  for(const [w,h] of [[1366,768],[1024,680],[768,1024],[390,844],[340,740]]){
    await page.setViewportSize({width:w,height:h});
    assert(await fit(),'board width '+w);
    await page.locator('.play:not(.zoom)').nth(3).click();await ready();
    await page.waitForFunction(()=>Number(document.querySelector('#slider').value)>0);
    assert(await fit(),'dialog width '+w);
    if(w===390)await page.screenshot({path:dest('gallery-narrow.png')});
    await page.click('#close');
  }
  console.log('PASS board and player fit desktop and narrow windows, autoplay and reduced motion');
  await page.goto(pathToFileURL(dest('封面大小对照.html')).href);
  const showCovers=async()=>{
    await page.locator('#steps img,#display').evaluateAll(images=>Promise.all(images.map(img=>img.decode())));
    assert(await fit());
  };
  await page.setViewportSize({width:1660,height:1160});await showCovers();
  await page.locator('#example').screenshot({path:dest('封面大小对照.png')});
  for(const key of Object.keys(columns)){
    const [id,w,view,n]=key.split('-');
    await page.selectOption('#style',w==='850'?'mini':id);
    await page.click('#'+view);
    await page.locator('#steps button').nth(Number(n)).click();
    await showCovers();
    assert.equal(await page.locator('#display').getAttribute('src'),'screens/cover-'+key+'.png');
    assert.equal(await page.inputValue('#scale'),n);
  }
  await page.locator('#scale').press('Home');await page.locator('#scale').press('ArrowRight');
  assert.equal(await page.inputValue('#scale'),'1');
  await page.keyboard.press('Control+0');assert.equal(await page.inputValue('#scale'),'2');
  for(const width of [340,768,1340]){
    await page.setViewportSize({width,height:710});await showCovers();
  }
  console.log('PASS all 65 cover previews and controls at narrow and wide widths');
  const missing=assets.filter(file=>/\.(jpg|png)$/.test(file)&&!seen.has(path.basename(file)));
  assert.deepEqual(missing,[]);assert.deepEqual(errors,[]);
  console.log('PASS all photographs, screenshots and motion frames opened locally without page errors or outgoing requests');
 }finally{await browser.close();}
}
test().catch(e=>{console.error(e);process.exitCode=1;});
