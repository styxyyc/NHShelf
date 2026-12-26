#nullable disable
namespace NativeShelf.Bookshelf;

using System.Net.Http.Headers;

sealed class FeedFixture:HttpMessageHandler{
 public bool Throttle,Delay,Fail;
 public int RelatedSize=32;
 public TaskCompletionSource Continue;
 public Task<HttpResponseMessage> Catalog(HttpRequestMessage req,CancellationToken token)=>SendAsync(req,token);
 public List<string> Calls=[];
 public static readonly Dictionary<int,LabelData> Labels=new(){
  [1]=new("language","chinese"),[2]=new("language","english"),
  [10]=new("artist","叶青"),[11]=new("artist","木野"),[12]=new("artist","春日"),
  [13]=new("artist","白露"),[14]=new("artist","浅野"),[15]=new("artist","云山"),
  [20]=new("tag","夏日"),[21]=new("tag","城市"),[22]=new("tag","旅行"),[23]=new("tag","校园"),
  [24]=new("tag","森林"),[25]=new("tag","日常"),[26]=new("tag","科幻"),
  [30]=new("character","飞鸟"),[31]=new("character","小树"),
  [40]=new("parody","星海漫游"),[41]=new("parody","星夜物语"),
  [50]=new("group","飞行社"),[51]=new("group","蓝色画室")
 };
 public static int[] TagIds(int i)=>[i%5==0?2:1,10+i%6,20+i%3,23+i%4,30+i%2,40+i/5%2,50+i/3%2];
 public static Manga Book(int id){
  var m=new Manga{Id=id,Title="篇章 "+id,Pages=28,Likes=180,TagIds=TagIds(id),Cover="galleries/"+id+"/thumb.webp"};
  m.Tags=m.TagIds.Select(i=>Labels[i]).GroupBy(t=>t.Type).ToDictionary(g=>g.Key,g=>g.Select(v=>v.Name).ToArray());
  return m;
 }
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
  if(req.Headers.Authorization!=null||req.Method!=HttpMethod.Get)throw new Exception("unexpected credentials or mutation");
  if(req.RequestUri.Host!="nhentai.net")throw new Exception("unexpected media request");
  var path=req.RequestUri.PathAndQuery;Calls.Add(path);
  if(Delay)await Task.Delay(1500,ct);
  if(Continue!=null&&path.Contains("popular-week"))await Continue.Task.WaitAsync(ct);
  var res=new HttpResponseMessage(HttpStatusCode.OK);
  if(Throttle){res.StatusCode=HttpStatusCode.TooManyRequests;res.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(850));return res;}
  if(Fail){res.StatusCode=HttpStatusCode.ServiceUnavailable;return res;}
  if(path.StartsWith("/api/v2/tags/ids?")){
   var ids=path.Split('=')[1].Split(',').Select(int.Parse).ToArray();
   if(ids.Length>100)throw new Exception("oversized tag lookup");
   res.Content=new StringContent(JsonSerializer.Serialize(ids.Where(Labels.ContainsKey).Select(id=>new{id,name=Labels[id].Name,type=Labels[id].Type})));
  }else if(path.StartsWith("/api/v2/galleries/")&&Regex.IsMatch(path,@"/\d+$")){
   var id=int.Parse(path.Split('/').Last());
   res.Content=new StringContent(JsonSerializer.Serialize(new{id,title=new{english="风与海的来信"},tags=TagIds(id).Select(n=>new{id=n,type=Labels[n].Type,name=Labels[n].Name}),pages=Array.Empty<object>()}));
  }else{
   var page=Regex.Match(path,@"[?&]page=(\d+)");var offset=page.Success?int.Parse(page.Groups[1].Value)*100:100;
   int start=path.Contains("related")?820:path.Contains("popular-today")?0:path.Contains("popular-week")?14:path.Contains("per_page=32")?46:31;
   string[] names=["夏日列车与海风","山间小镇的周末","星海漫游记","夜航手记","喧闹的图书馆","风吹过的街道","一场远行","海边假日"];
   res.Content=new StringContent(JsonSerializer.Serialize(new{num_pages=20,result=Enumerable.Range(start+offset,path.Contains("related")?RelatedSize:32).Select(i=>new{id=i,english_title=names[i%names.Length]+"    Vol. "+i,japanese_title="",num_favorites=3150+i*7,num_pages=i%40+20,thumbnail="galleries/"+i+"/thumb.webp",blacklisted=i==109,tag_ids=TagIds(i)})}));
  }
  return res;
 }
}
internal partial class Shelf{
 internal bool ObservedInQueue(int id)=>Picks.Collected.Contains(id);
 // Native reader and queue return are covered by the integrated window fixture.
 static void CheckRanker(){
  var lib=new Library{Favorites=[1]};lib.Explore.Variety=0;
  var m=lib.Items[1]=FeedFixture.Book(1);
  var now=new DateTimeOffset(2026,12,12,10,0,0,TimeSpan.Zero);
  var today=DateOnly.FromDateTime(now.LocalDateTime);
  lib.Explore.Seen[40]=today.AddDays(-14);lib.Explore.Seen[41]=today.AddDays(-13);
  Assert(!lib.Explore.Recent(40,today)&&lib.Explore.Recent(41,today),"recent window");
  lib.Explore.Observe(lib);lib.Retired.Add(201);lib.Explore.Observe(lib);lib.Retired.Clear();
  Assert(lib.Explore.Blocked(lib,[204],today,203).IsSupersetOf([1,41,201,203,204]),"ever favorites and sources");
  int Top(Feed mode,params Proposal[] candidates)=>new DiscoveryRanker(lib,mode,mode==Feed.Similar?1:0,candidates.Select(x=>x.Book),now,0).Rank(candidates,1).Single().Id;
  for(int i=0;i<5;i++){
   var x=new Manga{Id=11};var y=new Manga{Id=12};
   var type=DiscoveryRanker.Types[i];y.Tags[type]=m.Tags[type];
   foreach(var mode in new[]{Feed.Similar,Feed.Favorites})Assert(Top(mode,new(x,new()),new(y,new()))==12,"ranking "+type);
  }
  foreach(var r in new[]{new Ranking(1),new Ranking(Week:1),new Ranking(Total:1)})
   Assert(Top(Feed.Daily,new(new Manga{Id=11},new()),new(new Manga{Id=12},r))==12,"chart");
  var a=FeedFixture.Book(61);var b=new Manga{Id=62,Tags=new(){["artist"]=["远山"]}};
  Assert(Top(Feed.Similar,new(a,new()),new(b,new(1,1,1)))==61,"similar before popularity");
  lib.Explore.Votes[1]=new(-1,now);
  Assert(Top(Feed.Favorites,new(a,new()),new(b,new()))==62,"negative");
  lib.Explore.Votes[1]=new(1,now);
  Assert(Top(Feed.Favorites,new(a,new()),new(b,new()))==61,"positive");
  lib.Explore.Votes.Clear();lib.Favorites.Clear();lib.Visits=[new(1,28,28,now.LocalDateTime)];
  Assert(Top(Feed.Daily,new(a,new()),new(b,new(Week:50)))==61,"read feedback");
  lib.Explore.UseReading=false;
  Assert(Top(Feed.Daily,new(a,new()),new(b,new(Week:50)))==62,"opt out");
  lib.Explore.Language=1;Assert(!lib.Explore.Allowed(FeedFixture.Book(10),lib),"language");
  lib.Labels=new(FeedFixture.Labels);lib.Explore.Exclude="artist:木野，森林";Assert(!lib.Explore.Allowed(a,lib),"negative filter");
  lib.Explore.Exclude="无";lib.Labels.Remove(11);Assert(!lib.Explore.Allowed(a,lib),"unresolved tags");
  lib.Explore.Exclude="";lib.Explore.Variety=18;
  var rows=Enumerable.Range(200,80).Select(i=>new Proposal(FeedFixture.Book(i),new())).ToArray();
  int[] Batch(int n)=>new DiscoveryRanker(lib,Feed.Daily,0,rows.Select(x=>x.Book),now,n).Rank(rows,12).Select(x=>x.Id).ToArray();
  Assert(Batch(0).SequenceEqual(Batch(0))&&!Batch(0).SequenceEqual(Batch(1)),"seeded random");
  var names=Batch(0).Select(i=>FeedFixture.Book(i).Tag("artist")).ToArray();
  Assert(names.Distinct().Count()>=4&&!names.Zip(names.Skip(1)).Any(p=>p.First==p.Second),"diversity");
 }
 static void CheckExplore(string dir,string root){
  CheckRanker();
  var path=Path.Combine(root,"discovery");Directory.CreateDirectory(Path.Combine(path,"thumbs"));
  var db=new Library{Folder=path,Favorites=[101,102,103],Retired=[104],Queue=[105],Pick=[106],AutoCache=false};
  // 100 is the first row of the chart and is otherwise valid. Exercise
  // completed-book exclusion without relying on its old incidental rank.
  db.Visits.Add(new(100,28,28,DateTime.Now));
  db.Explore.Collected.Add(107);db.CursorState=new(2,2,[108],true);
  db.Labels=new(FeedFixture.Labels);db.Labels.Remove(26);
  foreach(int i in db.Favorites)db.Items[i]=FeedFixture.Book(i);
  db.Save(path);

  foreach(int i in Enumerable.Range(100,80))File.Copy(Path.Combine(root,"thumbs",(1+i%6)+"-thumb.webp"),Path.Combine(path,"thumbs",i+"-thumb.webp"));
  var fixture=new FeedFixture();
  var t=new Shelf(path,fixture);t.key="test";t.Go(ExploreView);
  void Wait(){Pump(()=>t.exploring==null);Assert(t.Journey is {List.Count:>0},"no queue "+t.exploreError);}
  Wait();
  var daily=t.Journey;
  Assert(daily.List.Count==12&&daily.List.All(o=>o.Id>=110)&&daily.List.Select(o=>o.Id).Distinct().Count()==12,"hard exclusions: "+string.Join(",",daily.List.Select(o=>o.Id)));
  Assert(t.db.Queue.SequenceEqual(new[]{105})&&t.db.Pick.SequenceEqual(new[]{106}),"read-only discovery");
  Assert(fixture.Calls.Any(x=>x.Contains("tags/ids"))&&fixture.Calls.Any(x=>x.Contains("popular-today"))&&fixture.Calls.Any(x=>x.Contains("popular-week")),"charts & labels");
  t.db.CursorState=null;t.Save();t.Render();
  Pump(()=>t.front.IsCompleted);
  t.Shot(Path.Combine(dir,"explore.png"));t.Shot(Path.Combine(dir,"explore-small.png"),900,580);
  t.ExploreSettings();t.Shot(Path.Combine(dir,"recommend-options.png"));t.ClosePane();
  int first=daily.Current;
  var original=daily.List.Select(o=>o.Id).ToArray();
  t.Vote(1);Assert(daily.Current==first&&t.Picks.Votes[first].Value==1,"vote");
  t.MoveOffer(1);
  int second=daily.Current;
  t.MoveOffer(-1);Assert(first==daily.Current,"back");
  t.MoveOffer(1);t.Vote(-1);Assert(t.Picks.Hidden(second)&&daily.Position==2,"hide and advance");
  var third=daily.Current;
  t.Go(1);t.Go(ExploreView);Assert(t.Journey.Current==third,"go back to trail");
  // 4.0 writes only row 1. Simulate an old session by replacing that row.
  using(var catalog=new Catalog(path)){
   var settings=catalog.Exec("SELECT value FROM settings WHERE id=1").Single();
   Assert(!settings.Contains("\"Explore\""),"legacy settings separation");
   catalog.Exec("INSERT OR REPLACE INTO settings VALUES(1,?)",settings);
  }
  var calls=fixture.Calls.Count;t.Close();
  t=new Shelf(path,fixture);t.Go(ExploreView);Wait();
  Assert(t.Journey.Current==third&&t.Picks.Hidden(second)&&fixture.Calls.Count==calls,"restart");
  t.db.Favorites.Insert(0,third);t.Save();t.Render();Assert(t.Journey.Current!=third,"new favorite skipped");
  t.SelectFeed(Feed.Favorites);Wait();
  var fromFav=t.Journey.List.Select(o=>o.Id).ToArray();Assert(!fromFav.Intersect(original).Any(),"feed separation");
  t.ChooseSource();t.drawer.Children.OfType<DockPanel>().First().Children.OfType<TextBox>().Single().Text="https://nhentai.net/g/700/";
  Click(t.drawer.Children.OfType<DockPanel>().First().Children.OfType<Button>().Single());Wait();
  Assert(t.Journey.Seed==700&&t.db.Item(700).Tags.Count>0&&fixture.Calls.Any(x=>x.EndsWith("/700/related")),"current read");
  Assert(t.Journey.List.All(x=>x.Id!=700&&!fromFav.Contains(x.Id)&&!original.Contains(x.Id)),"similar isolation");
  t.SelectFeed(Feed.Daily);Wait();while(!t.Journey.Done)t.MoveOffer(1);
  t.Shot(Path.Combine(dir,"explore-done.png"));
  t.ExploreHistory();t.Shot(Path.Combine(dir,"explore-history.png"));t.ClosePane();
  var completed=t.Journey;t.NewTrail();Wait();Assert(t.Journey.Round==1&&!t.Journey.List.Select(o=>o.Id).Intersect(original).Any(),"new round");
  t.CheckPrevious(dir,completed);
  var yesterday=t.Journey;yesterday.Date=t.Today.AddDays(-1);
  Assert(t.Prior==yesterday&&t.Journey==null,"expired queue stays available");
  t.Render();Wait();Assert(t.Journey.Date==t.Today&&t.Journey.Round==0&&t.Prior==yesterday,"new day");
  t.Picks.Trails.Clear();t.db.Covers=false;t.Picks.Mode=Feed.Daily;t.Render();Wait();
  Assert(t.Journey.Status.Contains("复用")||t.Journey.Status.Contains("标签"),"cached feeds "+t.Journey.Status);
  t.db.Until=DateTimeOffset.Now.AddMinutes(6);t.Picks.Trails.Clear();calls=fixture.Calls.Count;t.Render();Wait();
  Assert(fixture.Calls.Count==calls,"offline queue during cooldown");
  t.MoveOffer(1);var two=t.Journey.Current;
  t.db.Snapshot(path,"discovery");var file=Directory.GetFiles(Path.Combine(path,"backups"),"*-discovery.json").Single();
  t.Picks.Trails.Clear();t.Save();var snapshot=Library.RestoreBackup(path,file);
  Assert(snapshot.Explore.Current(t.Today).Current==two&&snapshot.Explore.Hidden(second),"queue backup");
  t.db=snapshot;t.Close();
  var delayed=new FeedFixture{Continue=new(TaskCreationOptions.RunContinuationsAsynchronously)};
  var u=new Shelf(Path.Combine(root,"progressive"),delayed);u.db.Covers=false;u.db.Labels=new(FeedFixture.Labels);
  var preceding=new Trail{Date=u.Today.AddDays(-1),List=[new(9501,new(),["test"]),new(9502,new(),["test"])],Position=1,Furthest=1};
  u.db.Items[9501]=FeedFixture.Book(9501);u.db.Items[9502]=FeedFixture.Book(9502);
  u.Picks.Trails[Feed.Daily]=preceding;u.Go(ExploreView);
  Pump(()=>u.Filling&&delayed.Calls.Any(s=>s.Contains("popular-week")));
  Assert(u.Prior==preceding&&u.Prior.Current==9502,"first partial result archives unfinished batch");
  int locked=u.Journey.Current;u.Vote(1);u.MoveOffer(1);int locked2=u.Journey.Current;u.Vote(-1);
  int locked3=u.Journey.Current;u.MoveOffer(-1);Assert(u.Journey.Current==locked,"back skips hidden");
  u.Go(1);Assert(u.exploring==null&&u.Journey.Preliminary,"staged cancel preserved");
  u.Go(ExploreView);Pump(()=>u.Filling&&delayed.Calls.Count(s=>s.Contains("popular-week"))==2);
  delayed.Continue.SetResult();Pump(()=>u.exploring==null);Assert(!u.Journey.Preliminary&&u.Prior==preceding&&u.Prior.Current==9502,"staged resume keeps previous");
  var activeBatch=u.Journey;
  u.TogglePrevious();Assert(u.Reviewing&&u.Journey.Current==9502,"unfinished prior position");u.TogglePrevious();
  Assert(u.Journey.Current==locked&&u.Journey.Furthest==2&&u.Picks.Hidden(locked2)&&u.Journey.List[2].Id==locked3&&u.Journey.List.Count==12,"staged ranking");
  u.MoveOffer(1);Assert(u.Journey.Current==locked3,"progressive forward");
  u.ExploreHistory(2);var historyItems=u.drawer.Children.OfType<StackPanel>().Single();
  Click(historyItems.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(x=>x.Content.ToString()=="撤销反馈"));
  u.ClosePane();u.MoveOffer(-1);Assert(u.Journey.Current==locked2,"undo & back");
  u.db.Theme=1;u.ApplyTheme();u.db.Item(locked2).Title=string.Concat(Enumerable.Repeat("【测试版】山间小镇的周末与海边的四季 ",10));u.Render();
  u.Shot(Path.Combine(dir,"explore-light.png"),990,690);
  u.ExploreSettings();var drawerFields=u.drawer.Children.OfType<WrapPanel>().First().Children.OfType<ComboBox>().ToArray();
  drawerFields[0].SelectedIndex=0;drawerFields[1].SelectedIndex=1;Click(u.drawer.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().Single(b=>b.Tag as string=="artist"));
  u.Shot(Path.Combine(dir,"exclude-list.png"));
  u.MarkExclusion("artist:叶青");
  Click(u.drawerActions.Children.OfType<Button>().Last());
  Pump(()=>u.exploring==null);
  Assert(u.Journey is {List.Count:6}&&u.Journey.List.All(p=>u.db.Item(p.Id).Tag("artist")!="叶青"&&u.db.Item(p.Id).Tag("language")=="chinese"),"preference filters");
  Assert(Library.Load(u.home).Explore.Size==6&&u.Prior==activeBatch,"save preferences archives exactly once");
  u.Close();
  var slow=new FeedFixture{Delay=true};var c=new Shelf(Path.Combine(root,"cancel"),slow);
  c.Go(ExploreView);Pump(()=>slow.Calls.Count>0);var work=c.front;c.Go(1);Pump(()=>work.IsCompleted);
  Assert(c.view==1&&c.Picks.Trails.Count==0,"cancel stale results");
  c.db.Items[9501]=FeedFixture.Book(9501);c.db.Items[9502]=FeedFixture.Book(9502);
  c.Picks.Trails[Feed.Daily]=new(){Date=c.Today,List=[new(9501,new(),["test"])]};
  c.Picks.Previous[Feed.Daily]=new(){Date=c.Today,List=[new(9502,new(),["test"])]};
  c.Go(ExploreView);int previousCalls=slow.Calls.Count;c.NewTrail();Pump(()=>slow.Calls.Count>previousCalls);
  var pending=c.front;c.StopExplore();c.Render();Pump(()=>pending.IsCompleted);
  Assert(c.Journey.Current==9501&&c.Prior.Current==9502,"cancel replacement keeps both batches");c.Close();
  var fail=new FeedFixture{Fail=true};var off=new Shelf(Path.Combine(root,"fail"),fail);off.Go(ExploreView);
  Pump(()=>off.exploring==null);Assert(off.Journey==null&&off.exploreError.Length>0&&fail.Calls.Count==1,"no retry storm");off.Close();
  var hold=new FeedFixture{Throttle=true};var h=new Shelf(Path.Combine(root,"hold"),hold);
  h.Go(ExploreView);Pump(()=>h.exploring==null);Assert(hold.Calls.Count==1&&h.db.Until>DateTimeOffset.UtcNow.AddSeconds(800)&&h.Journey==null,"429 stop");h.Close();
 }
}
