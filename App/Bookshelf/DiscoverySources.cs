#nullable disable
namespace NativeShelf.Bookshelf;

using System.Security.Cryptography;
using System.Text;

// Short-lived, anonymous list responses. They never become a selection, a download,
// or a favorite. The key is a digest of the public route, not a user token.
sealed record DiscoveryPage(DateTimeOffset Saved,int Pages,Manga[] Books);
sealed class DiscoveryCache(string root){
 static string Hash(string route)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(route)));
 Catalog Open(){
  var c=new Catalog(root);
  try{c.Exec("CREATE TABLE IF NOT EXISTS explore_pages(id TEXT PRIMARY KEY,stamp INTEGER,value TEXT)");return c;}
  catch{c.Dispose();throw;}
 }
 public DiscoveryPage Get(string route){
  using var c=Open();
  var raw=c.Exec("SELECT value FROM explore_pages WHERE id=?",Hash(route)).SingleOrDefault();
  if(raw==null)return null;
  try{return JsonSerializer.Deserialize<DiscoveryPage>(raw);}catch(JsonException){return null;}
 }
 public void Put(string route,DiscoveryPage page){
  using var c=Open();
  c.Exec("INSERT OR REPLACE INTO explore_pages VALUES(?,?,?)",Hash(route),page.Saved.ToUnixTimeSeconds().ToString(),JsonSerializer.Serialize(page));
  c.Exec("DELETE FROM explore_pages WHERE id IN (SELECT id FROM explore_pages ORDER BY stamp DESC,rowid DESC LIMIT -1 OFFSET 48)");
 }
 public void Clear(){using var c=Open();c.Exec("DELETE FROM explore_pages");}
}
sealed class DiscoverySources{
 readonly Library db;
 readonly Discovery prefs;
 readonly Engine engine;
 readonly DiscoveryCache cache;
 readonly string home;
 readonly HashSet<int> editionDrops=[];
 readonly Feed mode;
 readonly int seed,round;
 readonly DateTimeOffset now;
 readonly DateOnly date;
 string scope;
 readonly Dictionary<int,Proposal> pool=[];
 readonly HashSet<int> blocked;
 readonly IEnumerable<int> localFiles;
 readonly Action<string> progress;
 readonly HashSet<string> lookedUp=[],freshCharts=[];
 readonly Dictionary<string,DiscoveryPage> savedPages=[];
 readonly List<string> warnings=[];
 bool offline;
 int live,stored;
 record Source(string Route,string Label,int Page,int Size,string Chart="",bool Related=false);
 public DiscoverySources(Library db,Engine engine,string home,IEnumerable<int> local,DateTimeOffset now,int round,Action<string> progress){
  this.db=db;this.engine=engine;this.now=now;this.round=round;this.progress=progress;cache=new(home);this.home=home;
  prefs=db.Explore;mode=prefs.Mode;seed=mode==Feed.Similar?prefs.Source:0;
  date=DateOnly.FromDateTime(now.LocalDateTime);scope=prefs.Scope(db);
  localFiles=local;
  blocked=prefs.Blocked(db,local,date,seed);
  offline=db.ReaderState.Options.Offline||db.Until>now;
  if(offline)warnings.Add(db.ReaderState.Options.Offline?"离线推荐，使用已有资料":"站点等待中，使用缓存");
 }
 int LabelId(string type,string name)=>db.Labels.FirstOrDefault(p=>p.Value.Type==type&&string.Equals(p.Value.Name,name,StringComparison.OrdinalIgnoreCase)).Key;
 Source Chart(string sort,string label,int page){
  int lang=scope==""?0:LabelId("language",scope);
  if(lang>0)return new($"galleries/tagged?tag_id={lang}&sort={sort}&page={page}&per_page=40",label,page,40,sort);
  var q=Uri.EscapeDataString(scope==""?"pages:>0":"language:"+scope);
  return new($"search?query={q}&sort={sort}&page={page}",label,page,25,sort);
 }
 IEnumerable<Source> Topics(){
  var books=mode==Feed.Similar?new[]{seed}:db.Favorites.Concat(prefs.Votes.Where(x=>x.Value.Value>0).Select(x=>x.Key)).Distinct().ToArray();
  var ids=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
  foreach(var (id,label) in db.Labels)ids.TryAdd(label.Type+":"+label.Name,id);
  var excluded=prefs.ExclusionSet();
  var labels=new Dictionary<(string type,int id),HashSet<int>>();
  foreach(int id in books){
   if(prefs.Hidden(id)||!db.Items.TryGetValue(id,out var book))continue;
   foreach(var (type,values) in book.Tags){
    if(!DiscoveryRanker.Types.Contains(type))continue;
    foreach(var name in values){
     if(string.IsNullOrWhiteSpace(name)||excluded.Contains(name)||excluded.Contains(type+":"+name))continue;
     if(!ids.TryGetValue(type+":"+name,out int tag)||tag<=0)continue;
     if(!labels.TryGetValue((type,tag),out var owners))labels[(type,tag)]=owners=[];
     owners.Add(id);
    }
   }
  }
  var boost=new Dictionary<int,double>();
  if(mode!=Feed.Similar){
   foreach(var (id,vote) in prefs.Votes.Where(x=>x.Value.Value>0).OrderByDescending(x=>x.Value.At).Take(80))
    boost[id]=Math.Pow(.5,Math.Max(0,(now-vote.At).TotalDays)/30);
   if(prefs.UseReading)foreach(var visit in db.Visits.Where(v=>v.Total>0&&v.Page>=v.Total*.5).Take(40)){
    var strength=Math.Pow(.5,Math.Max(0,(now.LocalDateTime-visit.At).TotalDays)/14);
    boost[visit.Id]=Math.Max(boost.GetValueOrDefault(visit.Id),.25*strength);
   }
  }
  var types=mode==Feed.Similar?new[]{"character","artist","parody","group","tag"}:new[]{"artist","parody","tag","character","group"};
  int step=round+(mode==Feed.Similar?0:date.DayNumber);
  int start=step%types.Length;
  var represented=new HashSet<int>();
  string sort=round%2==0?"popular":"date";
  Source Link((string type,int id) t)=>new($"galleries/tagged?tag_id={t.id}&sort={sort}&page=1&per_page=32","匹配"+DiscoveryRanker.Names[Array.IndexOf(DiscoveryRanker.Types,t.type)],1,32);
  if(RustCore.Available){
   var selected=RustCore.Discovery<int[]>(new {
    op="topics",mode=(int)mode,day=date.DayNumber,round,
    rotation=new {variety=prefs.Variety>0,boost=boost.Select(x=>new object[]{x.Key,x.Value}),
     labels=labels.Select(t=>new {id=t.Key.id,kind=Array.IndexOf(DiscoveryRanker.Types,t.Key.type),owners=t.Value})}
   });
   foreach(int id in selected)yield return Link((db.Labels[id].Type,id));
   yield break;
  }
  // A new explicit like can otherwise be lost among thousands of earlier
  // saves before ranking even begins. Spend at most one existing topic slot
  // on it. A second slot still reflects the broader collection.
  int focused=0;
  if(mode==Feed.Favorites&&boost.Count!=0){
   var interests=boost.Where(x=>x.Value>=.5&&db.Items.ContainsKey(x.Key)).OrderByDescending(x=>x.Value)
    .ThenBy(x=>x.Key).Take(5).ToArray();
   if(interests.Length>0){
    int id=interests[round%interests.Length].Key;
    var topics=labels.Where(pair=>pair.Value.Contains(id))
     .OrderBy(pair=>pair.Key.type switch{"artist"=>0,"character"=>1,"parody"=>2,"tag"=>3,_=>4})
     .ThenBy(pair=>pair.Value.Count).ThenBy(pair=>pair.Key.id).Take(10).ToArray();
    if(topics.Length>0){
     var choice=topics[round/interests.Length%topics.Length];
     focused=choice.Key.id;represented.UnionWith(choice.Value);
     yield return Link(choice.Key);
    }
   }
  }
  foreach(var type in types.Skip(start).Concat(types.Take(start))){
   // Use the same number of typed-tag requests. Make a second topic more
   // likely to represent a different part of the collection than the first.
   double Support(HashSet<int> owners){
    double overlap=represented.Count==0?0:owners.Count(represented.Contains)/(double)owners.Count;
    double interest=owners.Sum(id=>boost.GetValueOrDefault(id));
    return Math.Log(1+owners.Count+3*interest)*(1-.75*overlap);
   }
   var options=labels.Where(g=>g.Key.type==type&&g.Key.id!=focused).OrderByDescending(g=>Support(g.Value)).ThenBy(g=>g.Key.id).Take(36).ToArray();
   if(options.Length==0)continue;
   int width=Math.Min(options.Length,mode==Feed.Similar?12:8);
   bool explore=mode!=Feed.Similar&&prefs.Variety>0&&options.Length>width&&step%5==2;
   int pick=explore?width+step/5%(options.Length-width):(step/5+step%5)%width;
   var t=options[pick];represented.UnionWith(t.Value);
   yield return Link(t.Key);
  }
 }
 IEnumerable<Source> Plan(){
  int page=1+round%10;
  if(mode==Feed.Similar)yield return new($"galleries/{seed}/related","查找相关作品",1,5,Related:true);
  if(mode!=Feed.Daily)foreach(var s in Topics().Take(2))yield return s;
  yield return Chart("popular-today","今日热门",page);
  yield return Chart("popular-week","本周热门",page);
  yield return Chart("popular","总热门",page);
  if(mode==Feed.Daily){
   foreach(var s in Topics().Take(1))yield return s;
  }
 }
 static bool Listed(JsonElement row)=>row.ValueKind==JsonValueKind.Object&&row.TryGetProperty("id",out var id)&&id.TryGetInt32(out var num)&&num>0&&
   (!row.TryGetProperty("blacklisted",out var black)||black.ValueKind!=JsonValueKind.True);
 async Task<DiscoveryPage> Fetch(Source src,CancellationToken ct,bool warming=false){
  var raw=await engine.PublicCatalog(src.Route,ct);ct.ThrowIfCancellationRequested();
  if(!raw.TryGetProperty("result",out var result)||result.ValueKind!=JsonValueKind.Array)throw new InvalidDataException("推荐列表格式已变化");
  var books=new List<Manga>();
  foreach(var row in result.EnumerateArray()){
   if(!Listed(row)){books.Add(null);continue;}
   var m=Manga.Read(row);
   if(row.TryGetProperty("is_favorited",out var saved)&&saved.ValueKind==JsonValueKind.True){
    if(warming)return null;
    prefs.Collected.Add(m.Id);blocked.Add(m.Id);pool.Remove(m.Id);
    if(!db.Items.TryGetValue(m.Id,out var prior)){db.Items[m.Id]=m;db.MapTags([m.Id]);}
    else if(prior.Title==""&&prior.JP=="")Manga.Read(row,prior);
    books.Add(null);continue;
   }
   books.Add(m);
  }
  var pages=raw.TryGetProperty("num_pages",out var n)&&n.TryGetInt32(out var count)?count:0;
  return new(now,pages,books.ToArray());
 }
 void Problem(Exception ex){
  if(ex is Halt){offline=true;warnings.Add(db.Until>DateTimeOffset.UtcNow?"站点限流，使用缓存":"网络受限，使用可用资料");}
  else warnings.Add("部分来源暂不可用");
 }
 string CacheKey(Source src)=>src.Chart!=""&&src.Page==1?"trend/"+scope+"/"+src.Chart:src.Route;
 // Cache only the public first source. Eligibility and exposure belong to Build.
 internal async Task WarmChart(CancellationToken ct){
  if(offline)return;
  var src=Chart("popular-today","今日热门",1+round%10);
  string key=CacheKey(src);
  var old=cache.Get(key);
  if(old!=null&&old.Saved<=now&&(now-old.Saved).TotalHours<4&&DateOnly.FromDateTime(old.Saved.LocalDateTime)==date)return;
  var page=await Fetch(src,ct,warming:true);
  ct.ThrowIfCancellationRequested();
  if(page!=null)cache.Put(key,page);
 }
 async Task Gather(Source src,CancellationToken ct,bool cachedOnly=false){
  ct.ThrowIfCancellationRequested();
  if(lookedUp.Contains(src.Route))return;
  string cacheKey=CacheKey(src);
  if(!savedPages.TryGetValue(cacheKey,out var page))savedPages[cacheKey]=page=cache.Get(cacheKey);
  bool Fresh(DiscoveryPage old)=>old!=null&&old.Saved<=now&&(now-old.Saved).TotalHours<(src.Chart switch{"popular-today"=>4,"popular-week"=>12,_=>24})&&
   (src.Chart!="popular-today"||DateOnly.FromDateTime(old.Saved.LocalDateTime)==date);
  if(cachedOnly&&!Fresh(page))return;
  lookedUp.Add(src.Route);progress(src.Label);
  if(!Fresh(page)&&!offline){
   try{
    var fresh=await Fetch(src,ct);page=fresh;live++;
    savedPages[cacheKey]=page;cache.Put(cacheKey,page);
   }catch(Exception ex)when(ex is not OperationCanceledException){Problem(ex);}
  }else if(page!=null)stored++;
  ct.ThrowIfCancellationRequested();
  if(page==null||(now-page.Saved).TotalDays>7)return;
  bool valid=Fresh(page);
  if(valid&&src.Chart!="")freshCharts.Add(src.Chart);
  if(!valid)warnings.Add("已过期的榜单仅用于选书");
  for(int i=0;i<page.Books.Length;i++){
   var book=page.Books[i];if(book==null||blocked.Contains(book.Id))continue;
   int rank=(src.Page-1)*src.Size+i+1;
   var heat=pool.TryGetValue(book.Id,out var prior)?prior.Rank:new Ranking(Scope:scope);
   if(valid)heat=src.Chart switch{
    "popular-today"=>heat with{Today=heat.Today>0?Math.Min(heat.Today,rank):rank},
    "popular-week"=>heat with{Week=heat.Week>0?Math.Min(heat.Week,rank):rank},
    "popular"=>heat with{Total=heat.Total>0?Math.Min(heat.Total,rank):rank},
    _=>heat
   };
   if(src.Related)heat=heat with{Related=true};
   if(db.Items.TryGetValue(book.Id,out var cached)&&cached.Thumbs.Length>0&&cached.Tags.Count>0)book=cached;
   pool[book.Id]=new(book,heat);
  }
 }
 static bool HasFeatures(Manga b)=>b.Tags.Any(p=>DiscoveryRanker.Types.Contains(p.Key)&&p.Value.Length>0);
 async Task Resolve(IEnumerable<Manga> books,int limit,CancellationToken ct){
  var group=books.Where(m=>m.TagIds.Length>0&&m.Thumbs.Length==0).ToArray();
  var missing=group.SelectMany(m=>m.TagIds).Where(n=>n>0&&!db.Labels.ContainsKey(n)).GroupBy(n=>n).OrderByDescending(g=>g.Count()).Select(g=>g.Key).Chunk(100).Take(limit).ToArray();
  for(int i=0;i<missing.Length&&!offline;i++){
   progress($"补全标签  {i+1} / {missing.Length}");
   try{
    var tags=await engine.PublicCatalog("tags/ids?ids="+string.Join(",",missing[i]),ct);
    ct.ThrowIfCancellationRequested();db.LearnLabels(tags);
   }catch(Exception ex)when(ex is not OperationCanceledException){Problem(ex);break;}
  }
  foreach(var m in group){
   var dict=m.TagIds.Where(db.Labels.ContainsKey).Select(id=>db.Labels[id]).GroupBy(t=>t.Type).ToDictionary(g=>g.Key,g=>g.Select(t=>t.Name).Distinct().ToArray());
   if(dict.Count>0)m.Tags=dict;
  }
 }
 async Task Prepare(CancellationToken ct){
  if(mode==Feed.Similar){
   if(seed<=0)throw new InvalidOperationException("从一本作品的详情或阅读页开始探索。");
   var m=db.Item(seed);
   if(!HasFeatures(m))await Resolve([m],1,ct);
   if(!HasFeatures(m)&&!offline){
    progress("读取当前作品的标签");
    try{await engine.Detail(db,seed,ct);}catch(Exception ex)when(ex is not OperationCanceledException){Problem(ex);}
   }
   if(!HasFeatures(m))warnings.Add("当前作品资料不完整");
  }else{
   var books=db.Favorites.Where(db.Items.ContainsKey).Select(id=>db.Items[id]).ToArray();
   if(books.Length>0){
    var incomplete=books.Where(b=>!HasFeatures(b)).Take(40).ToArray();
    await Resolve(incomplete,0,ct);
    if(!books.Any(HasFeatures))await Resolve(incomplete,2,ct);
   }
   if(books.Length>0&&!books.Any(HasFeatures)){
    foreach(var b in books.Take(2)){
     if(offline)break;
     progress("读取收藏偏好");
     try{await engine.Detail(db,b.Id,ct);}catch(Exception ex)when(ex is not OperationCanceledException){Problem(ex);}
    }
    if(!books.Any(HasFeatures))warnings.Add("收藏资料不足，先按热度推荐");
   }
  }
 }
 void Remember(List<Offer> picks){
   foreach(var offer in picks){
    var b=pool[offer.Id].Book;
    if(!db.Items.TryGetValue(b.Id,out var existing))db.Items[b.Id]=b;
    else if(existing!=b){
     if(existing.Title=="")existing.Title=b.Title;if(existing.JP=="")existing.JP=b.JP;
     if(existing.Pretty=="")existing.Pretty=b.Pretty;
     if(existing.Cover=="")existing.Cover=b.Cover;if(existing.Pages==0)existing.Pages=b.Pages;
     if(b.Likes>0||b.HasVoteCount){existing.Likes=b.Likes;existing.HasVoteCount=b.HasVoteCount;}
     if(existing.TagIds.Length==0)existing.TagIds=b.TagIds;
     if(existing.Tags.Count==0||existing.Thumbs.Length==0&&b.Tags.Count>0)existing.Tags=b.Tags;
    }
   }
 }
 async Task<Proposal[]> Eligible(CancellationToken ct,bool provisional=false){
  var list=pool.Values.Where(Matched).ToArray();
  if(!prefs.FilterEditions)return list;
  await db.Editions.Prepare(home,list.Select(x=>x.Book),seed,ct);
  // A favorite may have been added while cached images were being checked.
  db.Editions.Refresh();
  var available=new List<Proposal>(list.Length);
  foreach(var item in list){
   var book=item.Book;
   if(!Matched(item))continue;
   if(db.Editions.Reject(book,seed)){editionDrops.Add(book.Id);continue;}
   editionDrops.Remove(book.Id);
   if(provisional&&book.TagIds.Any(id=>!db.Labels.ContainsKey(id))&&db.Editions.AwaitCredits(book,seed))continue;
   available.Add(item);
  }
  return available.ToArray();
 }
 bool Matched(Proposal p){
  if(blocked.Contains(p.Book.Id)||!prefs.Allowed(p.Book,db)||prefs.Hidden(p.Book.Id)||prefs.Collected.Contains(p.Book.Id)||prefs.OtherEditions.ContainsKey(p.Book.Id))return false;
  if(mode!=Feed.Similar||p.Rank.Related)return true;
  if(!db.Items.TryGetValue(seed,out var src)||!HasFeatures(src))return false;
  // For this mode always retain a real link to the original title.
  if(DiscoveryRanker.Types.Skip(1).Any(type=>p.Book.Tags.GetValueOrDefault(type,[]).Intersect(src.Tags.GetValueOrDefault(type,[]),StringComparer.OrdinalIgnoreCase).Any()))return true;
  var sourceTags=src.Tags.GetValueOrDefault("tag",[]);
  return sourceTags.Length>0&&p.Book.Tags.GetValueOrDefault("tag",[]).Intersect(sourceTags,StringComparer.OrdinalIgnoreCase).Take(2).Count()>=Math.Min(2,sourceTags.Length);
 }
 int UniqueCount(Proposal[] choices,int target){
  var selected=new List<Manga>();
  foreach(var c in choices){
   if(selected.Any(m=>db.Editions.Repeat(c.Book,m,false)))continue;
   selected.Add(c.Book);
   if(selected.Count==target)break;
  }
  return selected.Count;
 }
 async Task<Trail> Arrange(Proposal[] choices,int target,Trail preview,CancellationToken ct){
  var ranker=await DiscoveryRanker.Prepare(db,mode,seed,choices,now,round,preview,ct);
  ct.ThrowIfCancellationRequested();
  // Reading or voting may have advanced the provisional queue while the
  // CPU work ran. Freeze the actual viewed prefix just before publication.
  var prefix=preview==null?[]:preview.List.Take(preview.Furthest+1).ToList();
  var settled=prefix.Select(o=>o.Id).ToHashSet();
  // Exclusions can change while the request or worker is in flight, and
  // also while a provisional list is suspended. Its unseen tail can compete
  // again, but never overrides a new favorite, local file or explicit choice.
  var skip=prefs.Blocked(db,localFiles,date,seed,replacing:preview);
  if(prefs.FilterEditions)db.Editions.Refresh();
  bool StillEligible(Proposal p){
   if(settled.Contains(p.Book.Id)||skip.Contains(p.Book.Id)||!Matched(p))return false;
   if(!prefs.FilterEditions||!db.Editions.Reject(p.Book,seed))return true;
   editionDrops.Add(p.Book.Id);return false;
  }
  var picks=ranker.Rank(choices.Where(StillEligible),target-prefix.Count,prefix.Select(o=>o.Id),db.Editions);
  Remember(picks);
  return new(){FilteredEditions=editionDrops.Count+ranker.Collapsed.Count,List=[..prefix,..picks],SavedHere=preview?.SavedHere.Where(settled.Contains).ToHashSet()??[],Seed=seed,Date=date,Round=round,Pool=choices.Length+editionDrops.Count+prefix.Count(o=>!pool.ContainsKey(o.Id)),
   Position=Math.Min(preview?.Position??0,prefix.Count),Furthest=preview?.Furthest??-1,Status=string.Join(" · ",warnings.Distinct().Take(2))};
 }
 public async Task<Trail> Build(CancellationToken ct,Action<Trail> first=null,Trail resume=null){
  engine.QuickRequest.Value=true;
  try{
   ct.ThrowIfCancellationRequested();
   int target=Math.Clamp(prefs.Size,1,24);
   db.Editions.Images.NewPass();
   // Explicitly restored candidates are eligible again, even if their
   // original chart page has expired. All normal user filters still apply.
   foreach(int id in prefs.KeepSeparate){
    if(blocked.Contains(id)||!prefs.EditionLog.TryGetValue(id,out var review))continue;
    pool[id]=new(db.Items.GetValueOrDefault(id)??EditionSkip.Summary(review.Candidate),new());
   }
   Trail preview=resume;
   // When reopening a partially filled queue, preserve every displayed slot.
   if(resume!=null){
    foreach(var o in resume.List.Skip(resume.Furthest+1)){
     if(!db.Items.TryGetValue(o.Id,out var m)||prefs.Recent(o.Id,date)||prefs.Collected.Contains(o.Id)||prefs.OtherEditions.ContainsKey(o.Id)||prefs.Hidden(o.Id))continue;
     blocked.Remove(o.Id);
     pool[o.Id]=new(m,resume.Date==date?o.Rank:new Ranking(Related:o.Rank.Related));
    }
   }
   bool triedLabels=false;
   async Task ShowFirst(bool cachedOnly){
    ct.ThrowIfCancellationRequested();
    if(first==null||pool.Count==0||preview?.List.Count>=target||offline)return;
    // Existing labels, rankings and the site's related links are enough
    // for a first pass. Always apply hard language and exclusion rules.
    await Resolve(pool.Values.Select(p=>p.Book),0,ct);
    var ready=await Eligible(ct,true);
    if(ready.Length==0&&!cachedOnly&&!triedLabels){
     triedLabels=true;
     await Resolve(pool.Values.Select(p=>p.Book),1,ct);
     ready=await Eligible(ct,true);
    }
    if(ready.Length<=(preview?.List.Count??0))return;
    if(mode==Feed.Similar&&cachedOnly&&db.Items.TryGetValue(seed,out var src)&&!ready.Any(p=>p.Rank.Related||DiscoveryRanker.Types.Skip(1).Any(type=>p.Book.Tags.GetValueOrDefault(type,[]).Intersect(src.Tags.GetValueOrDefault(type,[])).Any())))return;
    var staged=await Arrange(ready,target,preview,ct);
    if(staged.List.Count<=(preview?.List.Count??0))return;
    preview=staged;preview.Preliminary=true;
    ct.ThrowIfCancellationRequested();first(preview);
   }
   // A reader link can yield useful results even when the source's own
   // metadata is absent. Do not wait on a separate detail request first.
   if(mode==Feed.Similar&&seed>0&&!HasFeatures(db.Item(seed))){
    await Resolve([db.Item(seed)],0,ct);
    if(!HasFeatures(db.Item(seed))){
     await Gather(new($"galleries/{seed}/related","查找相关作品",1,5,Related:true),ct);
     await ShowFirst(false);
    }
   }
   await Prepare(ct);scope=prefs.Scope(db);
   var plan=Plan().ToArray();
   foreach(var src in plan)await Gather(src,ct,true);
   // Reuse unseen candidates from recent rounds in the same language.
   // Step further into the charts periodically or when the reservoir is low.
   if(round>0){
    foreach(int n in new[]{1+((round-1)%10),1}.Distinct())
     foreach(var src in plan.Where(s=>s.Chart!=""&&s.Page!=n))
      await Gather(Chart(src.Chart,src.Label,n),ct,true);
   }
   bool reuse=false;
   if(round>0&&round%3!=0&&freshCharts.Count==3){
    await Resolve(pool.Values.Select(p=>p.Book),0,ct);
    reuse=(await Eligible(ct)).Length>=target*3;
   }
   var pending=plan.Where(s=>!lookedUp.Contains(s.Route)&&(!reuse||s.Chart=="")).ToArray();
   if(pending.Length>0||pool.Values.Any(p=>p.Book.TagIds.Any(id=>!db.Labels.ContainsKey(id))))await ShowFirst(true);
   foreach(var src in pending){
    await Gather(src,ct);
    await ShowFirst(false);
   }
   if(offline&&round>0){
    foreach(var sort in new[]{"popular-today","popular-week","popular"})await Gather(Chart(sort,"读取榜单缓存",1),ct);
   }
   // Keep existing, non-favorite metadata as a fallback when the network is unavailable.
   if(offline||pool.Count<target*2)
    foreach(var m in db.Items.Values.Where(m=>!blocked.Contains(m.Id)&&!pool.ContainsKey(m.Id)&&HasFeatures(m)).Take(200))
     pool[m.Id]=new(m,new());
   await Resolve(pool.Values.Select(p=>p.Book),prefs.HasExclusions?6:2,ct);
   var choices=await Eligible(ct);
   if((choices.Length<target||prefs.FilterEditions&&UniqueCount(choices,target)<target)&&!offline){
    int next=1+(round+1)%10;
    await Gather(Chart("popular-week","补充本周热门",next),ct);
    if(mode==Feed.Similar){
     foreach(var src in Topics().Skip(2).Take(1))await Gather(src,ct);
    }else await Gather(new($"galleries?page={next}&per_page=50","补充近期作品",next,50),ct);
    await Resolve(pool.Values.Select(p=>p.Book),2,ct);choices=await Eligible(ct);
   }
   ct.ThrowIfCancellationRequested();
   if(choices.Length==0&&preview==null&&editionDrops.Count>0)throw new InvalidOperationException($"自动跳过了 {editionDrops.Count} 本疑似同作。可在「探索记录 → 自动去重」中对照或恢复。");
   if(choices.Length==0&&preview==null)throw new InvalidOperationException((warnings.FirstOrDefault()??"暂时没有符合条件的新作品")+"。可稍后重试，或在推荐设置中调整语言和排除项。");
   progress("排列本轮作品");
   if(live==0&&stored>0&&warnings.Count==0)warnings.Add("复用缓存");
   if(mode==Feed.Daily&&db.Favorites.Count==0)warnings.Add("暂无收藏，先从热门开始");
   if(preview!=null)Remember(preview.List.Take(preview.Furthest+1).Where(o=>pool.ContainsKey(o.Id)).ToList());
   var result=await Arrange(choices,target,preview,ct);
   var finalists=result.List.Where(o=>pool.ContainsKey(o.Id)).Select(o=>pool[o.Id].Book).ToArray();
   if(!offline&&finalists.Any(b=>b.Thumbs.Length==0&&b.TagIds.Any(id=>!db.Labels.ContainsKey(id)))){
    await Resolve(finalists,1,ct);
    ct.ThrowIfCancellationRequested();
    choices=await Eligible(ct);
    result=await Arrange(choices,target,preview,ct);
   }
   if(result.List.Any(p=>db.Items.TryGetValue(p.Id,out var b)&&b.Thumbs.Length==0&&b.TagIds.Any(id=>!db.Labels.ContainsKey(id))))
    result.Status=(result.Status==""?"":result.Status+" · ")+"部分标签待补全";
   return result;
  }finally{engine.QuickRequest.Value=false;}
 }
}
