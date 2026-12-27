import {strict as assert} from 'node:assert'
import {Book, Shelf, inSection, editRecord, MAX_BOOK} from '../entry/src/main/ets/core/Models.ets'
import {mediaPath, cdnList, requestUrl, keyValue, publicLink, avatarLink, ResponseMeta, WireRequest,
  SiteError, problem, retrySeconds, acceptResponse, resumeSize, strongValidator} from '../entry/src/main/ets/net/Policy.ets'
import {Throttle, routeName, budget} from '../entry/src/main/ets/net/Throttle.ets'
import {decodeFeed, decodeDetail, decodeDirectory, decodeHosts, decodeGrant, languages} from '../entry/src/main/ets/net/Codec.ets'
import {Feed, Catalog, listingRequest} from '../entry/src/main/ets/net/Catalog.ets'
import {FavoriteSync, setHeart} from '../entry/src/main/ets/net/Favorites.ets'
import {ReadCache} from '../entry/src/main/ets/net/ReadCache.ets'
let passed=0
async function test(name,fn){await fn();console.log('PASS',++passed,name)}
const row={id:8,english_title:'Eight',num_pages:2,thumbnail:'galleries/1234/thumb.webp',tag_ids:[29963]}
const page={result:[row,row],num_pages:1,total:2}
const detail={id:'8',media_id:1234,title:{pretty:'Eight'},num_pages:2,tags:[],cover:{path:'galleries/1234/cover.png'},
  pages:[2,1].map(number=>({number,width:4,height:5,path:'galleries/1234/'+number+'.png'})),is_favorited:false}
const host={image_servers:['https://i1.nhentai.net'],thumb_servers:['https://t2.nhentai.net']}
const profile={id:13,username:'Fixture',avatar_url:'//i.nhentai.net/avatars/13.png'}
const json=JSON.stringify
class Mock {
  constructor(values){this.values=values;this.calls=[]}
  async text(req){req.check();this.calls.push(req);const v=this.values.shift();if(v instanceof Error) throw v;assert.notEqual(v,undefined);return typeof v==='string'?v:json(v)}
  async image(req){await this.text(req)}
  async download(req){await this.text(req)}
  abort(){}
}
function sandbox(values=[],signed=true) {
 const wire=new Mock(values),rate=new Throttle()
 let time=Date.now()
 rate.sleep=async n=>{time+=n};rate.now=()=>time
 const service=new Catalog(wire,rate,signed)
 return {wire,rate,service}
}
await test('原站路径、认证输入清理与 CDN 限制',async()=>{
  assert.equal(keyValue(' \u200bAuthorization: KEY '+ 'test-only' +'\ufeff'),'test-only')
  for(const key of ['\r\n','a b','a\nb','a'.repeat(513)]) assert.throws(()=>keyValue(key))
  assert.equal(new URL(requestUrl('search',{query:'海 & +#=?/'})).searchParams.get('query'),'海 & +#=?/')
  assert.throws(()=>requestUrl('../user'))
  for(const p of ['../','galleries/1/../page.png','galleries/a/b.html','//galleries/a/b.png','galleries/x/a.png?query']) assert.throws(()=>mediaPath(p))
  const bad=['https://nhentai.net.example.org','https://t9.nhentai.net:8080','https://foo@t5.nhentai.net',
    'http://t4.nhentai.net','https://t3.nhentai.net/something','https://i3.nhentai.net']
  assert.deepEqual(cdnList([...bad,'https://t2.nhentai.net'],true),['https://t2.nhentai.net'])
  assert.deepEqual(cdnList([],false),['https://i1.nhentai.net'])
  for (const value of ['http://nhentai.net/a.jpg','//avatar.example.com/a.png','https://name@nhentai.net/p.png',
   'https://nhentai.net:8080/i.png','/api/v2/user','https://i.nhentai.net.other.test/x.png','/../p','/a/%2e%2E/q']) assert.throws(()=>avatarLink(value))
  assert.equal(avatarLink('/avatars/a.png'),'https://nhentai.net/avatars/a.png')
  assert.throws(()=>new WireRequest('https://i1.nhentai.net/avatars/q.png','media','GET',true).check())
  assert.throws(()=>new WireRequest('https://a.nhentai.net/api/v2/user','user','GET',true).check())
})
await test('头像与账号一致、公共请求无 Key',async()=>{
  const {service,wire}=sandbox([profile,'image',profile])
  assert(await service.avatar('user-13','temp'))
  await assert.rejects(service.avatar('user-14','temp'))
  assert.equal(wire.calls[1].url,'https://i.nhentai.net/avatars/13.png')
  assert.deepEqual(wire.calls.map(r=>r.authorized),[true,false,true])
})
await test('编号、倒序页、去重、语言和非权威收藏缓存',async()=>{
  const {service,wire}=sandbox([page,[row],detail,'',{favorited:true},host,'image'])
  const feed=await service.list(new Feed())
  assert.equal(feed.books.length,1)
  const card=feed.books[0]
  assert.deepEqual(languages(card),['中文']);card.tagIds=[17249];assert.deepEqual(languages(card),[])
  card.tagIds=[17249,6346,168289,29963];assert.deepEqual(languages(card),['日文','中文'])
  card.tagIds=[145695];assert.deepEqual(languages(card),['乌克兰语'])
  assert.equal((await service.list(new Feed('popular'))).books.length,1)
  const book=await service.detail('8')
  assert.equal(book.book.id,'8');assert.equal(book.book.mediaId,'1234');assert.equal(book.favorite,false)
  assert.deepEqual(book.pages.map(p=>p.src),['galleries/1234/1.png','galleries/1234/2.png'])
  assert.equal(await service.favorite('8',true),true)
  await service.loadImage(row.thumbnail,true,'temp')
  assert.deepEqual(wire.calls.map(r=>r.method),['GET','GET','GET','POST','GET','GET','GET'])
  assert.deepEqual(wire.calls.slice(-2).map(r=>r.authorized),[false,false])
  assert.equal((await service.detail('8')).favorite,undefined)
  await service.list(new Feed(),1,true);assert.equal(wire.calls.length,7)
})
await test('榜单、语言筛选、服务器名次及专题参数',async()=>{
  const records=[{...row,id:4,blacklisted:true},row,row,{...row,id:9,media_id:'100',num_favorites:0}]
  const r=decodeFeed(json({result:records,num_pages:3,per_page:25}),2,'chart',25)
  assert.deepEqual(r.books.map(b=>b.rank),[27,29])
  assert(!r.books[0].hasFavoriteCount);assert(r.books[1].hasFavoriteCount)
  const build=(kind,page,tag=0,sort=0)=>new URL(listingRequest(new Feed(kind,'',tag,sort),page,false).url)
  assert.deepEqual(Object.fromEntries(build('chart',2).searchParams),{page:'2',query:'pages:>0',sort:'popular-today'})
  assert.deepEqual(Object.fromEntries(build('chart',1,29963,1).searchParams),{tag_id:'29963',page:'1',per_page:'40',sort:'popular-week'})
  assert.equal(build('chart',2,0,2).searchParams.get('sort'),'popular-month')
  assert.equal(build('chart',3,12227,3).searchParams.get('sort'),'popular')
  assert.equal(build('topic',2,936,1).searchParams.get('per_page'),'32')
  assert.equal(build('related',1,568).pathname,'/api/v2/galleries/568/related')
  assert.equal(build('related',1,568).search,'')
  assert.throws(()=>build('favorites',1))
})

