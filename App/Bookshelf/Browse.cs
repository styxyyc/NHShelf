#nullable disable
namespace NativeShelf.Bookshelf;

using Microsoft.Win32;
using System.IO.Compression;
internal partial class Shelf{
 Dictionary<int,(Image img,TextBlock title,TextBlock stats)> cards=new();
 void Card(Panel p,Manga m){
  var stack=new StackPanel();var box=Box(p,stack,9);box.Margin=new Thickness(0,0,12,13);
  var top=Add(stack,new Grid{Height=191,Background=ColorOf("#E9EBF5"),Cursor=Cursors.Hand,ClipToBounds=true});
  var number=Txt(top,"#"+m.Id,16,"#8089A3",true);number.HorizontalAlignment=HorizontalAlignment.Center;
  var image=Add(top,new Image{Stretch=Stretch.Uniform});
  var choose=Btn(null,"",()=>Toggle(m.Id));choose.HorizontalAlignment=HorizontalAlignment.Right;choose.VerticalAlignment=VerticalAlignment.Top;choose.Margin=new Thickness(6);choose.Padding=new Thickness(9,5,9,5);choose.Tag=box;StyleChoice(choose,m.Id);
  var title=Txt(stack,"",13,ink,true,new Thickness(2,8,2,4));title.Height=40;title.LineHeight=19;title.TextTrimming=TextTrimming.CharacterEllipsis;title.Cursor=Cursors.Hand;
  var stats=Txt(stack,"",11,muted,false,new Thickness(2,0,0,2));stats.TextWrapping=TextWrapping.NoWrap;stats.TextTrimming=TextTrimming.CharacterEllipsis;
  top.MouseLeftButtonUp+=(s,e)=>ShowBook(m);title.MouseLeftButtonUp+=(s,e)=>ShowBook(m);
  CardActions(box,top,m);
  if(view!=5){Add(top,choose);choices[m.Id]=choose;}
  cards[m.Id]=(image,title,stats);RefreshCard(m);
 }
 async Task CacheCover(Manga m,CancellationToken ct){
  var bitmap=await engine.Picture(home,m.Cover,360,ct,false);
  ct.ThrowIfCancellationRequested();
  if(cards.TryGetValue(m.Id,out var card)&&bitmap!=null&&!files.ContainsKey(m.Id))card.img.Source=bitmap;
  RefreshCard(m);
 }
 void RefreshCard(Manga m){
  if(!cards.TryGetValue(m.Id,out var c))return;
  c.title.Text=m.Name();c.title.ToolTip=m.Name()+"\n"+m.JP;
  c.stats.Text=$"#{m.Id}   "+(m.Pages>0?$"{m.Pages} 页   ♥ {m.Likes:N0}":"点击查看详情");c.stats.ToolTip=m.Tag("artist")+"  "+m.Tag("language");
 }
 async Task Covers(int[] ids,CancellationToken ct,bool localOnly=false){
  using var use=NetworkScope.Enter(Feature.Pictures);
  bool dirty=false;int err=0;
  try{
   // Render local hits first. Only disk reads and decoding overlap, never API calls.
   var cached=ids.Where(id=>files.ContainsKey(id)||(db.Covers&&Engine.Cached(home,db.Item(id).Cover))).ToArray();
   foreach(var chunk in cached.Chunk(4)){
    ct.ThrowIfCancellationRequested();
    await Task.WhenAll(chunk.Select(async id=>{
     if(!cards.TryGetValue(id,out var card)||card.img.Source!=null)return;
     try{
      var bitmap=files.TryGetValue(id,out var local)?await Task.Run(()=>LocalPic(local,0,360),ct):await engine.Picture(home,db.Item(id).Cover,360,ct,true);
      ct.ThrowIfCancellationRequested();card.img.Source=bitmap;
     }catch(Exception ex)when(ex is not OperationCanceledException){card.img.ToolTip=ex.Message;}
    }));
   }
   ct.ThrowIfCancellationRequested();
   foreach(int id in ids.OrderBy(i=>db.Items.GetValueOrDefault(i)?.Title=="")){
    ct.ThrowIfCancellationRequested();var m=db.Item(id);if(!cards.TryGetValue(id,out var c))continue;
    try{
     if(c.img.Source!=null||localOnly)continue;
     if(files.TryGetValue(id,out var local)){
      var bmp=await Task.Run(()=>LocalPic(local,0,360),ct);ct.ThrowIfCancellationRequested();c.img.Source=bmp;continue;
     }
     if(!db.Covers||c.img.Source!=null||db.Retired.Contains(id)&&view!=0)continue;
     if(m.Title==""&&!Settings.Offline&&!Disabled(Feature.Metadata)&&view!=3&&query==""){using var meta=NetworkScope.Enter(Feature.Metadata);await engine.Detail(db,id,ct);dirty=true;RefreshCard(m);}
     if(m.Cover!=""){var bmp=await engine.Picture(home,m.Cover,360,ct,localOnly||Settings.Offline||Disabled(Feature.Pictures));ct.ThrowIfCancellationRequested();c.img.Source=bmp;}
    }catch(Halt ex){Note(ex.Message);break;}catch(Exception e)when(e is not OperationCanceledException){err++;c.img.ToolTip=e.Message;}
   }
   if(!Busy&&db.Covers&&err>0)Note($"{err} 个封面或资料暂不可用，点击作品查看详情");else if(!Busy&&activity.Text.StartsWith("正在请求"))Note("点击封面查看详情和预览。跨页选择会保留。");
  }catch(OperationCanceledException){}finally{if(dirty)Save();}
 }
 static BitmapSource LocalPic(string file,int index,int width){
  using var zip=ZipFile.OpenRead(file);return ReadLocalPage(OrderedPages(zip)[index],width);
 }
 void Pane(string title){
  StopOfferCovers();paint.Cancel();detail.Cancel();detail=new();drawer.Children.Clear();drawerActions.Children.Clear();drawerTitle.Text=title;drawerScroll.ScrollToTop();shade.Visibility=Visibility.Visible;dismiss.Focus();
 }
 void ClosePane(){
  if(shade.Visibility!=Visibility.Visible)return;
  detail.Cancel();shade.Visibility=Visibility.Collapsed;drawer.Children.Clear();drawerActions.Children.Clear();
  if(away||nativeList!=null||taskTiles!=null)return;
  if(view==ExploreView&&Journey!=null&&!LoadingTrail){Render();return;}
  if(view<6&&view!=4){paint.Cancel();paint=new();front=Covers(visible.ToArray(),paint.Token);}
 }
 Action refreshDetail;
 void ShowBook(Manga m){
  if(Filling&&m.Thumbs.Length==0&&!files.ContainsKey(m.Id))StopExplore();
  Pane("作品详情   /   #"+m.Id);
  var actionToken=detail.Token;
  string error="";bool sending=false,removing=false;
  var favorite=Btn(drawerActions,"收藏到官网",()=>{
   if(EditingFavorite(m.Id)||key=="")return;
   sending=true;error="";removing=IsSaved(m.Id);
   UpdateFavorite(m.Id,!removing,message=>{if(!actionToken.IsCancellationRequested)error=message;});
  });
  var manage=Btn(drawerActions,"",()=>{
   if(files.TryGetValue(m.Id,out var path)){Open(path);return;}
   if(Free(m.Id)){Toggle(m.Id);ClosePane();return;}
   if(view!=4)Go(4);else PrioritizeWaiting(m.Id);
  });
  var pack=Btn(drawerActions,"官网整包 CBZ",()=>{
   if(!Free(m.Id))return;
   if(!QueueBusy){AskForPack(m.Id);return;}
   db.Enqueue([m.Id],files);SaveChanges();Nav();nativeList?.AvailabilityChanged(m.Id);
   host?.Notice("已加入等待列表，本轮下载不会自动追加。");
  });
  var read=Btn(drawerActions,"在线阅读",()=>OpenOnline(m.Id,true),true);
  ToolTipService.SetShowOnDisabled(pack,true);
  ToolTipService.SetShowOnDisabled(favorite,true);
  refreshDetail=()=>{
   if(actionToken.IsCancellationRequested)return;
   sending=EditingFavorite(m.Id);
   bool saved=IsSaved(m.Id);
   favorite.Content=sending?(removing?"正在取消…":"正在收藏…"):error!=""?(removing?"取消失败 · 重试":"收藏失败 · 重试"):saved?CancelFavorite:"收藏到官网";
   favorite.IsEnabled=!sending&&key!=""&&FavoriteUnavailable==null;
   favorite.Background=saved?ColorOf(soft):(Brush)Resources["Tile"];
   favorite.Foreground=ColorOf(saved?Highlight:ink);
   favorite.ToolTip=FavoriteUnavailable??(key==""?"请在设置中保存 API Key":error!=""?error:saved?"从官网取消收藏，保留当前预览位置":
    view==ExploreView&&Journey?.Current==m.Id?"收藏到官网并勾选「多推这类」":"加入官网收藏夹");
   bool local=files.ContainsKey(m.Id),free=Free(m.Id);
   read.Content=LastRead(m.Id)>0?"续读 P"+LastRead(m.Id):local?"本地阅读":"在线阅读";
   if(free)StyleChoice(manage,m.Id);
   else {
    manage.Content=local?"打开 CBZ":view!=4?"查看队列":active==m.Id?"下载中":runningBatch!=null?"下一本":"置顶";
    manage.IsEnabled=local||view!=4||active!=m.Id&&db.Queue.IndexOf(m.Id)>(active>0&&db.Queue.FirstOrDefault()==active?1:0);
   }
   pack.Visibility=free?Visibility.Visible:Visibility.Collapsed;
   pack.Content=QueueBusy?"加入队列":PageOnly?"逐页下载":"官网整包 CBZ";
   pack.IsEnabled=QueueBusy||!Settings.Offline&&!CannotDownload;
   pack.ToolTip=QueueBusy?"加入等待列表，本轮任务不会自动追加":Settings.Offline?"离线模式下无法下载":CannotDownload||PageOnly?DownloadHint:"使用一次官网整包下载请求";
  };
  actionToken.Register(()=>refreshDetail=null);
  refreshDetail();
  reading=Details(m,detail.Token);
 }
 Image BookHeader(Manga m){
   var line=new DockPanel();Box(drawer,line);
   var placeholder=Add(line,new Grid{Width=138,Height=195,Background=ColorOf("#F2F4F8"),Margin=new Thickness(0,0,16,0)});
   var caption=Txt(placeholder,"#"+m.Id,13,muted,true);caption.HorizontalAlignment=HorizontalAlignment.Center;
   var cover=Add(placeholder,new Image{Stretch=Stretch.Uniform});
   var meta=Add(line,new StackPanel());Txt(meta,m.Name(),16,ink,true);
   if(m.JP!=m.Name())Txt(meta,m.JP,12,muted,false,new Thickness(0,5,0,6));
   Txt(meta,(m.Pages>0?m.Pages+" 页   ·   ":"")+$"♥ {m.Likes:N0}"+(m.Date>0?"   ·   "+DateTimeOffset.FromUnixTimeSeconds(m.Date).ToString("yyyy-MM-dd"):""),13,accent,true,new Thickness(0,8,0,7));
   foreach(var (type,label) in new[]{("artist","作者"),("group","社团"),("language","语言"),("category","分类"),("parody","原作"),("character","角色"),("tag","标签")}){
    string tags=m.Tag(type);if(tags!="")Txt(type=="tag"||type=="character"?drawer:meta,label+"   "+tags,13,ink,false,new Thickness(0,3,0,5));
   }
   Btn(drawer,"找相似",()=>Similar(m.Id)).HorizontalAlignment=HorizontalAlignment.Left;
   return cover;
 }
 bool DetailOffline=>Settings.Offline;
 async Task Details(Manga m,CancellationToken ct){
  try{
   bool local=files.TryGetValue(m.Id,out var path);
   string warn="";
   engine.QuickRequest.Value=true;engine.ForegroundPreview.Value=true;
   if(m.Thumbs.Length==0&&!local&&!DetailOffline){
    var quick=BookHeader(m);
    if(m.Cover!="")quick.Source=engine.Memory(home,m.Cover);
    Txt(drawer,"正在读取标签与预览目录…",13,muted,false,new Thickness(0,15,0,0));
    try{
     using var request=NetworkScope.Enter(Feature.Detail);
     await engine.Detail(db,m.Id,ct);ct.ThrowIfCancellationRequested();
     m=db.Item(m.Id);Save();RefreshCard(m);
    }catch(Exception ex)when(ex is not OperationCanceledException){warn=ex.Message;}
   }
   ct.ThrowIfCancellationRequested();drawer.Children.Clear();
   var cover=BookHeader(m);
   if(!local&&m.Cover!="")cover.Source=engine.Memory(home,m.Cover);
   if(warn!=""){
    Txt(drawer,warn,13,"#AD3245");
    Btn(drawer,"重试预览",()=>ShowBook(m)).HorizontalAlignment=HorizontalAlignment.Left;
   }
   if(DetailOffline&&!local)Txt(drawer,"离线模式，仅显示缓存内容。",13,muted);
   if(local&&m.Thumbs.Length==0&&!Settings.Offline)Btn(drawer,"联网补全标签",()=>_=FillOne(m,ct));
   await PreviewPages(m,local?path:null,cover,ct);
  }catch(OperationCanceledException){}catch(Exception ex){if(!ct.IsCancellationRequested)Txt(drawer,ex.Message,13,"#AD3245");}
 }
 async Task FillOne(Manga m,CancellationToken ct){
  using var use=NetworkScope.Enter(Feature.Metadata);
  try{await engine.Detail(db,m.Id,ct);ct.ThrowIfCancellationRequested();Save();ShowBook(m);}catch(Exception ex){if(!ct.IsCancellationRequested)Txt(drawer,ex.Message);}
 }
 void Import(){
  Pane("批量导入");
  Txt(drawer,"每行一个编号或作品链接，也可用空格、逗号分隔。导入后先挑选，不会开始下载。",14,muted);
  var input=Add(drawer,new TextBox{Height=230,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(0,15,0,10)});
  Btn(drawer,"选择 TXT 或 HTML 文件",()=>{
   var d=new OpenFileDialog{Filter="作品列表|*.html;*.htm;*.txt",Multiselect=true};
   if(d.ShowDialog()==true)foreach(string f in d.FileNames)input.AppendText("\n"+string.Join("\n",Engine.Parse(File.ReadAllText(f),!f.EndsWith(".txt",StringComparison.OrdinalIgnoreCase))));
  });
  Btn(drawer,"识别剪贴板",()=>{if(Clipboard.ContainsText())input.Text=string.Join("\n",Engine.Parse(Clipboard.GetText()));});
  var hint=Txt(drawer,"",13,muted);input.TextChanged+=(s,e)=>hint.Text="识别到 "+Engine.Parse(input.Text).Count()+" 个不同编号";
  if(db.Inbox.Count>0)Btn(drawer,"查看旧版导入记录  ·  "+db.Inbox.Count+" 本",()=>PreviewImport(db.Inbox.ToArray())).Margin=new Thickness(0,14,0,0);
  Btn(drawerActions,"预览并挑选",()=>{
   var ids=Engine.Parse(input.Text).ToList();if(ids.Count==0){hint.Text="未识别到编号";return;}
   PreviewImport(ids.ToArray());
  },true);
 }
}
