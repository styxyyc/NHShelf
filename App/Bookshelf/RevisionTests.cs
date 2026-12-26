#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 void MarkExclusion(string key,bool value=true){
  var list=Visuals<ListBox>(drawer).Single(x=>x.Tag as string=="exclusion-list");
  var tick=Visuals<CheckBox>(list).FirstOrDefault(c=>c.Tag as string==key);
  Assert(tick!=null,"checkbox "+key+" "+string.Join(",",Visuals<CheckBox>(list).Select(x=>x.Tag)));
  tick.SetCurrentValue(ToggleButton.IsCheckedProperty,(bool?)value);
  Assert(tick.IsChecked==value&&tick.DataContext is ExclusionChoice choice&&choice.Checked==value,"checkbox binding");
 }
 Button PreviousButton()=>filters.Children.OfType<WrapPanel>().First().Children.OfType<Button>()
  .Single(b=>b.Content.ToString() is "上一队列" or "返回当前队列");
 void CheckPrevious(string dir,Trail old){
  var current=Journey;
  MoveOffer(1);int position=current.Position,activeId=Journey.Current;
  var ids=old.List.Select(o=>o.Id).ToArray();
  Assert(Prior==old&&PreviousButton().IsEnabled&&position==1,"archive the completed queue");
  Click(PreviousButton());
  Assert(Reviewing&&Journey==old&&Journey.Position==0&&Journey.Current==ids[0],"previous completed starts at first");
  MoveOffer(1);int repeat=Journey.Current;
  Vote(1);Assert(Journey.List.Select(o=>o.Id).SequenceEqual(ids),"review order does not change");
  Pump(()=>front.IsCompleted);Shot(Path.Combine(dir,"previous-queue.png"));
  Click(PreviousButton());
  Assert(!Reviewing&&Journey==current&&Journey.Current==activeId&&Journey.Position==position,"return without moving");
  var stored=Library.Load(home).Explore;
  Assert(stored.Previous[Feed.Daily].Current==repeat&&stored.Current(Today).Current==activeId,"both positions persisted");
  Click(PreviousButton());Assert(Journey.Current==repeat,"resume previous");
  SelectFeed(Feed.Favorites);Assert(!Reviewing&&Prior==null&&!PreviousButton().IsEnabled,"feed isolation");
  SelectFeed(Feed.Daily);Assert(Journey.Current==activeId,"return active feed");
 }
 static void CheckNewControls(string dir,string root){
  var t=new Shelf(Path.Combine(root,"exclude43"),new Tests());
  t.db.Covers=t.db.AutoCache=false;
  t.db.Labels=new(FeedFixture.Labels);
  t.db.Labels[7777]=new("tag","moon, river");
  t.db.Labels[7778]=new("tag","叶青");
  for(int n=0;n<2400;n++)t.db.Labels[8000+n]=new("tag","Tag "+n.ToString("D4"));
  t.Picks.Exclude="artist:叶青，森林,artist:过往作者";
  t.Go(1);
  void Layout(){
   var surface=(FrameworkElement)t.Content;surface.Measure(new Size(1120,738));surface.Arrange(new Rect(0,0,1120,738));surface.UpdateLayout();
  }
  void Tab(string tag){
   Click(t.drawer.Children.OfType<WrapPanel>().Last().Children.OfType<Button>().Single(b=>b.Tag as string==tag));
   Layout();
  }
  t.ExploreSettings();Layout();
  Assert(Visuals<CheckBox>(t.drawer).Count()<80,"large picker virtualized");
  Tab("chosen");
  Assert(Visuals<CheckBox>(t.drawer).Count(x=>x.IsChecked==true&&x.Tag!=null)==3,"old rules preserved");
  t.MarkExclusion("artist:过往作者",false);
  Tab("tag");
  var query=Visuals<TextBox>(t.drawer).Single();
  query.Text="moon";Layout();t.MarkExclusion("tag:moon, river");
  query.Text="Tag 2399";Layout();t.MarkExclusion("tag:Tag 2399");
  query.Text="filter text only";Layout();Tab("chosen");
  t.Shot(Path.Combine(dir,"exclusions.png"));
  Click(t.drawerActions.Children.OfType<Button>().Last());
  var p=Library.Load(t.home).Explore;
  Assert(p.ExclusionSet().SetEquals(["artist:叶青","森林","tag:moon, river","tag:Tag 2399"]),"checked names only");
  bool Allow(string type,string v)=>p.Allowed(new Manga{Id=42,Tags=new(){[type]=[v]}},t.db);
  Assert(Allow("tag","叶青")&&!Allow("artist","叶青")&&!Allow("tag","MOON, river")&&Allow("tag","moon")&&!Allow("tag","森林"),"names preserve type and commas");
  t.ExploreSettings();Layout();Tab("chosen");t.MarkExclusion("artist:叶青",false);t.ClosePane();
  Assert(t.Picks.ExclusionSet().SetEquals(p.ExclusionSet()),"discard unsaved checks");t.Close();

  var f=new InteractiveFixture(File.ReadAllBytes(Path.Combine(root,"thumbs","1-thumb.webp")));
  var s=new Shelf(Path.Combine(root,"favorite43"),f);
  s.key="test";s.db.AutoCache=false;s.db.Covers=false;
  var m=FeedFixture.Book(6301);s.db.Items[m.Id]=m;
  m.Thumbs=Enumerable.Range(1,100).Select(i=>"galleries/6301/"+i+"t.png").ToArray();m.Pages=m.Thumbs.Length;
  s.Picks.Trails[Feed.Daily]=new(){Date=s.Today,List=[new(m.Id,new(),["Test"])],Pool=1};
  s.Go(ExploreView);s.ShowBook(m);
  void Arrange(){
   var host=(FrameworkElement)s.Content;host.Measure(new Size(1120,738));host.Arrange(new Rect(0,0,1120,738));host.UpdateLayout();
  }
  Button SaveHere()=>s.drawerActions.Children.OfType<Button>().First();
  Arrange();s.drawerScroll.ScrollToVerticalOffset(1150);Arrange();Pump(()=>!s.preview.Busy);
  var strip=s.preview;var y=s.drawerScroll.VerticalOffset;
  Assert(y>1000&&SaveHere().Content.ToString()=="收藏到官网","fixed favorite action");
  s.Shot(Path.Combine(dir,"detail-favorite.png"));
  f.FailSave=true;Click(SaveHere());Pump(()=>!s.EditingFavorites);Arrange();
  Assert(s.preview==strip&&s.drawerScroll.VerticalOffset==y&&SaveHere().IsEnabled&&!s.Picks.Votes.ContainsKey(m.Id)&&SaveHere().Content.ToString().Contains("重试"),"failed detail save");
  f.FailSave=false;f.HoldSave=InteractiveFixture.Block();
  Click(SaveHere());Assert(!SaveHere().IsEnabled&&s.shade.Visibility==Visibility.Visible,"no duplicate detail save");
  f.HoldSave.SetResult();Pump(()=>!s.EditingFavorites);Arrange();
  Assert(SaveHere().IsEnabled&&SaveHere().Content.ToString().Contains("已收藏")&&s.db.Favorites.Contains(m.Id)&&s.Picks.Votes[m.Id].Value==1&&s.preview==strip&&y==s.drawerScroll.VerticalOffset,"favorite in place");
  Assert(f.Saves.SequenceEqual([m.Id,m.Id]),"single save per click");
  s.ClosePane();Assert(s.Journey.Current==m.Id&&s.refreshDetail==null,"keep offer on closing details");
  s.ShowBook(m);Assert(SaveHere().IsEnabled&&SaveHere().Content.ToString()==CancelFavorite,"known favorite");
  Arrange();s.drawerScroll.ScrollToVerticalOffset(1150);Arrange();Pump(()=>!s.preview.Busy);
  strip=s.preview;y=s.drawerScroll.VerticalOffset;
  s.Shot(Path.Combine(dir,"cancel-favorite.png"));
  s.confirmRemoval=_=>false;Click(SaveHere());
  Assert(f.Removes.Count==0&&SaveHere().IsEnabled&&SaveHere().Content.ToString()==CancelFavorite,"declining removal leaves button ready");
  s.confirmRemoval=id=>id==m.Id;f.FailSave=true;Click(SaveHere());Pump(()=>!s.EditingFavorites);Arrange();
  Assert(SaveHere().IsEnabled&&SaveHere().Content.ToString().Contains("取消失败")&&s.db.Favorites.Contains(m.Id)&&s.Picks.Votes.ContainsKey(m.Id)&&s.preview==strip,"failed remove unchanged");
  f.FailSave=false;f.HoldSave=InteractiveFixture.Block();Click(SaveHere());
  Assert(!SaveHere().IsEnabled&&SaveHere().Content.ToString().Contains("正在取消"),"one in-flight removal");
  f.HoldSave.SetResult();Pump(()=>!s.EditingFavorites);Arrange();
  Assert(f.Removes.SequenceEqual([m.Id,m.Id])&&!s.db.Favorites.Contains(m.Id)&&!s.Picks.Votes.ContainsKey(m.Id)&&s.Journey.Current==m.Id&&s.preview==strip&&s.drawerScroll.VerticalOffset==y&&SaveHere().Content.ToString()=="收藏到官网","remove without losing preview");
  s.ClosePane();s.Vote(1);var manual=s.Picks.Votes[m.Id];
  Button OfferButton(string caption)=>Visuals<Button>(s.body).Single(b=>b.Content?.ToString()==caption);
  Arrange();Click(OfferButton("收藏到官网"));Pump(()=>!s.EditingFavorites);Arrange();
  Assert(s.db.Favorites.Contains(m.Id)&&!s.db.Retired.Contains(m.Id),"can add removed favorite again");
  foreach(var (type,payload) in new[]{("text/html","<html>Sign in</html>"),("application/json","{\"is_favorited\":true}"),("application/json","{\"success\":false}")}){
   f.NextFavoriteResponse=new(System.Net.HttpStatusCode.OK){Content=new StringContent(payload,System.Text.Encoding.UTF8,type)};
   Click(OfferButton(CancelFavorite));Pump(()=>!s.EditingFavorites);Arrange();
   Assert(s.db.Favorites.Contains(m.Id)&&OfferButton(CancelFavorite).IsEnabled&&s.Picks.Votes[m.Id]==manual,"unsuccessful response kept favorite");
  }
  Click(OfferButton(CancelFavorite));Pump(()=>!s.EditingFavorites);Arrange();
  Assert(s.Picks.Votes[m.Id]==manual&&s.Journey.Current==m.Id&&!s.db.Favorites.Contains(m.Id)&&s.db.Items.ContainsKey(m.Id)&&f.Removes.Count==6,"queue removal keeps manual like");
  var reloaded=Library.Load(s.home);Assert(!reloaded.Favorites.Contains(m.Id)&&reloaded.Explore.Current(s.Today).Current==m.Id,"removal persists");
  // Paused sync can show a known favorite before the full set has committed.
  // A delete shifts all page boundaries. Invalidate the cursor, not the
  // other records that were already visible.
  s.Go(1);s.db.Favorites=[6100];s.db.Item(6100).Title="Older";
  s.db.CursorState=new(2,10,[m.Id,6102],true,null,true);s.db.Item(6102).Title="Newer";
  s.ShowBook(m);Arrange();Assert(SaveHere().Content.ToString()==CancelFavorite,"paused favorite available for removal");
  Click(SaveHere());Pump(()=>!s.EditingFavorites);Arrange();
  Assert(s.db.CursorState==null&&s.db.NeedFullFavorites&&s.db.Favorites.SequenceEqual([6102,6100])&&SaveHere().Content.ToString()=="收藏到官网","editing paused prefix keeps other records");
  s.Close();
 }
}