await test('目录固定 120 行、批量标签与并发搜索合并',async()=>{
 const values=Array.from({length:120},(_,i)=>({id:40+i,name:'Tag'+i,type:'artist',count:i}))
 const {service,wire}=sandbox([{result:values,num_pages:41,per_page:120},page,[{id:320,name:'Sea',type:'tag'},{id:999,name:'Ignore',type:'tag'}],page])
 const result=await service.directory('artist',2)
 assert.equal(result.items.length,120);assert.equal((await service.tags([40]))[0].name,'Tag0')
 const all=await Promise.all(Array.from({length:20},()=>service.list(new Feed('search','海 & +#=?/'))))
 assert(all.every(r=>r.books.length===1)); assert.equal(wire.calls.length,2)
 assert.equal((await service.tags([320])).length,1);assert.equal(wire.calls[2].authorized,false)
 service.clear()
 await service.list(new Feed('search','海 & +#=?/'));assert.equal(wire.calls.length,4)
 assert(!wire.calls[0].authorized)
})
await test('元数据、详情页约束、标签组织',async()=>{
 const r=decodeDetail(json({...detail,scanlator:'  春社  ',upload_date:1700000000,tags:[
  {id:1,type:'tag',name:'Sea'},{id:2,type:'artist',name:'A'},{id:3,type:'group',name:'Team'},
  {id:4,type:'artist',name:'B'},{id:3,type:'group',name:'Team'},{id:5,type:'future',name:'New'}]}),'8')
 assert.equal(r.book.upload,1700000000000);assert.equal(r.book.scanlator,'春社')
 assert.deepEqual(r.book.tags.map(t=>t.id),[2,4,3,1,5])
 for(const v of [{...detail,id:9},{...detail,num_pages:3},{...detail,pages:[detail.pages[0],detail.pages[0]]},
  {...detail,pages:[detail.pages[0],{...detail.pages[1],width:0}]},{...detail,cover:{path:'xxx'}}]){
  assert.throws(()=>decodeDetail(json(v),'8'))
 }
})
await test('失效或错账号的收藏写操作不盲目重放',async()=>{
 for(const v of [{success:false},{error:'failed'},{favorited:false},problem(0)]){
   const {service,wire}=sandbox([v]);await assert.rejects(service.favorite('8',true));assert.equal(wire.calls.length,1)
 }
 const {service,wire}=sandbox([{success:true},{is_favorited:false}])
 assert.equal(await service.favorite('8',false),false)
 assert.deepEqual(wire.calls.map(r=>r.method),['DELETE','GET'])
})
await test('分页中断、重复和总数变化不推断移除，成功才全量对齐',async()=>{
 const s=new Shelf(); const old=Object.assign(new Book(),{id:'41'}),local=Object.assign(new Book(),{id:'local-a'})
 setHeart(s,old,true);setHeart(s,local,true)
 const first=decodeFeed(json({num_pages:2,total:2,result:[row]}),1,'favorites')
 let sync=new FavoriteSync()
 sync.receive(s,1,first)
 assert.throws(()=>sync.finish(s))
 assert(s.records[old.id].favorite)
 assert.throws(()=>sync.receive(s,2,first))
 assert(s.records[old.id].favorite)
 assert.throws(()=>sync.receive(s,2,{...first,total:3}))
 const last=decodeFeed(json({num_pages:2,total:2,result:[{...row,id:9}]}),2,'favorites')
 sync.receive(s,2,last);sync.finish(s)
 assert(!s.records[old.id].favorite);assert(s.records[local.id].favorite)
 assert.deepEqual(inSection(s,1).map(x=>x.id),['8','9','local-a'])
 assert.throws(()=>decodeFeed(json(page),1,'favorites'))
})
await test('服务端 429、跨启动退避、不可重放',async()=>{
 const {service,wire,rate}=sandbox([problem(429,37)])
 let till=0;rate.remember=t=>till=t
 await assert.rejects(service.favorite('8',true));await assert.rejects(service.favorite('8',true))
 assert.equal(wire.calls.length,1)
 const next=new Throttle();next.now=rate.now;next.restore(till)
 assert.equal(next.deadline()-next.now(),37000)
 assert.throws(()=>next.delay('media',false,next.now()))
 assert.equal(next.delay('media',false,till),0)
 assert.equal(retrySeconds('oops'),60);assert.equal(retrySeconds('0'),1)
 assert.equal(retrySeconds('100000'),86400);assert.equal(retrySeconds('Thu, 01 Jan 1970 00:00:20 GMT',100),20)
})
await test('路由预算、下载 301 秒窗口、队列可取消',async()=>{
 assert.equal(routeName('tags/artist'),'tags/*');assert.equal(routeName('tags/ids'),'tags/ids')
 assert.equal(budget('galleries/*/related',false),12)
 const {rate}=sandbox()
 const d=new WireRequest(requestUrl('galleries/8/download'),'galleries/8/download','POST',true)
 const begin=rate.now()
 for(let i=0;i<7;i++)await rate.acquire(d)
 assert(rate.delay(d.route,true,rate.now()+300)>290000)
 await rate.acquire(d);assert(rate.now()-begin>=301000)
 const start=new Throttle();start.now=()=>12000;start.sleep=async()=>{d.canceled=()=>true}
 d.canceled=()=>false
 await start.acquire(d);await assert.rejects(start.acquire(d))
 assert.equal(start.deadline(),0)
})
await test('可见大图先于同队缩略图',async()=>{
 const t=new Throttle()
 const slot=priority=>Object.assign(new WireRequest('https://i1.nhentai.net/galleries/9/a.jpg','media','GET',false),{priority})
 await t.acquire(slot(2))
 let order=[]
 await Promise.all([t.acquire(slot(0)).then(()=>order.push(0)),t.acquire(slot(2)).then(()=>order.push(2))])
 assert.deepEqual(order,[2,0])
})
await test('文件 URL 独立授权、断点续传长度和版本、防跳转',async()=>{
 const grant={url:'https://dl.nhentai.net/archive/8.cbz?v=fixture',expires_at:Math.floor(Date.now()/1000)+100}
 const {service,wire}=sandbox([grant,'archive'])
 await service.download('8','dest',12,'"fixture"',()=>false,()=>{})
 const req=wire.calls[1]
 assert.deepEqual(wire.calls.map(r=>r.authorized),[true,false]);assert.equal(req.offset,12)
 const meta=Object.assign(new ResponseMeta(),{status:206,range:'bytes 12-40/41',etag:'"fixture"',size:29})
 assert.equal(resumeSize(req,meta),41)
 for (const issue of [{etag:'"stale"'},{range:'bytes 11-40/41'},{range:'bytes 12-38/41'},
   {range:'bytes 12-42/43'},{encoding:'gzip'},{size:30},{status:416},{status:302},{mime:'text/html; charset=utf-8'}]){
   assert.throws(()=>resumeSize(req,{...meta,...issue}))
 }
 assert.equal(resumeSize(req,{...meta,status:200,size:41}),41)
 assert.throws(()=>decodeGrant(json({...grant,expires_at:1})))
 assert(!strongValidator('W/"weak"'));assert(!strongValidator('token\r\nx: y'))
 assert.throws(()=>acceptResponse(req,{...meta,status:200,size:MAX_BOOK+1}))
})
console.log('Total',passed,'passed. No network requests or secrets.')
