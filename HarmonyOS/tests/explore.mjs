import './controller-loader.mjs'
import {strict as a} from 'node:assert'
import {setTimeout as wait} from 'node:timers/promises'
import {Book,Page,Tag,QueueItem,Deck,Shelf,editRecord,localDay} from '../entry/src/main/ets/core/Models.ets'
import {ReadingSession,PagePlan,readingSignal} from '../entry/src/main/ets/core/Reading.ets'
import {decodeShelf} from '../entry/src/main/ets/core/Snapshot.ets'
import {setHeart} from '../entry/src/main/ets/net/Favorites.ets'
import {Feed} from '../entry/src/main/ets/net/Catalog.ets'
import {problem} from '../entry/src/main/ets/net/Policy.ets'
import {RankInput,Candidate,eligible} from '../entry/src/main/ets/explore/Traits.ets'
import {Ranker} from '../entry/src/main/ets/explore/Ranker.ets'
import {Population} from '../entry/src/main/ets/explore/Profile.ets'
import {rankJob,RankingJob} from '../entry/src/main/ets/explore/RankingJob.ets'
import {queue,changeMode,shown,prune,switchDeck,publish,react,undo,forget,profileFor,setLearning,clearFeedback} from '../entry/src/main/ets/explore/Flow.ets'
import {shelfCandidates,lastFixed,adjustment,replaceTail,unseenFavorites} from '../entry/src/main/ets/explore/Adapt.ets'
import {Source,planSources,Pool,topics,Collector,ResultPage} from '../entry/src/main/ets/explore/Sources.ets'
const {ExploreModel}=await import('../entry/src/main/ets/state/ExploreModel.ets')
const at=new Date(2026,11,20,13,0).getTime(),day=localDay(at),ms=86400000
let passed=0
async function test(name,run){await run();console.log('PASS',++passed,name)}
function book(i,local=false){
 const b=new Book()
 b.id=local?'local-book-'+i:String(i)
 b.count=100;b.title='Test '+String(i)+' gallery';b.favorites=i*27
 b.tags=[new Tag(20+i%4,'artist','Author '+i%4),new Tag(92,'tag','sea'),new Tag(93+i%7,'tag','s'+i%7),new Tag(29963,'language','chinese')]
 b.tagIds=b.tags.map(t=>t.id)
 return b
}
const list=(start,n=30,local=false)=>Array.from({length:n},(_,i)=>book(start+i,local))
const run=job=>JSON.parse(rankJob(JSON.stringify(job)))
const batch=(s=new Shelf(),start=101,n=16)=>{
 const p=profileFor(s,true,at)
 const pool=new Pool(p,at)
 list(start,n).forEach((b,i)=>{const c=new Candidate(b);c.today=i+1;pool.add(c)})
 const cards=run(new RankingJob(p,pool.items,8))
 publish(s,cards,pool.items,day,p.round,p.round+1,at)
 return pool
}
class Memory {
 values=new Map()
 get(s){return this.values.get(s.cacheKey())}
 put(s,v){this.values.set(s.cacheKey(),v)}
}
const memory=new Memory()
const provider=()=>({
 requests:[], labels:[], inflight:0, peak:0,
 async list(f,p){
  this.requests.push([f.kind,f.tag,f.sort,p]);this.peak=Math.max(++this.inflight,this.peak)
  await wait(2);this.inflight--
  return {books:list(1+f.sort*8+100*(p-1),25),count:9}
 },
 async tags(ids){ this.labels.push(ids);return ids.map(id=>new Tag(id,'tag','term'+id)) }
})
await test('跳页不能相加为 25%，连续阅读、14 天衰减和清除兴趣',()=>{
 const s=new Shelf(),b=book(9),r=new ReadingSession(s,b),plan=new PagePlan(Array.from({length:100},()=>new Page('',600,830)),false,false)
 r.save(at)
 for(let i=2;i<=13;i++)r.travel(i,plan,at)
 r.jump(57,at)
 for(let i=58;i<=68;i++)r.travel(i,plan,at)
 a.equal(readingSignal(s.records[b.id],100,at),0)
 for(let i=69;i<=81;i++)r.travel(i,plan,at)
 a.equal(readingSignal(s.records[b.id],100,at),.25)
 a.equal(readingSignal(s.records[b.id],100,at+14*ms),.125)
 a.equal(profileFor(s,true,at).reading.length,1)
 const saved=JSON.stringify(s)
 for(const flags of [[false,true],[true,false]]){
  const rr=new ReadingSession(s,b,1,...flags)
  for(let i=2;i<=100;i++)rr.travel(i,plan,at+ms)
  a.equal(JSON.stringify(s),saved)
 }
 setLearning(s,false);a.equal(s.records[b.id].page,81)
 setLearning(s,true);a.equal(profileFor(s,true,at).reading.length,0)
})
await test('每日、收藏、相似三个队列、上下批次和重启隔离',()=>{
 let s=new Shelf();batch(s);const first=queue(s).current;first.index=3
 batch(s,201);a.equal(queue(s).current.batch,2)
 a.ok(switchDeck(s));a.equal(queue(s).current.index,3)
 changeMode(s,1);batch(s,301);a.equal(queue(s).current.batch,1)
 const seed=book(45);changeMode(s,2,seed);batch(s,401,32)
 a.equal(queue(s).current.cards.length,8)
 s=decodeShelf(JSON.stringify(s),'guest');a.equal(queue(s).seed,seed.id)
 changeMode(s,2,book(46));a.equal(queue(s).current.cards.length,0)
 changeMode(s,0);a.deepEqual(queue(s).current,JSON.parse(JSON.stringify(first)))
 a.ok(switchDeck(s));a.equal(queue(s).current.batch,2)
 changeMode(s,1);a.equal(queue(s).current.cards.length,8)
})
await test('只记录展示的卡片，跨天去重 14 天，昨日未看区分',()=>{
 const s=new Shelf();batch(s)
 const [x,y]=queue(s).current.cards
 a.equal(shown(s,x.id,day,true),false);a.equal(shown(s,y.id,day,false),false)
 s.settings.history=false;a.equal(shown(s,x.id,day,false),false)
 s.settings.history=true;a.equal(shown(s,x.id,day,false),true)
 a.equal(shown(s,x.id,day,false),false)
 const p=profileFor(s,true,at+ms)
 a.ok(p.omitted.has(x.id));a.ok(!p.omitted.has(y.id));a.ok(p.yesterday.has(y.id))
 prune(s,day+13);a.equal(s.explore.seen[x.id],day)
 prune(s,day+14);a.deepEqual(s.explore.seen,{})
})
await test('反馈只作用于预期卡片，少看范围、多看开关、跨队列屏蔽和撤销',()=>{
 const s=new Shelf();batch(s);const [x,y]=queue(s).current.cards
 a.ok(!react(s,y.id,'like'));a.ok(react(s,x.id,'like','similar',[],at))
 a.equal(profileFor(s,true,at+30*ms).votes[0].weight,.5)
 a.ok(react(s,x.id,'like'));a.equal(s.explore.feedback.length,0)
 a.ok(react(s,x.id,'skip','only'));a.equal(profileFor(s,true).votes.length,0)
 a.ok(!react(s,x.id,'skip','tags',[999999]))
 a.ok(react(s,x.id,'skip','tags',[92,29963,1000000],at))
 const v=profileFor(s,true,at).votes[0]
 a.equal(v.weight,-1);a.equal(v.explicit,true);a.deepEqual(v.book.tagIds,[92])
 s.explore.queues[1].current.cards.push(x)
 a.ok(react(s,x.id,'block'));a.equal(s.explore.queues[1].current.cards.length,0)
 a.equal(queue(s).current.cards[0].id,y.id)
 undo(s,x.id);a.equal(s.explore.feedback.length,0)
 shown(s,y.id,day,false);react(s,y.id,'like')
 clearFeedback(s);a.equal(s.explore.feedback.length,0);a.deepEqual(s.explore.seen,{})
})
await test('过滤标题、完整标签、同版、历史收藏、下载中、待读和语言',()=>{
 const s=new Shelf(),all=list(1,10)
 setHeart(s,all[0],true);setHeart(s,all[0],false)
 s.transfers.push({id:'2'});editRecord(s,all[2]).laterAt=at
 s.settings.ignore=['test 4 '];s.settings.excluded=['ARTIST:author 1']
 all[5].tagIds.push(5000)
 all[6].tags.pop();all[6].tagIds.pop()
 all[7].title=all[0].title;all[7].tags=all[0].tags;all[7].tagIds=all[0].tagIds
 s.settings.languages=['中文']
 const p=profileFor(s,true,at)
 a.ok(p.omitted.has('1'));a.ok(p.omitted.has('2'));a.ok(p.omitted.has('3'))
 a.deepEqual(eligible(p,all.map(b=>new Candidate(b))).map(c=>c.book.id),['10'])
})
await test('本机起点和纯本机收藏无需网络，断开挂载及本机标题不进入在线请求',async()=>{
 const s=new Shelf();for(const b of list(1,9,true))s.titles[b.id]=b
 s.titles['local-book-9'].mount='not-here'
 const seed=s.titles['local-book-1'];changeMode(s,2,seed)
 const p=profileFor(s,true,at);a.equal(p.local,true)
 const api=provider(),c=new Collector(api,new Memory(),()=>true,new Map())
 await c.build(p,at,[]);a.equal(api.requests.length+api.labels.length,0)
 const pool=shelfCandidates(s,p,at);a.equal(pool.items.length,8)
 const cards=run(new RankingJob(p,pool.items,12))
 a.ok(cards.length>0 && cards.every(v=>v.id!==seed.id))
 changeMode(s,1);setHeart(s,seed,true);a.ok(profileFor(s,true,at).local)
 setHeart(s,book(66),true);const q=profileFor(s,true,at)
 a.equal(q.local,false);a.deepEqual(q.favorites.map(t=>t.id),['66'])
 changeMode(s,2);forget(s,seed.id,true);a.equal(queue(s).seed,'')
})


