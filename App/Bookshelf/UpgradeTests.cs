#nullable disable
namespace NativeShelf.Bookshelf;

// Exercises the public sync workflow with a private, deterministic paged feed.
sealed class FavoriteFixture:HttpMessageHandler{
 public List<int> Items=Enumerable.Range(1,42).ToList();
 public List<int> Pages=[];
 public int PauseAt;
 public bool BadCount;
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
  var match=Regex.Match(request.RequestUri.PathAndQuery,@"^/api/v2/favorites\?sort=favorited&page=(\d+)$");
  if(!match.Success||request.Headers.Authorization?.Parameter is not ("test" or "replacement"))throw new Exception("unexpected test request");
  int p=int.Parse(match.Groups[1].Value);Pages.Add(p);
  if(p==PauseAt)await Task.Delay(Timeout.Infinite,ct);
  return new(System.Net.HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{
   total=BadCount?8:Items.Count,num_pages=(Items.Count+2)/3,
   result=Items.Skip((p-1)*3).Take(3).Select(i=>new{id=i,english_title="Issue "+i,thumbnail="galleries/"+i+"/thumb.webp"})
  }))};
 }
}
internal partial class Shelf{
 static void VerifyQuickSync(string dir,string root){
  var home=Path.Combine(root,"sync44");var net=new FavoriteFixture();
  var s=new Shelf(home,net);s.db.Covers=s.db.AutoCache=false;s.Go(1);s.Sync();
  s.drawer.Children.OfType<PasswordBox>().Single().Password="test";
  Click(s.drawerActions.Children.OfType<Button>().Last());
  void Done(){Pump(()=>!s.Busy);Assert(s.syncComplete,"sync failed "+s.db.LastSync);}
  void Start(bool all=false){net.Pages.Clear();s.StartFavorites("test",false,allPages:all);Done();}
  Done();Assert(net.Pages.SequenceEqual(Enumerable.Range(1,14))&&s.db.Favorites.SequenceEqual(net.Items),"first import in full");
  Start();Assert(net.Pages.SequenceEqual(Enumerable.Range(1,5))&&s.quickStop&&s.db.CursorState==null&&s.db.Favorites.Count==42,"unchanged stops exactly on fifth");
  net.Items.Insert(0,4001);
  net.Items.Remove(41);
  string file=Engine.CachePath(home,"galleries/41/thumb.webp");
  Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,"cached");
  Start();
  Assert(net.Pages.Count==6&&s.quickStop&&s.db.Favorites[0]==4001&&s.db.Favorites.Contains(41)&&File.Exists(file)&&s.db.Fresh.SetEquals([4001]),"offset match preserves unverified tail");
  s.Shot(Path.Combine(dir,"quick-sync.png"));
  s.Sync();s.Shot(Path.Combine(dir,"sync-options.png"));net.Pages.Clear();
  Click(s.drawerActions.Children.OfType<Button>().Single(b=>b.Content.ToString()=="全部同步"));Done();
  Assert(net.Pages.Count==14&&!s.quickStop&&s.db.Favorites.SequenceEqual(net.Items)&&!s.db.Items.ContainsKey(41)&&!File.Exists(file),"manual full discovers removal");
  (net.Items[9],net.Items[10])=(net.Items[10],net.Items[9]);
  Start();Assert(net.Pages.Count==9&&s.db.Favorites.SequenceEqual(net.Items),"reorder on the fourth page resets streak");
  net.Pages.Clear();net.PauseAt=4;s.StartFavorites("test",false);
  Pump(()=>net.Pages.LastOrDefault()==4);s.PauseSync();Pump(()=>!s.Busy);
  Assert(s.db.CursorState is {Next:4,Stable:3,AllPages:false},"save quick progress");
  s.Close();net.Pages.Clear();net.PauseAt=0;s=new Shelf(home,net);s.Go(1);s.ResumeFavorites();Done();
  Assert(net.Pages.SequenceEqual([4,5])&&s.quickStop&&s.db.Favorites.Count==42,"resume quick on restart");
  net.Pages.Clear();net.PauseAt=4;Click(s.tools.Children.OfType<Button>().Single(b=>b.Content.ToString()=="全部同步"));
  Pump(()=>net.Pages.LastOrDefault()==4);s.PauseSync();Pump(()=>!s.Busy);
  Assert(s.db.CursorState is {Next:4,AllPages:true},"remember manual scan");
  net.PauseAt=0;net.Pages.Clear();s.ResumeFavorites();Done();
  Assert(net.Pages.SequenceEqual(Enumerable.Range(4,11))&&!s.quickStop,"full resume remains full");
  var original=s.db.Favorites.ToArray();net.BadCount=true;s.StartFavorites("test",false);Pump(()=>!s.Busy);
  Assert(!s.syncComplete&&s.db.Favorites.SequenceEqual(original),"invalid counts cannot trigger quick stop");
  net.BadCount=false;net.Items[9]=net.Items[0];s.StartFavorites("test",false);Pump(()=>!s.Busy);
  Assert(!s.syncComplete&&s.db.CursorState==null&&s.db.Favorites.SequenceEqual(original),"duplicate within scanned pages aborts");
  net.Items=original.ToList();net.PauseAt=2;net.Pages.Clear();
  s.StartFavorites("replacement",false);Pump(()=>net.Pages.LastOrDefault()==2);s.PauseSync();Pump(()=>!s.Busy);
  s.Close();s=new Shelf(home,net);s.Go(1);
  Assert(s.key=="replacement"&&s.db.NeedFullFavorites,"replacement key persisted before interruption");
  net.PauseAt=0;net.Pages.Clear();s.StartFavorites(s.key,false);Done();
  Assert(net.Pages.Count==14&&!s.quickStop&&!s.db.NeedFullFavorites,"restarting after key switch scans to end");
  net.Items=original.Take(12).ToList();Start();Assert(!s.quickStop&&net.Pages.Count==4&&s.db.Favorites.SequenceEqual(net.Items),"short list reconciles");
  s.Close();
 }
 static void VerifyEdition(string dir,string root){
  var path=Path.Combine(root,"edition44");var net=new InteractiveFixture(File.ReadAllBytes(Path.Combine(root,"thumbs","1-thumb.webp")));
  var s=new Shelf(path,net);s.db.AutoCache=false;s.db.Covers=true;s.key="test";
  var trail=s.Picks.Trails[Feed.Daily]=new(){Date=s.Today,Pool=80};
  foreach(int id in new[]{6101,6102,6103}){
   var book=s.db.Items[id]=FeedFixture.Book(id);book.Title="海边故事 · "+id;
   Directory.CreateDirectory(Path.Combine(path,"thumbs"));
   File.Copy(Path.Combine(root,"thumbs","1-thumb.webp"),Engine.CachePath(path,book.Cover));
   trail.List.Add(new(id,new(),["来自相同作者"]));
  }
  s.db.Favorites.Add(1000);s.db.Items[1000]=FeedFixture.Book(1000);
  s.Save();s.Go(ExploreView);Pump(()=>s.front.IsCompleted);
  Button Mark()=>s.bar.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Single(b=>b.Content.ToString().Contains("已藏同作")||b.Content.ToString()=="已收藏其他版本");
  Click(Mark());Pump(()=>s.front.IsCompleted);
  Assert(s.Journey.Current==6101&&s.Picks.OtherEditions.ContainsKey(6101)&&s.Picks.Votes[6101].Value==1&&net.Saves.Count==0&&s.db.Favorites.SequenceEqual([1000]),"edition is a local positive signal");
  s.Shot(Path.Combine(dir,"edition.png"));s.Shot(Path.Combine(dir,"edition-small.png"),900,580);
  s.MoveOffer(1);s.MoveOffer(-1);Assert(s.Journey.Current==6101,"marked card stays in queue");
  s.Close();s=new Shelf(path,net);s.Go(ExploreView);
  Assert(s.Picks.OtherEditions.ContainsKey(6101)&&s.Picks.Blocked(s.db,[],s.Today.AddDays(30),0).Contains(6101),"permanent mark on restart");
  Click(Mark());Assert(!s.Picks.Votes.ContainsKey(6101)&&!s.Picks.OtherEditions.ContainsKey(6101),"undo linked positive");
  s.Vote(1);var vote=s.Picks.Votes[6101];Click(Mark());s.ExploreHistory(3);
  var items=s.drawer.Children.OfType<StackPanel>().Single();
  Click(items.Children.OfType<DockPanel>().Single().Children.OfType<Button>().Single(b=>b.Content.ToString()=="撤销标记"));
  Assert(s.Picks.Votes[6101]==vote&&!s.Picks.OtherEditions.ContainsKey(6101)&&net.Saves.Count==0,"existing like survives history undo");
  s.ClosePane();Click(Mark());s.Vote(1);Assert(!s.Picks.Votes.ContainsKey(6101)&&s.Picks.Blocked(s.db,[],s.Today.AddDays(30),0).Contains(6101),"independent unlike");
  void SiteToggle(bool add){s.SetFavorite(6101,add);Pump(()=>!s.EditingFavorites);Assert(s.db.Favorites.Contains(6101)==add,"linked favorite toggle");}
  s.confirmRemoval=_=>true;s.key="test";Click(Mark());
  foreach(bool siteFirst in new[]{true,false}){
   Click(Mark());SiteToggle(true);
   if(siteFirst)SiteToggle(false);else Click(Mark());
   Assert(s.Picks.Votes[6101].Value==1,"independent link still active");
   if(siteFirst)Click(Mark());else SiteToggle(false);
   Assert(!s.Picks.Votes.ContainsKey(6101)&&!s.Picks.FavoriteLikes.ContainsKey(6101)&&!s.Picks.OtherEditions.ContainsKey(6101),"undo both auto links");
  }
  s.Close();
 }
}
