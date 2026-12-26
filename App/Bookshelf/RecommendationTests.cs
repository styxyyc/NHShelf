#nullable disable
namespace NativeShelf.Bookshelf;

sealed class EditionFixture:HttpMessageHandler{
 public List<string> Calls=[];
 public TaskCompletionSource Week=new(TaskCreationOptions.RunContinuationsAsynchronously);
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
  if(request.Method!=HttpMethod.Get||request.Headers.Authorization!=null||request.RequestUri.Host!="nhentai.net")
   throw new Exception("read-only mock catalog expected");
  var route=request.RequestUri.PathAndQuery;Calls.Add(route);
  if(route.Contains("popular-week"))await Week.Task.WaitAsync(ct);
  object Row(int id,string name,string original,int author=13,bool collected=false)=>new{
   id,english_title=name,japanese_title=original,pretty_title=name,num_pages=32,num_favorites=401,
   thumbnail="galleries/"+id+"/thumb.webp",tag_ids=new[]{id==701?2:1,author,20,21,22,31,40,50},is_favorited=collected
  };
  object[] books=[
   Row(701,"[白露] Letters from the Stars [English]","星空の下の手紙 [Digital]"),
   Row(702,"Clouds in the Valley","谷間の白い雲",collected:true),
   Row(703,"山谷里的云朵","谷間の白い雲"),
   Row(704,"Letters from the Stars Vol. 2","星空の下の手紙 2"),
   Row(705,"Letters from the Sea","海辺の家からの手紙"),
   Row(706,"星空下的信笺","星空の下の手紙",14),
   Row(707,"夜里的图书馆","星降る夜の図書館"),
   Row(708,"The Library at Night","星降る夜の図書館"),
   Row(709,"夏日的海边旅行","海辺の夏休み",12),
   Row(710,"Wind in the Forest [English]","風の林の物語"),
   Row(711,"银河列车带我远行","星間列車の旅",11)
  ];
  return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{num_pages=10,result=books}))};
 }
}
internal partial class Shelf{
 static void CheckBalance(){
  var lib=new Library{Favorites=[10]};lib.Explore.Variety=12;
  lib.Items[10]=Story(10,"最后一班列车",artist:"常见作者");
  var moment=new DateTimeOffset(2026,12,13,10,0,0,TimeSpan.Zero);
  // More titles by one highly relevant creator than the old top-120
  // shortlist. The other creators match the reader's other interests.
  var candidates=Enumerable.Range(100,180).Select((id,i)=>{
   var book=Story(id,"海边小镇的来信 "+id,artist:i<150?"常见作者":"作者 "+(i%15));
   if(i>=150){book.Tags["group"]=["工作室 "+(i%5)];book.Tags["tag"]=["夏日","旅行","海洋 "+(i%7)];}
   return new Proposal(book,new());
  }).ToArray();
  var books=candidates.ToDictionary(p=>p.Book.Id,p=>p.Book);
  var source=candidates.Select(p=>p.Book);
  List<Offer> Generate(IEnumerable<Proposal> rows,int r=0,params int[] locked)=>new DiscoveryRanker(lib,Feed.Favorites,0,source,moment,r)
   .Rank(rows,12,locked,lib.Editions);
  var list=Generate(candidates);
  var names=list.Select(x=>books[x.Id].Tag("artist")).ToArray();
  Assert(names.Length==12&&names[0]=="常见作者"&&names.Distinct().Count()>=7&&names.Count(n=>n=="常见作者")<=4,"personalized novelty vs concentrated head");
  Assert(list.Select(o=>o.Id).SequenceEqual(Generate(candidates).Select(o=>o.Id)),"repeatable topic choices");
  Assert(!list.Select(o=>o.Id).SequenceEqual(Generate(candidates,3).Select(o=>o.Id)),"variation across rounds");
  Assert(Generate(candidates.Take(150)).Count==12,"only one creator still fills every slot");
  Assert(Generate(candidates.Take(6)).Count==6,"sparse candidate pool never discards similar works");
  var lone=Story(401,"星空下的图书馆","星降る夜の図書館");
  var copy=Story(402,"The Library at Night","星降る夜の図書館");
  var other=Story(403,"The Library at Night 2","星降る夜の図書館 2");
  var choices=new[]{lone,copy,other}.Select(m=>new Proposal(m,new())).ToArray();
  var result=Generate(choices);
  Assert(result.Count==2&&result.Any(o=>o.Id==403),"one edition per new queue, sequel retained");
  lib.Items[401]=lone;
  var locked=Generate(choices.Skip(1),0,401);
  Assert(locked.Count==1&&locked[0].Id==403,"variants suppressed across locked prefix");
  lib.Explore.FilterEditions=false;
  Assert(Generate(choices).Count==3,"switch also disables within-queue deduplication");
 }
 static void VerifyRecommendations(string dir,string root){
  CheckIdentity();CheckEditionPhotos(root);CheckBalance();
  var path=Path.Combine(root,"identity45");
  var fixture=new EditionFixture();var s=new Shelf(path,fixture);
  s.db.Covers=s.db.AutoCache=false;s.db.Labels=new(FeedFixture.Labels);
  s.db.Items[601]=Story(601,"[白露] 星空下的信笺 [中文]","星空の下の手紙");
  s.db.Items[602]=Story(602,"森林里的风","風の林の物語");
  s.db.Favorites=[601];s.Picks.OtherEditions[602]=new(DateTimeOffset.Now,true);
  s.Picks.Language=4;s.Picks.Size=6;s.Save();s.Go(ExploreView);
  void Check(string phase){
   var ids=s.Journey.List.Select(x=>x.Id).ToHashSet();
   Assert(ids.Count==6&&!ids.Overlaps([701,702,703,710])&&ids.IsSupersetOf([704,705,706,709,711])&&ids.Contains(707)!=ids.Contains(708),
    "edition guard "+phase+" "+string.Join(",",ids));
  }
  Pump(()=>s.Filling&&fixture.Calls.Any(x=>x.Contains("popular-week")));Check("first result");
  int first=s.Journey.Current;fixture.Week.SetResult();Pump(()=>s.exploring==null);Check("settled");
  Assert(s.Journey.Current==first&&s.Picks.Collected.Contains(702)&&s.db.Favorites.SequenceEqual([601])&&s.Picks.Votes.Count==0,"web flag observed, no synthetic favorites or votes");
  Assert(s.Picks.EditionLog.ContainsKey(701)&&s.Picks.EditionLog.ContainsKey(703)&&s.Picks.EditionLog.ContainsKey(710)&&s.Journey.FilteredEditions==4,$"review reasons present, got {s.Journey.FilteredEditions} records={string.Join(',',s.Picks.EditionLog.Keys)}");
  Assert(!fixture.Calls.Any(x=>Regex.IsMatch(x,@"/galleries/\d+\b")||x.Contains("thumb"))&&fixture.Calls.Count<=4,"no extra image or detail calls");
  int calls=fixture.Calls.Count;
  s.db.Covers=true;
  Directory.CreateDirectory(Path.Combine(path,"thumbs"));
  foreach(var id in new[]{601,602,701,702,703,704,705,706,707,708,709,710,711})MockCover(Engine.CachePath(path,$"galleries/{id}/thumb.webp"),id==701?1:id%6);
  s.Render();Pump(()=>s.front.IsCompleted);
  s.ExploreHistory(4);s.Shot(Path.Combine(dir,"edition-review.png"));
  Button Control(DependencyObject scope,string name)=>Visuals<Button>(scope).First(b=>b.Content?.ToString()==name);
  Click(Control(s.drawer,"对照两版"));Pump(()=>s.reading.IsCompleted);
  Assert(s.drawerTitle.Text=="版本对照"&&Visuals<Image>(s.drawer).Count(x=>x.Source!=null)==2,"comparison shows two cached covers");
  Click(Control(s.drawerActions,"返回记录"));
  s.CompareEdition(s.Picks.EditionLog[701],0);Pump(()=>s.reading.IsCompleted);
  s.Shot(Path.Combine(dir,"edition-compare.png"));
  s.db.Items[601].Thumbs=[s.db.Items[601].Cover];
  Click(Visuals<Button>(s.drawer).Last(b=>b.Content?.ToString()=="查看详情"));Pump(()=>s.reading.IsCompleted);
  Assert(s.drawerTitle.Text.Contains("#601"),"open correct reference");
  s.Shot(Path.Combine(dir,"edition-return.png"),900,580);
  Click(Control(s.drawerActions,"返回对照"));Pump(()=>s.reading.IsCompleted);
  Assert(s.drawerTitle.Text=="版本对照","return to exact candidate comparison");
  Click(Control(s.drawerActions,"不同作品，恢复推荐"));
  Assert(s.Picks.KeepSeparate.SetEquals([701])&&!s.db.Editions.Reject(s.Picks.EditionLog[701].Candidate),"review restores eligibility");
  Assert(fixture.Calls.Count==calls&&!s.db.Items.ContainsKey(701)&&s.db.Queue.Count==0&&s.db.Pick.Count==0,"review offline, no side effects");
  s.ClosePane();s.Close();var reopened=Library.Load(path);
  Assert(reopened.Explore.KeepSeparate.SetEquals([701])&&reopened.Explore.EditionLog[701].Reference==601,"correction persists after restart");
  reopened.Covers=false;reopened.Explore.Trails.Clear();reopened.Explore.Seen.Clear();
  reopened.Explore.Size=12;reopened.Until=DateTimeOffset.Now.AddMinutes(10);reopened.Save(path);
  var offline=new EditionFixture();s=new Shelf(path,offline);s.Go(ExploreView);Pump(()=>s.exploring==null);
  Assert(s.Journey.List.Any(x=>x.Id==701)&&!s.Journey.List.Any(x=>x.Id==703||x.Id==702||x.Id==710)&&offline.Calls.Count==0,"restore cached candidate in offline round");
  s.ExploreHistory(4);s.Shot(Path.Combine(dir,"edition-restored.png"),960,620);
  Click(Control(s.drawer,"撤销恢复"));Assert(!s.Picks.KeepSeparate.Contains(701),"undo restoration");
  s.ClosePane();s.ExploreSettings();s.Shot(Path.Combine(dir,"recommend-options.png"));
  var toggle=Visuals<CheckBox>(s.drawer).Single(x=>x.Content?.ToString()=="自动跳过已收藏作品的其他版本");
  toggle.IsChecked=false;Click(Control(s.drawerActions,"保存偏好"));Pump(()=>s.exploring==null);
  Assert(!s.Picks.FilterEditions&&s.Journey.List.Any(x=>x.Id==703)&&!s.Journey.List.Any(x=>x.Id==702),"settings opt-out keeps exact exclusions");
  s.Close();Assert(!Library.Load(path).Explore.FilterEditions,"persist opt-out");
  CheckLegacyTrail(dir,root);
 }
 static void CheckLegacyTrail(string dir,string root){
  var path=Path.Combine(root,"resume45");var net=new EditionFixture();var s=new Shelf(path,net);
  Directory.CreateDirectory(Path.Combine(path,"thumbs"));
  s.db.AutoCache=false;s.db.Covers=true;
  s.db.Items[201]=Story(201,"The Northern Sea Vol. 1","北海への旅 1");
  s.db.Items[202]=Story(202,"The Northern Sea Vol. 2","北海への旅 2");
  s.db.Items[204]=Story(204,"The Northern Sea Vol. 3","北海への旅 3");
  s.db.Items[205]=Story(205,"The Northern Sea Vol. 4","北海への旅 4");
  s.db.Items[206]=Story(206,"新書名 Vol. 1","北海への旅 1");
  foreach(var m in s.db.Items.Values){
   MockCover(Engine.CachePath(path,m.Cover),2);
   s.db.Editions.Images.Set(m.Cover,MakePrint(99));
  }
  s.db.Favorites=[201];
  var trail=s.Picks.Trails[Feed.Daily]=new(){Date=s.Today,Furthest=0,Pool=20,List=[new(202,new(),["偏好作者 · 白露"]),new(206,new(),[]),new(204,new(),[]),new(205,new(),[])]};
  var prior=s.Picks.Previous[Feed.Daily]=new(){Date=s.Today,Furthest=0,List=[new(206,new(),[]),new(204,new(),[])]};
  s.Save();s.Go(ExploreView);Pump(()=>s.front.IsCompleted);
  Assert(trail.List.Select(o=>o.Id).SequenceEqual([202,204,205])&&s.Picks.EditionLog.ContainsKey(206),"old unseen tail pruned while current remains");
  s.Shot(Path.Combine(dir,"edition-hint.png"),1000,680);
  Click(Visuals<Button>(s.body).Single(b=>b.Content?.ToString()=="与收藏对照"&&b.Visibility==Visibility.Visible));Pump(()=>s.reading.IsCompleted);
  Assert(s.drawerTitle.Text=="版本对照"&&!s.Picks.EditionLog.ContainsKey(202)&&!s.Picks.OtherEditions.ContainsKey(202),"uncertain cover doesn't skip or vote");
  Click(s.drawerActions.Children.OfType<Button>().Single(b=>b.Content.ToString()=="保留推荐"));
  s.TogglePrevious();Assert(s.Reviewing&&s.Journey.Current==206&&prior.List.Count==2,"retrospective queue left intact");s.TogglePrevious();
  s.db.Items[207]=Story(207,"北方的海 Vol. 3","北海への旅 3");
  s.db.Favorites.Add(207);s.MoveOffer(1);
  Assert(trail.Current==205&&trail.List.Count==2&&s.Picks.EditionLog[204].Reference==207,"newly saved edition skips unseen card only");
  s.MoveOffer(-1);Assert(trail.Current==202&&net.Calls.Count==0,"retained card revisitable, no metadata lookups");
  Pump(()=>s.front.IsCompleted);
  var button=Visuals<Button>(s.body).Single(b=>b.Content?.ToString()=="与收藏对照");
  Click(button);Pump(()=>s.reading.IsCompleted);
  Click(s.drawerActions.Children.OfType<Button>().Single(b=>b.Content.ToString()=="已收藏其他版本"));
  Assert(s.Picks.OtherEditions.ContainsKey(202)&&s.Picks.Votes[202].Value==1&&s.Journey.Current==202,"optional comparison mark links like");
  s.ToggleEdition(202);
  Assert(!s.Picks.OtherEditions.ContainsKey(202)&&!s.Picks.Votes.ContainsKey(202)&&net.Calls.Count==0,"optional manual feedback reversible");
  s.Close();
 }
}
