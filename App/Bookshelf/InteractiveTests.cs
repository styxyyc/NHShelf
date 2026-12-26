#nullable disable
namespace NativeShelf.Bookshelf;

using System.Net.Http.Headers;

// No real site, account or personal library is used by this test fixture.
sealed class InteractiveFixture(byte[] sample):HttpMessageHandler{
 public FeedFixture Catalog=new();
 public TaskCompletionSource HoldSave,HoldMedia,HoldTopic,HoldTags;
 public bool FailSave,ThrottleMedia;
 public HttpResponseMessage NextFavoriteResponse;
 public string Broken="";
 public List<string> Media=[];
 public List<int> Saves=[],Removes=[];
 public int InFlight,Peak,Cancelled;
 public static TaskCompletionSource Block()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
  var url=request.RequestUri;
  if(url.Host=="nhentai.net"){
   var match=Regex.Match(url.AbsolutePath,@"^/api/v2/galleries/(\d+)/favorite$");
   if(match.Success){
    if(request.Method!=HttpMethod.Post&&request.Method!=HttpMethod.Delete||request.Headers.Authorization?.Parameter!="test")throw new Exception("test save");
    (request.Method==HttpMethod.Post?Saves:Removes).Add(int.Parse(match.Groups[1].Value));
    if(HoldSave!=null)await HoldSave.Task.WaitAsync(ct);
    if(NextFavoriteResponse!=null){var result=NextFavoriteResponse;NextFavoriteResponse=null;return result;}
    return new(FailSave?HttpStatusCode.Forbidden:request.Method==HttpMethod.Delete?HttpStatusCode.NoContent:HttpStatusCode.OK);
   }
   if(HoldTopic!=null&&url.Query.Contains("per_page=32"))await HoldTopic.Task.WaitAsync(ct);
   if(HoldTags!=null&&url.AbsolutePath.Contains("tags/ids"))await HoldTags.Task.WaitAsync(ct);
   return await Catalog.Catalog(request,ct);
  }
  if(url.Host!="t1.nhentai.net"||request.Headers.Authorization!=null||request.Method!=HttpMethod.Get)throw new Exception("thumbnail authorization");
  var path=url.AbsolutePath.TrimStart('/');
  Media.Add(path);Peak=Math.Max(Peak,++InFlight);
  try{
   if(HoldMedia!=null)await HoldMedia.Task.WaitAsync(ct);
   if(ThrottleMedia){
    var r=new HttpResponseMessage(HttpStatusCode.TooManyRequests);
    r.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(950));return r;
   }
   if(path==Broken)return new(HttpStatusCode.NotFound);
   return new(HttpStatusCode.OK){Content=new ByteArrayContent(sample)};
  }catch(OperationCanceledException){Cancelled++;throw;}
  finally{InFlight--;}
 }
}
internal partial class Shelf{
 static void CheckInteractive(string dir,string root){
  var sample=File.ReadAllBytes(Path.Combine(root,"thumbs","3-thumb.webp"));
  string path=Path.Combine(root,"interactive");
  var net=new InteractiveFixture(sample);
  var week=net.Catalog.Continue=InteractiveFixture.Block();
  var s=new Shelf(path,net);s.key="test";s.db.Labels=new(FeedFixture.Labels);s.db.AutoCache=true;s.db.Covers=true;s.Picks.Language=4;
  Button Action(string text){
   var details=(StackPanel)((Grid)((Border)s.body.Children[0]).Child).Children[1];
   return details.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().Single(x=>x.Content.ToString()==text);
  }
  Button Feedback()=>s.bar.Children.OfType<StackPanel>().Single().Children.OfType<Button>().First();
  void Loaded()=>Pump(()=>s.exploring==null&&!s.Busy&&!s.EditingFavorites&&s.front.IsCompleted);
  void Step(bool next)=>Click(s.bar.Children.OfType<Button>().Single(b=>b.Content.ToString().Contains(next?"下一本":"上一本")));
  s.Go(ExploreView);
  Pump(()=>s.Filling&&net.Catalog.Calls.Any(p=>p.Contains("popular-week"))&&net.Media.Count>=4&&s.offerStop==null);
  var early=s.Journey;int id=early.Current;
  Assert(s.exploreCover.Source!=null&&early.List.Take(4).All(x=>Engine.Cached(path,s.db.Item(x.Id).Cover))&&net.Peak==1,"covers must progress with a blocked chart");
  Step(true);Assert(s.exploreCover.Source!=null&&net.Media.Distinct().Count()==net.Media.Count,"instant next, no duplicate transfer");
  Step(false);Click(Action("收藏到官网"));Pump(()=>!s.EditingFavorites);
  Assert(net.Saves.SequenceEqual([id])&&s.db.Favorites.Contains(id)&&s.Journey.Current==id&&s.Journey.SavedHere.Contains(id),"save in place");
  var savedPanel=(StackPanel)((Grid)((Border)s.body.Children[0]).Child).Children[1];
  Assert(savedPanel.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().Any(b=>b.Content.ToString()==CancelFavorite&&b.IsEnabled)&&Feedback().Content.ToString().Contains("已喜欢")&&s.Picks.Votes[id].Value==1,"liked on success");
  week.SetResult();Loaded();
  Assert(s.Journey.Current==id&&s.Journey.SavedHere.Contains(id)&&s.Journey.List.Count==12,"save during rerank");
  var keep=s.Journey.List.Select(o=>o.Id).ToArray();
  s.Shot(Path.Combine(dir,"explore-saved.png"));
  Step(true);int second=s.Journey.Current;Step(false);Assert(s.Journey.Current==id,"previous saved card");
  Step(true);s.Close();
  s=new Shelf(path,net);s.key="test";s.Go(ExploreView);Loaded();
  Assert(s.Journey.Current==second,"saved location after restart");Step(false);
  Assert(s.Journey.Current==id&&s.Picks.Votes[id].Value==1,"previous after restart");
  Click(Feedback());Assert(!s.Picks.Votes.ContainsKey(id)&&s.Journey.Current==id&&s.db.Favorites.Contains(id),"independent unlike");
  Step(true);net.FailSave=true;Click(Action("收藏到官网"));Loaded();
  Assert(!s.db.Favorites.Contains(second)&&!s.Picks.Votes.ContainsKey(second)&&s.Journey.Current==second&&Action("收藏到官网").IsEnabled,"failed save has no side effects");
  net.FailSave=false;Click(Feedback());
  var ack=net.HoldSave=InteractiveFixture.Block();
  Click(Action("收藏到官网"));Pump(()=>net.Saves.Count==3);
  Step(true);int third=s.Journey.Current;ack.SetResult();Loaded();
  Assert(s.Journey.Current==third&&!s.Picks.Votes.ContainsKey(third)&&s.Picks.Votes[second].Value==1&&s.db.Favorites.Contains(second),"delayed save attached to original card");
  Step(false);Assert(s.Journey.Current==second,"preliked not toggled off");
  Step(false);Assert(s.Journey.Current==id,"two consecutive saved cards");
  // The delayed DELETE must affect the original card, never its replacement.
  s.confirmRemoval=n=>n==id;
  var removed=net.HoldSave=InteractiveFixture.Block();
  Click(Action(CancelFavorite));Pump(()=>net.Removes.Count==1);Step(true);
  removed.SetResult();Loaded();
  Assert(s.Journey.Current==second&&s.db.Favorites.Contains(second)&&!s.db.Favorites.Contains(id)&&s.Picks.Votes[second].Value==1,"delayed removal stays with original");
  Step(false);Assert(s.Journey.Current==id&&Action("收藏到官网").IsEnabled,"back to removed card");
  int calls=net.Catalog.Calls.Count;
  s.NewTrail();Loaded();
  Assert(s.Journey.SavedHere.Count==0&&!s.Journey.List.Any(o=>keep.Contains(o.Id)),"favorites excluded in new queue");
  Assert(!net.Catalog.Calls.Skip(calls).Any(r=>r.Contains("popular-week")||r.Contains("popular-today")),"reuse available charts");
  calls=net.Catalog.Calls.Count;s.Picks.Language=1;s.db.Covers=false;s.NewTrail();Loaded();
  Assert(s.Journey.List.All(o=>s.db.Item(o.Id).Tag("language")=="chinese")&&net.Catalog.Calls.Skip(calls).Any(r=>r.Contains("tag_id=1&")),"cross-language charts stay separate");
  s.Close();

  // A fresh installation can show real ranked results before a slow tag lookup.
  var fresh=new InteractiveFixture(sample){HoldTags=InteractiveFixture.Block()};
  var cold=new Shelf(Path.Combine(root,"cold"),fresh);cold.db.Covers=false;cold.Go(ExploreView);
  Pump(()=>cold.Filling&&cold.Journey.List.Count!=0);
  Assert(cold.Journey.List.All(x=>x.Rank.Today>0||x.Rank.Week>0||x.Rank.Total>0),"first rank before tag lookup");
  fresh.HoldTags.SetResult();Pump(()=>cold.exploring==null);cold.Close();
  var strict=new InteractiveFixture(sample){HoldTags=InteractiveFixture.Block()};
  var guard=new Shelf(Path.Combine(root,"strict"),strict);guard.Picks.Exclude="森林";guard.Picks.Language=1;guard.db.Covers=false;
  guard.Go(ExploreView);Pump(()=>strict.Catalog.Calls.Count>0);
  Assert(guard.Journey==null,"pending exclusions cannot leak candidates");
  strict.HoldTags.SetResult();Pump(()=>guard.exploring==null);
  Assert(guard.Journey is {List.Count:>0}&&guard.Journey.List.All(o=>guard.db.Item(o.Id).Tag("language")=="chinese"&&!guard.db.Item(o.Id).Tag("tag").Contains("森林")),"strict early filter");
  guard.Close();

  var partial=new InteractiveFixture(sample){HoldTopic=InteractiveFixture.Block()};
  partial.Catalog.RelatedSize=5;
  var few=new Shelf(Path.Combine(root,"related"),partial);few.db.Items[818]=FeedFixture.Book(818);few.db.Labels=new(FeedFixture.Labels);few.db.Covers=false;
  few.Similar(818);Pump(()=>few.Filling&&few.Journey.List.Count==5);
  var shown=few.Journey.List.Select(o=>o.Id).ToArray();
  for(int i=0;i<5;i++)few.MoveOffer(1);
  Assert(few.Journey.Done&&few.Filling,"end of partial list");
  partial.HoldTopic.SetResult();Pump(()=>few.exploring==null);
  Assert(few.Journey.List.Count==12&&few.Journey.Position==5&&few.Journey.List.Take(5).Select(o=>o.Id).SequenceEqual(shown),"partial list extends without jumping");
  few.Close();
  CheckPreviewTraffic(root,sample);
  CheckThumbnailHold(root,sample);CheckInFlightOffer(root,sample);
 }
 static void CheckInFlightOffer(string root,byte[] sample){
  var net=new InteractiveFixture(sample);
  net.Catalog.Continue=InteractiveFixture.Block();
  var first=net.HoldMedia=InteractiveFixture.Block();
  var s=new Shelf(Path.Combine(root,"adopt"),net);
  s.db.Labels=new(FeedFixture.Labels);s.Go(ExploreView);
  Pump(()=>s.Filling&&net.InFlight==1);
  string cover=s.db.Item(s.Journey.Current).Cover;
  s.Render();Assert(net.Media.SequenceEqual([cover])&&net.Cancelled==0,"redraw keeps the current transfer");
  var second=net.HoldMedia=InteractiveFixture.Block();first.SetResult();
  Pump(()=>net.Media.Count==2);s.MoveOffer(1);
  Assert(net.Media[^1]==s.db.Item(s.Journey.Current).Cover&&net.Cancelled==0,"adopt in-flight warm transfer");
  net.HoldMedia=InteractiveFixture.Block();second.SetResult();Pump(()=>net.Media.Count==3);
  Assert(s.exploreCover.Source!=null&&net.Media.Distinct().Count()==3,"next is displayed once");
  s.Go(1);Pump(()=>net.InFlight==0);
  Assert(net.Cancelled==1,"release speculative cover on navigation");
  net.Catalog.Continue.SetResult();net.HoldMedia.SetResult();
  s.db.AutoCache=false;s.Go(ExploreView);Pump(()=>s.exploring==null&&s.front.IsCompleted);
  Assert(net.Media.Count==3,"paused cover cache remains paused");s.Close();
 }
 static void CheckPreviewTraffic(string root,byte[] sample){
  string home=Path.Combine(root,"thumb-traffic");
  Directory.CreateDirectory(Path.Combine(home,"thumbs"));
  var fake=new InteractiveFixture(sample){HoldMedia=InteractiveFixture.Block()};
  var s=new Shelf(home,fake);s.db.AutoCache=false;
  var m=new Manga{Id=777,Title="Preview",Cover="galleries/777/cover.webp",Pages=301,
   Thumbs=Enumerable.Range(1,301).Select(i=>"galleries/777/"+i+"t.webp").ToArray()};
  void Seed(string path)=>File.WriteAllBytes(Engine.CachePath(home,path),sample);
  Seed(m.Cover);Seed(m.Thumbs[1]);Seed(m.Thumbs[^2]);
  void Layout(){
   var host=(FrameworkElement)s.Content;host.Measure(new Size(1120,738));host.Arrange(new Rect(0,0,1120,738));host.UpdateLayout();
  }
  Grid At(int page)=>(Grid)s.drawer.Children.OfType<Canvas>().Single().Children.OfType<StackPanel>().Single(p=>(int)p.Tag==page-1).Children[0];
  Image Pic(int p)=>(Image)At(p).Children[0];
  s.ShowBook(m);Layout();
  Pump(()=>fake.Media.Count>0&&Pic(2).Source!=null);
  Assert(Pic(1).Source==null&&fake.Media.SequenceEqual([m.Thumbs[0]]),"cached preview should not wait for a slow page");
  s.drawerScroll.ScrollToEnd();Layout();Pump(()=>fake.Cancelled>0&&Pic(300).Source!=null&&fake.Media.Count>=2);
  Assert(fake.Media.Count==2&&m.Thumbs.TakeLast(10).Contains(fake.Media[^1]),"direct jump skips distant pages");
  fake.Broken=m.Thumbs[^1];fake.HoldMedia.SetResult();Pump(()=>!s.preview.Busy);
  Assert(Pic(301).Source==null&&Pic(299).Source!=null&&((TextBlock)At(301).Children[1]).Text=="点击重试","isolated failed tile");
  fake.Broken="";
  At(301).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=MouseLeftButtonUpEvent});
  Pump(()=>Pic(301).Source!=null&&!s.preview.Busy);
  Assert(fake.Media.Count(p=>p==m.Thumbs[^1])==2&&fake.Media.Count<18&&fake.Peak==1,"manual retry and limited traffic");
  var visible=Pic(301);
  fake.HoldMedia=InteractiveFixture.Block();s.drawerScroll.ScrollToTop();Layout();Pump(()=>fake.InFlight==1);
  Assert(visible.Source==null,"release previously visible images");
  s.ClosePane();Pump(()=>fake.InFlight==0);
  Assert(fake.Cancelled>=2&&s.preview==null&&!Engine.Cached(home,m.Thumbs[0]),"no stale preview after close");
  s.Close();
 }
 static void CheckThumbnailHold(string root,byte[] sample){
  // Receive a CDN rate limit while the API is in its ordinary gap.
  var fake=new InteractiveFixture(sample){ThrottleMedia=true};
  var path=Path.Combine(root,"thumb-hold");var s=new Shelf(path,fake);
  s.engine.Gap=1;s.db.Labels=new(FeedFixture.Labels);s.Picks.Language=1;s.Go(ExploreView);
  Pump(()=>s.exploring==null&&s.front.IsCompleted);
  Assert(fake.Media.Count==1&&fake.Catalog.Calls.Count==1&&s.db.Until>DateTimeOffset.UtcNow.AddSeconds(900)&&!s.engine.ResumeDelay(),"CDN hold stops both lanes");
  Assert(s.Journey is {List.Count:>0},"keep offers during hold");
  s.MoveOffer(1);Pump(()=>s.front.IsCompleted);
  Assert(fake.Media.Count==1,"no thumbnail on cooldown");
  s.Close();
  // Conversely, a chart limit must stop the pending warm image.
  var other=new InteractiveFixture(sample);var hold=other.Catalog.Continue=InteractiveFixture.Block();
  var f=new Shelf(Path.Combine(root,"chart-hold"),other);
  f.db.Labels=new(FeedFixture.Labels);f.db.Covers=true;f.db.AutoCache=true;f.Go(ExploreView);
  Pump(()=>f.Filling&&other.Catalog.Calls.Any(p=>p.Contains("popular-week"))&&other.Media.Count>=4);
  int sent=other.Media.Count;other.Catalog.Throttle=true;hold.SetResult();
  Pump(()=>f.exploring==null&&f.front.IsCompleted);
  Assert(f.db.Until>DateTimeOffset.UtcNow.AddSeconds(800)&&other.Media.Count==sent,"API hold stops warmup");
  f.Close();
 }
}