await test('真实榜单召回规则、并发上限、合并榜位及 4/12/24 小时缓存',async()=>{
 const p=new RankInput(0,[]);p.day=day
 const api=provider(),counts=new Map(),c=new Collector(api,memory,()=>true,counts)
 const pool=await c.build(p,at,[])
 a.equal(api.peak,2);a.deepEqual(api.requests.map(x=>x[2]),[0,1,3])
 a.equal(pool.items.length,49)
 const b=pool.items.find(v=>v.book.id==='9');a.equal(b.today,9);a.equal(b.week,1)
 const results=run(new RankingJob(p,pool.items,12))
 const native=new Ranker(p,new Population(pool.items,p.known)).rank(eligible(p,pool.items),12)
 a.deepEqual(results.map(x=>x.score),native.map(x=>x.score))
 a.ok(results.every(x=>x.reason.length>0 && (x.today||x.week||x.total)))
 await c.build(p,at+3*3600000,[]);a.equal(api.requests.length,3)
 await c.build(p,at+5*3600000,[]);a.equal(api.requests.length,4)
 await c.build(p,at+13*3600000,[]);a.equal(api.requests.length,6)
 await c.build(p,at+26*3600000,[]);a.equal(api.requests.length,9)
 const d=new Source(new Feed('chart','',0,0))
 a.equal(d.fresh(new Date(2026,11,20,23,20).getTime(),new Date(2026,11,21,0,10).getTime()),false)
})
await test('限流停止后续调用，过期列表最多保留七天且清除排名，鉴权失败不使用旧缓存',async()=>{
 const p=new RankInput(0,[]);let calls=0
 const api={async list(){calls++;throw problem(429,30)},async tags(){a.fail()}}
 const c=new Collector(api,memory,()=>true,new Map())
 const pool=await c.build(p,at+3*ms,[])
 a.equal(calls,2);a.equal(pool.stale,true)
 a.ok(pool.items.length>0 && pool.items.every(i=>!(i.today||i.week||i.total)))
 await a.rejects(new Collector(api,memory,()=>true,new Map()).build(p,at+10*ms,[]),e=>e.status===429)
 api.list=async()=>{throw problem(401)}
 await a.rejects(new Collector(api,memory,()=>true,new Map()).build(p,at+3*ms,[]),e=>e.status===401)
})
await test('相似与收藏召回、筛选语言、只补全缺失的标签、超限分组',async()=>{
 const s=new Shelf(),b=book(35);setHeart(s,b,true);changeMode(s,1)
 const input=profileFor(s,true,at)
 a.ok(topics(input).length===2)
 const feeds=planSources(input,new Map(),true)
 a.equal(feeds.filter(s=>s.feed.kind==='topic').length,2)
 a.deepEqual(feeds.filter(s=>s.feed.kind==='chart').map(s=>s.feed.tag),[29963,29963,0])
 changeMode(s,2,b);const p=profileFor(s,true,at)
 a.equal(planSources(p,new Map(),true)[0].feed.kind,'related')
 a.equal(planSources(p,new Map(),false).some(s=>s.feed.kind==='related'),false)
 const api=provider(),c=new Collector(api,new Memory(),()=>true,new Map())
 const tmp=book(800);tmp.tagIds=Array.from({length:240},(_,i)=>2000+i)
 await c.resolve(p,[tmp],200)
 a.deepEqual(api.labels.map(ids=>ids.length),[100,100]);a.equal(p.known.has(2220),false)
 const pool=await c.build(p,at,[book(999)])
 a.equal(pool.items[0].related,true);a.equal(pool.items[0].book.id,'999')
 a.ok(pool.fits(p,at+1000));a.equal(pool.fits(p,at+14400000),false)
})
await test('反馈后只替换未显示部分，翻页竞态和已同步收藏',()=>{
 const s=new Shelf(),pool=batch(s,101,32),deck=queue(s).current
 deck.index=2;deck.furthest=4
 const keep=deck.cards.slice(0,5)
 react(s,deck.cards[2].id,'like')
 const job=adjustment(s,profileFor(s,false,at),at,pool)
 const items=run(job);a.equal(items.length,3)
 a.ok(!items.some(c=>keep.some(x=>x.id===c.id)))
 deck.furthest=5
 a.equal(replaceTail(s,deck,5,items,job.pool),false)
 deck.furthest=4
 a.ok(replaceTail(s,deck,5,items,job.pool))
 a.deepEqual(deck.cards.slice(0,5),keep)
 for(const i of [3,6])setHeart(s,s.titles[deck.cards[i].id],true)
 unseenFavorites(s);a.equal(deck.cards.length,7);a.equal(deck.cards[3].id,keep[3].id)
 const later=adjustment(s,profileFor(s,false,at+ms),at+ms,pool)
 a.ok(later.pool.every(c=>!(c.today||c.week||c.total)))
})
function fixture(api=provider()){
 const vm={activeTab:1,onScreen:true,screen:'home',shelf:new Shelf(),store:{cache:''},web:{api},tap(){},toast(){},
  persist(){this.saves=(this.saves||0)+1;return true},tab(i){this.activeTab=i;this.explore.resume()}}
 vm.explore=new ExploreModel(vm)
 return vm
}
await test('控制器退出栏目或切账号时丢弃迟到结果，无跨账号写入',async()=>{
 for(const reason of ['tab','owner','background']){
  const vm=fixture()
  const promise=vm.explore.request()
  a.equal(vm.explore.busy,true)
  if(reason==='owner'){vm.shelf=new Shelf();vm.shelf.owner='user-22';vm.explore.bind()}
  if(reason==='tab'){vm.activeTab=3;vm.explore.suspend()}
  if(reason==='background'){vm.onScreen=false;vm.explore.suspend()}
  await promise;a.equal(vm.explore.busy,false);a.equal(vm.saves,undefined)
  a.equal(queue(vm.shelf).current.cards.length,0)
 }
})
await test('控制器前台可见后才计入，取消、无痕及预取不计入，手动提升预取不重复调用',async()=>{
 const vm=fixture(),m=vm.explore
 await m.request()
 a.equal(m.deck.cards.length,12);a.deepEqual(vm.shelf.explore.seen,{})
 const id=m.item.id;m.display(id,true);m.display(id,false);await wait(205)
 a.deepEqual(vm.shelf.explore.seen,{})
 vm.incognito=true;m.display(id,true);m.vote(id,'like');await wait(205)
 a.deepEqual(vm.shelf.explore.seen,{});a.equal(vm.shelf.explore.feedback.length,0)
 vm.incognito=false;m.display(id,true);await wait(205)
 a.deepEqual(vm.shelf.explore.seen,{[id]:localDay()})
 const task=m.request(true)
 await m.request();await task
 a.equal(m.deck.batch,2);a.equal(m.state.previous.batch,1)
 a.deepEqual(vm.shelf.explore.seen,{[id]:localDay()})
 a.equal(vm.web.api.requests.length,3)
 m.swap();a.equal(m.item.id,id);m.swap();a.equal(m.review,false)
})
await test('屏蔽、撤销、连续反馈及预取结果失效',async()=>{
 const vm=fixture(),m=vm.explore;await m.request();await m.request(true)
 const first=m.item.id
 m.vote(first,'block');a.notEqual(first,m.item?.id);a.equal(m.reaction(first),'block')
 m.unvote(first);a.equal(m.reaction(first),'')
 const second=m.item.id;m.vote(second,'like');m.vote(second,'like')
 a.equal(m.reaction(second),'');m.vote(second,'skip','only')
 a.notEqual(m.item.id,second);a.equal(m.reaction(second),'skip')
 await wait(12);a.equal(m.deck.index,1)
 a.equal(m.deck.cards[0].id,second)
})
console.log('Total',passed,'passed. Production flow + controller with SDK adapters mocked.')
