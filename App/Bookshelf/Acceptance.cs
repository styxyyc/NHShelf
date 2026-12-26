#nullable disable
namespace NativeShelf.Bookshelf;

using System.Windows.Threading;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
internal partial class Shelf{
 static void Assert(bool ok,string label){if(!ok)throw new Exception(label);}
 static void Click(Button b){Assert(b.IsEnabled,"disabled "+b.Content);b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
 static void MockCover(string path,int n){
  using var b=new SixLabors.ImageSharp.Image<Rgba32>(270,370);
  var colors=new[]{"283A68","347F88","A84F63","4C4D91","BB713E","28545D"};
  var main=SixLabors.ImageSharp.Color.ParseHex(colors[n%colors.Length]).ToPixel<Rgba32>();
  for(int x=0;x<b.Width;x++)for(int y=0;y<b.Height;y++){
   double f=0.62+0.38*y/370.0;
   if(Math.Pow(x-(80+n*17%130),2)+Math.Pow(y-140,2)<5600)f=1.52;
   if(y>245+40*Math.Sin(x/45.0+n))f=0.48;
   if(y>300+30*Math.Sin(x/39.0+n))f=0.27;
   b[x,y]=new Rgba32((byte)Math.Min(255,main.R*f+10),(byte)Math.Min(255,main.G*f+10),(byte)Math.Min(255,main.B*f+12));
  }
  using var file=File.Create(path);b.Save(file,new WebpEncoder());
 }
 static void Pump(Func<bool> done){
  var watch=Stopwatch.StartNew();
  while(!done()){
   var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);
   if(watch.Elapsed.TotalSeconds>12)throw new Exception("timeout");Thread.Sleep(5);
  }
 }
 void Shot(string path,int w=1120,int h=738){
  var root=(FrameworkElement)Content;root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
  var bmp=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bmp.Render(root);
  var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));using var f=File.Create(path);enc.Save(f);
 }
 static void CheckV4(string root){
  var exe=Path.Combine(root,"mock.exe");var prev=exe+".previous";
  File.WriteAllText(exe,"4");File.WriteAllText(prev,"331");ReplaceWithPrevious(exe,prev);
  Assert(File.ReadAllText(exe)=="331"&&Directory.GetFiles(root,"mock.exe.*.bak").Any(p=>File.ReadAllText(p)=="4"),"rollback");
  string path=Path.Combine(root,"migration");Directory.CreateDirectory(path);
  var seed=new Library{Folder=path,Favorites=[1,2],Pick=[2],AutoCache=false,Covers=false};
  var m=seed.Item(1);m.Title="测试银河旅人";m.Pages=100;m.Tags["artist"]=["Ocean"];m.Tags["tag"]=["summer","sea"];
  seed.Item(2).Title="Black Tree";
  File.WriteAllBytes(Path.Combine(path,"library-v2.json"),JsonSerializer.SerializeToUtf8Bytes(seed));
  var t=new Shelf(path,new Tests());t.Go(1);
  Assert(t.db.SearchIndex(path,"银河旅").SetEquals([1])&&t.db.SearchIndex(path,"tree").SetEquals([2]),"fts migration");
  t.db.Groups["分组"]=[1];t.db.Fresh=[1];t.RecordVisit(1,5,100,"","");
  t.rule=new("分组","ocean","sea,summer","night",50,120,2,true);
  t.Results();Assert(t.visible.SequenceEqual(new[]{1}),"combined filter");
  t.rule=t.rule with{Exclude="summer"};t.Results();Assert(t.visible.Count==0,"exclude");
  t.db.Snapshot(path,"manual");t.db.Favorites.Clear();t.Save();
  t.db=Library.RestoreBackup(path,Directory.GetFiles(Path.Combine(path,"backups"),"*-manual.json").Single());
  Assert(t.db.Favorites.Count==2&&t.LastRead(1)==5&&t.db.Groups.Count==1,"restore backup");
  t.db.FilenamePattern="{artist} - {title}";Assert(Path.GetFileName(Engine.Filename(t.db,1,"")).StartsWith("1 - Ocean"),"template");
  t.rule=new();t.Go(1);t.anchor=1;t.Range(2);Assert(t.db.Pick.Count==2,"range");
  t.Priority(1);t.Priority(2);Assert(t.db.Queue.SequenceEqual(new[]{2,1}),"priority");
  t.CollapseNav();Assert(t.db.Compact,"compact");t.CollapseNav();
  t.Go(7);Assert(t.visible.SequenceEqual(new[]{1}),"history");t.Close();
 }
 internal static void Verify(string dir){
  SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());string test=Path.Combine(dir,"qa-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(test);
  File.WriteAllText(Path.Combine(test,"queue.json"),JsonSerializer.Serialize(new{Ids=Enumerable.Range(1,608),Folder=test}));
  string disconnected=Path.Combine(test,"offline");
  var offline=new Shelf(disconnected,new Tests{rejectFirst=true});offline.Go(1);offline.Sync();
  offline.drawer.Children.OfType<PasswordBox>().Single().Password=" Authorization: Key test ";
  Click(offline.drawerActions.Children.OfType<Button>().Last());Pump(()=>!offline.Busy);
  Assert(Library.Load(disconnected).LastSync.Contains("401")&&File.Exists(offline.KeyPath),"first page rejected");offline.Close();
  var retry=new Shelf(disconnected,new Tests());retry.Go(1);
  Assert(retry.key=="test"&&retry.syncInfo.Text.Contains("401"),"key after first error");
  retry.ResumeFavorites();Pump(()=>!retry.Busy);
  Assert(retry.visible.SequenceEqual(new[]{1,2}),"retry after restart");
  retry.db.WebChanged=true;retry.db.Favorites=[2,1];retry.Go(1);Pump(()=>!retry.Busy);
  Assert(!retry.db.WebChanged&&retry.visible.SequenceEqual(new[]{1,2}),"website change refresh");
  retry.ForgetKey();retry.Go(6);
  var panel=(StackPanel)((Border)retry.body.Children[^1]).Child;
  panel.Children.OfType<PasswordBox>().Single().Password="saved";
  Click(panel.Children.OfType<StackPanel>().Last().Children.OfType<Button>().First());
  retry.RestoreKey();Assert(retry.key=="saved","settings save");retry.Close();
  var data=Library.Load(test);
  Assert(data.Inbox.Count==608&&data.Queue.Count==0&&data.Pick.Count==0,"migration");
  Directory.CreateDirectory(Path.Combine(test,"thumbs"));
  string[] names=["远山来信","午后的图书馆","银河旅人","四月物语","波光与飞鸟","草木之间","夜航手记","周末散步指南","岛屿日记","薄暮森林","纸上的花园","长街尽头"];
  foreach(int i in Enumerable.Range(1,25)){
   var m=data.Item(i);m.Title=names[(i-1)%12]+"   Vol. "+(i/12+1);m.Pages=i*3+12;m.Likes=i*113;
   m.Cover="galleries/"+i+"/thumb.webp";m.Tags["artist"]=[i%2==0?"叶青":"白露"];m.Tags["language"]=["chinese"];m.Tags["tag"]=["旅行","城市","夏日"];
   m.Thumbs=Enumerable.Range(1,6).Select(n=>"galleries/"+n+"/thumb.webp").ToArray();
   MockCover(Path.Combine(test,"thumbs",i+"-thumb.webp"),i);data.Favorites.Add(i);
  }
  data.Save(test);
  CheckV4(test);CheckExplore(dir,test);CheckInteractive(dir,test);CheckNewControls(dir,test);VerifyQuickSync(dir,test);VerifyEdition(dir,test);VerifyRecommendations(dir,test);VerifyPreviewSpeed(dir,test);
  TimeSpan elapsed=TimeSpan.Zero;
  var f=new Shelf(test,new Tests(),clock:()=>DateTimeOffset.UtcNow+elapsed);f.Render();
  Pump(()=>f.cards.Count==12 && (f.activity.Text.Length>0 || f.cards.Values.All(x=>x.img.Source!=null)));Assert(f.cards.Values.All(x=>x.img.Source!=null),f.activity.Text+" "+f.cards[1].img.ToolTip);
  Assert(f.db.Pick.Count==0&&f.db.Queue.Count==0,"auto select");
  Click(f.choices[1]);Click(f.choices[4]);f.Note("点击封面查看详情和预览。跨页选择会保留。");f.Shot(Path.Combine(dir,"favorites.png"));
  f.Import();f.drawer.Children.OfType<TextBox>().Single().Text="1 2 3 4 5 6 7 8 9 10 10";
  Click(f.drawerActions.Children.OfType<Button>().Single());Pump(()=>f.reading.IsCompleted);
  CheckBox[] Tiles()=>f.drawer.Children.OfType<UniformGrid>().Single().Children.OfType<Border>().Select(b=>((DockPanel)b.Child).Children.OfType<CheckBox>().Single()).ToArray();
  Assert(Tiles().Length==8&&!Tiles()[0].IsEnabled&&Tiles()[1].IsChecked==false,"import disabled");
  Tiles()[1].IsChecked=true;Tiles()[2].IsChecked=true;f.Shot(Path.Combine(dir,"import.png"));
  Click(f.drawer.Children.OfType<StackPanel>().Last().Children.OfType<Button>().Last());
  Assert(Tiles().Length==2,"dedup");Tiles()[1].IsChecked=true;
  Click(f.drawerActions.Children.OfType<Button>().Single());Assert(f.view==3&&f.db.Pick.SequenceEqual(new[]{1,4,2,3,10})&&f.db.Queue.Count==0,"import across pages");
  f.db.Pick=[1,4];f.Go(1);f.PreviewImport([5]);Tiles()[0].IsChecked=true;f.ClosePane();
  Assert(f.db.Pick.Count==2&&f.db.Inbox.Count==608,"cancel");
  f.Shot(Path.Combine(dir,"small.png"),900,580);
  f.FiltersPane();f.Shot(Path.Combine(dir,"filters.png"));f.ClosePane();
  f.CheckPreviews(dir);
  int beforeHits=f.engine.Hits,beforeDecodes=f.engine.Decodes;var cachedBitmap=f.cards[1].img.Source;var oldCard=f.cards[1].title;oldCard.Text="stale";
  Click(f.tools.Children.OfType<Button>().Single(x=>x.Content.ToString()=="刷新页面"));
  Pump(()=>f.front.IsCompleted);
  Assert(f.engine.Hits-beforeHits==12&&f.engine.Decodes==beforeDecodes,"warm 12 cards");
  Assert(ReferenceEquals(cachedBitmap,f.cards[1].img.Source)&&f.cards[1].title.Text==f.db.Item(1).Name()&&f.db.Pick.SequenceEqual(new[]{1,4}),"manual refresh");
  f.query="叶青";f.Results();Assert(f.visible.Count==12&&f.visible.All(i=>i%2==0),"filter");
  Click(f.bar.Children.OfType<Button>().Single(x=>x.Content.ToString()=="全选本页"));
  Assert(f.db.Pick.Count==13&&!f.db.Pick.Contains(3),"page selection");
  Click(f.bar.Children.OfType<Button>().Single(x=>x.Content.ToString()=="取消本页"));
  Assert(f.db.Pick.SequenceEqual(new[]{1}),"selection removed");
  f.query="";f.page=2;f.Results();Click(f.choices[16]);Assert(Library.Load(test).Pick.SequenceEqual(new[]{1,16}),"persist cross page");
  Click(f.review);Assert(f.view==3&&f.visible.Count==2,"review");
  f.query="远山";f.Results();Assert(f.matched.SequenceEqual(new[]{1}),"review filter");Click(f.review);Assert(f.db.Pick.SequenceEqual(new[]{16}),"unmatched selection");f.db.Pick.Clear();Assert(f.view==4&&f.db.Queue.SequenceEqual(new[]{1})&&!f.Busy,"queue only selected");
  f.Shot(Path.Combine(dir,"queue.png"),920,600);
  f.Go(6);f.Shot(Path.Combine(dir,"settings.png"),920,600);
  f.Go(0);f.Shot(Path.Combine(dir,"discovery.png"));
  f.query="landscape";f.Online(1,true);Pump(()=>!f.Busy);Assert(f.visible.SequenceEqual(new[]{991}),"search "+f.activity.Text);
  f.engine.Tags(f.db,f.found,(n,t)=>{},default).GetAwaiter().GetResult();Assert(f.db.Item(991).Match("testartist chinese"),"tag resolution");
  f.Online(1,true,true);Pump(()=>!f.Busy);Assert(f.last=="最新上架"&&f.hits==1,"latest");
  f.Go(1);f.cacheStop=new CancellationTokenSource();var pausedBackground=f.cacheStop.Token;
  f.Sync();var pass=f.drawer.Children.OfType<PasswordBox>().Single();pass.Password="test";f.drawer.Children.OfType<CheckBox>().Single().IsChecked=true;
  Click(f.drawerActions.Children.OfType<Button>().Last());Pump(()=>!f.Busy);
  Assert(!pausedBackground.IsCancellationRequested&&!f.Syncing&&f.db.AutoCache,"sync does not cancel the cache worker");f.cacheStop.Dispose();f.cacheStop=null;
  Assert(f.db.Favorites.SequenceEqual(new[]{1,2})&&f.db.Queue.SequenceEqual(new[]{1})&&f.db.Pick.Count==0,"sync isolation "+f.activity.Text);
  Assert(File.Exists(f.KeyPath)&&File.ReadAllBytes(f.KeyPath).Length>4,"encrypted key");
  var limited=new Tests{throttle=true};
  f.paint.Cancel();
  var check=new Shelf(test,limited);check.Go(1);check.StartFavorites("test",false,true);
  Pump(()=>check.retryNow.Visibility==Visibility.Visible);
  Click(check.tools.Children.OfType<Button>().Single(x=>x.Content.ToString()=="暂停同步"));Pump(()=>!check.Busy);
  Assert(check.db.CursorState?.Next==2&&check.db.Favorites.Count==2,"saved page 2");check.Close();
  var mock=new Tests();var resumed=new Shelf(test,mock);resumed.Go(1);
  Click(resumed.tools.Children.OfType<Button>().Single(x=>x.Content.ToString().StartsWith("恢复同步")));
  Pump(()=>!resumed.Busy);
  Assert(mock.requested.SequenceEqual(new[]{2})&&resumed.db.CursorState==null&&resumed.db.Favorites.SequenceEqual(new[]{1,2}),"page resume");
  mock.throttle=true;resumed.StartFavorites("test",false,true);Pump(()=>resumed.retryNow.Visibility==Visibility.Visible);
  Click(resumed.retryNow);Pump(()=>!resumed.Busy);
  Assert(mock.requested.SequenceEqual(new[]{2,1,2,2})&&resumed.db.Until==default,"retry now");
  mock.incrementalCase=true;mock.requested.Clear();
  resumed.db.Item(1).Title="Preserved";resumed.sort=2;resumed.StartFavorites("test",false);Pump(()=>!resumed.Busy);
  Assert(resumed.updates==5&&resumed.syncInfo.Text.Contains("新增"),"per-item refresh feedback "+resumed.updates+" "+resumed.syncInfo.Text+" "+resumed.activity.Text);
  Assert(mock.requested.SequenceEqual(new[]{1,2,3})&&resumed.db.Favorites.SequenceEqual(new[]{86,1,2,900,17})&&resumed.sort==2&&resumed.visible.SequenceEqual(resumed.db.Favorites.OrderByDescending(id=>resumed.db.Item(id).Likes))&&resumed.db.Item(1).Title=="Preserved"&&resumed.Scope()[0]==86,"latest-first sync preserves the chosen display sort");
  resumed.StartFavorites("test",false);Pump(()=>!resumed.Busy);
  Assert(mock.requested.SequenceEqual(new[]{1,2,3,1,2,3})&&resumed.db.Favorites.Count==5&&resumed.db.Item(1).Title=="Preserved"&&resumed.db.Item(17).Title=="Fetched 17","skip repeated");
  var stale=resumed.db.Item(86);stale.Cover="galleries/860/cover.webp";stale.Thumbs=["galleries/860/1t.jpg","galleries/1/1t.jpg"];
  resumed.db.Item(17).Cover="galleries/170/thumb.webp";resumed.db.Item(17).Title="Moved";
  var cache=Path.Combine(test,"thumbs");
  foreach(string suffix in new[]{"860-cover.webp","860-1t.jpg","860-thumb.jpg.webp","170-thumb.webp","1-1t.jpg"})File.WriteAllText(Path.Combine(cache,suffix),"cached");
  var cbz=Path.Combine(test,"86 - kept.cbz");File.WriteAllText(cbz,"keep");
  mock.reordered=mock.badTotal=true;
  resumed.StartFavorites("test",false);Pump(()=>!resumed.Busy);
  Assert(resumed.db.Favorites.Contains(86)&&File.Exists(Path.Combine(cache,"860-cover.webp")),"bad total must preserve");
  mock.badTotal=false;resumed.StartFavorites("test",false);Pump(()=>!resumed.Busy);
  Assert(resumed.db.Favorites.SequenceEqual(new[]{17,1,900,2})&&resumed.db.Item(17).Title=="Moved"&&File.Exists(Path.Combine(cache,"170-thumb.webp")),"moved reused");
  Assert(!resumed.db.Items.ContainsKey(86)&&!resumed.Scope().Contains(86)&&!Directory.EnumerateFiles(cache,"860-*").Any()&&File.Exists(Path.Combine(cache,"1-1t.jpg"))&&File.Exists(cbz),$"unfavorite cleanup item={resumed.db.Items.ContainsKey(86)} files={string.Join(",",Directory.GetFiles(cache,"860-*").Select(Path.GetFileName))} shared={File.Exists(Path.Combine(cache,"1-1t.jpg"))}");
  resumed.db.Until=DateTimeOffset.UtcNow.AddMinutes(10);resumed.engine.ServerUntil=DateTimeOffset.UtcNow.AddMinutes(2);
  Assert(!resumed.engine.ResumeDelay(),"server delay");
  resumed.db.Until=default;resumed.Close();
  var restored=new Shelf(test,new Tests());restored.Sync();
  var field=restored.drawer.Children.OfType<PasswordBox>().Single();
  Assert(field.Password=="test","restart autofill");
  field.Password="rejected";Click(restored.drawerActions.Children.OfType<Button>().Last());Pump(()=>!restored.Busy);
  restored.RestoreKey();Assert(restored.key=="test","bad replacement");
  restored.ForgetKey();Assert(!File.Exists(restored.KeyPath)&&restored.key=="","clear key");restored.Close();
  f.db.Queue=[123];f.Go(4);Click(f.tools.Children.OfType<Button>().Single(x=>x.Content.ToString()=="开始下载"));Pump(()=>!f.Busy);
  Assert(f.files.ContainsKey(123)&&f.db.Queue.Count==0,"full UI download "+f.activity.Text);f.Go(5);Assert(f.visible.Contains(123),"local library");f.paint.Cancel();
  Assert(f.db.Grants.Count==1,"503 then fallback");
  f.DownloadBooks(654,"test");Pump(()=>!f.Busy);Assert(f.files.ContainsKey(654)&&f.activity.Text.Contains("官网整包 1"),"official pack "+f.activity.Text);
  f.Go(2);Assert(f.body.Children.Count==2&&Library.Load(test).History.Select(r=>r.Mode).SequenceEqual(new[]{"官网整包","逐页续传"}),"history");
  f.Shot(Path.Combine(dir,"history.png"));f.Go(4);
  f.DownloadBooks(403,"test");Pump(()=>!f.Busy);Assert(!f.files.ContainsKey(403)&&f.activity.Text.Contains("403"),"403 stop");
  f.db.Queue.Clear();f.DownloadBooks(429,"test");Pump(()=>!f.Busy);Assert(!f.files.ContainsKey(429)&&f.db.Until>DateTimeOffset.UtcNow,"429 guard");
  Assert(f.Rates.Remaining>TimeSpan.Zero,"shared hold on package 429");
  elapsed=TimeSpan.FromHours(1);
  f.db.Until=default;f.engine.ServerUntil=default;f.db.Queue.Clear();
  Assert(f.Rates.Remaining<=TimeSpan.Zero,"shared hold expires before cache warming");
  f.db.Favorites=[123,991];f.db.Inbox=[991,123,876];f.db.Pick.Clear();
  f.db.Item(123).Cover="galleries/123/cover.png";
  f.db.Item(123).Thumbs=["galleries/123/1.png","galleries/123/2.png"];
  f.db.Item(991).Thumbs=["galleries/991/1.png","galleries/991/2.png","galleries/991/3.png","galleries/991/4.png"];
  Assert(f.Scope().Length==2,"dedup scope");
  f.Settings.DisabledNetwork=Feature.Pictures;f.SaveSettings();
  var restricted=f.Warm(f.Scope());Pump(()=>restricted.IsCompleted);restricted.GetAwaiter().GetResult();
  Assert(!Engine.Cached(test,"galleries/123/cover.png")&&!Engine.Cached(test,"galleries/991/3.png"),"cover restriction includes background warming");
  f.Settings.DisabledNetwork=Feature.Metadata;f.SaveSettings();
  var warm=f.Warm(f.Scope());Pump(()=>warm.IsCompleted);warm.GetAwaiter().GetResult();
  f.Settings.DisabledNetwork=Feature.None;f.SaveSettings();
  Assert(Engine.Cached(test,"galleries/123/cover.png")&&Engine.Cached(test,"galleries/991/3.png")&&!Engine.Cached(test,"galleries/991/4.png")&&f.db.Queue.Count==0,"offscreen previews "+f.cacheStatus.Text);
  f.PickOnline(4321,"demo","https://t1.nhentai.net/galleries/4321/thumb.webp");
  f.PickOnline(4321,"demo","https://t1.nhentai.net/galleries/4321/thumb.webp");
  Assert(f.db.Pick.Count(i=>i==4321)==1&&!f.db.Queue.Contains(4321),"online select once");
  Assert(ImagePath(new Uri("https://outside.example/galleries/1/1t.jpg"))=="","image origin");
  f.Go(6);f.Shot(Path.Combine(dir,"cache-settings.png"),920,590);f.Close();
 }
}
