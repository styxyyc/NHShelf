// Cache only public application code. The library and all private media stay
// outside the worker, including error responses, downloads and pairing data.
const build='__BUILD__',name='nhshelf-ui-'+build,assets=/*precached*/[];
self.addEventListener('install',event=>event.waitUntil((async()=>{
  const cache=await caches.open(name);
  // Never activate a mixed build if the host is upgraded during install.
  await Promise.all(assets.map(async url=>{
    const result=await fetch(url,{cache:url.startsWith('/static/')?'force-cache':'reload',credentials:'omit'});
    if(!result.ok||result.redirected||result.headers.get('X-NHShelf-Web')!==build)throw new Error('Incomplete shell');
    await cache.put(url,result);
  }));
  await self.skipWaiting();
})()));
self.addEventListener('activate',event=>event.waitUntil((async()=>{
  for(const key of await caches.keys())if(key.startsWith('nhshelf-ui-')&&key!==name)await caches.delete(key);
  await self.clients.claim();
})()));
self.addEventListener('fetch',event=>{
  const req=event.request,url=new URL(req.url);
  if(req.method!=='GET'||url.origin!==location.origin||url.search||!assets.includes(url.pathname))return;
  event.respondWith((async()=>{
    const cache=await caches.open(name);
    // Serve the last complete public shell immediately. All API calls still
    // reach the host and announce its current build to the running page.
    return (await cache.match(url.pathname,{ignoreVary:true}))||fetch(req);
  })());
});
