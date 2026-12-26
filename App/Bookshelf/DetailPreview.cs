#nullable disable
namespace NativeShelf.Bookshelf;

using System.IO.Compression;

// The drawer owns the only scrollbar. Its preview canvas reserves the whole
// book's height, while only the visible rows and one row either side exist.
internal partial class Shelf{
 PreviewStrip preview;
 const int columnCount=3;
 static ZipArchiveEntry[] OrderedPages(ZipArchive zip)=>zip.Entries
  .Where(e=>Regex.IsMatch(e.Name,@"(?i)\.(png|jpe?g|gif|webp|avif)$"))
  .OrderBy(e=>Regex.Replace(e.FullName,@"\d+",n=>n.Value.PadLeft(12,'0')),StringComparer.OrdinalIgnoreCase).ToArray();
 static BitmapSource ReadLocalPage(ZipArchiveEntry page,int width){
  if(page.Length>100000000)throw new InvalidDataException("图片过大");
  using var data=new MemoryStream();using var stream=page.Open();stream.CopyTo(data);
  return Engine.Decode(data.ToArray(),width);
 }
 sealed class PreviewArchive:IDisposable{
  readonly ZipArchive zip;
  readonly ZipArchiveEntry[] pages;
  public int Count=>pages.Length;
  public PreviewArchive(string path){
   zip=new ZipArchive(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete),ZipArchiveMode.Read);
   try{pages=OrderedPages(zip);}catch{zip.Dispose();throw;}
  }
  public BitmapSource Read(int page)=>ReadLocalPage(pages[page],800);
  public void Dispose()=>zip.Dispose();
 }
 async Task PreviewPages(Manga m,string local,Image cover,CancellationToken ct){
  PreviewArchive archive=local==null?null:await Task.Run(()=>new PreviewArchive(local),ct);
  int count=archive?.Count??m.Thumbs.Length;
  if(count==0||ct.IsCancellationRequested){
   archive?.Dispose();ct.ThrowIfCancellationRequested();
   Txt(drawer,"暂无可用预览",14,muted,false,new Thickness(0,16,0,0));return;
  }
  var row=Add(drawer,new DockPanel{Margin=new Thickness(0,15,0,10)});
  Right(row,Txt(null,"滚轮浏览  ·  点击放大",12,muted));
  Txt(row,$"内页预览    共 {count} 页",14,ink,true);
  preview=new PreviewStrip(this,m.Thumbs,archive,cover,ct);
  if(archive!=null)return;
  try{
   if(cover.Source!=null)return;
   if(!Engine.Cached(home,m.Cover))await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Loaded);
   ct.ThrowIfCancellationRequested();
   var img=await engine.Picture(home,m.Cover,360,ct,DetailOffline||db.Until>DateTimeOffset.UtcNow);
   ct.ThrowIfCancellationRequested();cover.Source=img;
  }catch(Exception ex)when(ex is not OperationCanceledException){cover.ToolTip=ex.Message;}
 }
 void ZoomPage(ImageSource source,string caption){
  var zoom=new Window{Owner=host,Title=caption,Icon=host?.Icon,ShowInTaskbar=false,Opacity=testing?0:1,Width=Math.Min(720,SystemParameters.WorkArea.Width),
   Height=Math.Min(920,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner,
   Background=ColorOf("#151823"),Content=new Image{Source=source,Stretch=Stretch.Uniform}};
  zoom.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)zoom.Close();};
  zoom.ShowDialog();
 }
 BitmapSource PreviewFromMemory(string path){
  if(string.IsNullOrEmpty(path))return null;
  var cached=engine.Memory(home,path);
  if(cached!=null)return cached;
  if(host?.PreviewImage(path) is {} hit)return hit;
  return null;
 }
 sealed class PreviewStrip{
  const int rowHeight=259;
  readonly Shelf owner;
  readonly Canvas canvas;
  readonly Image cover;
  readonly PreviewArchive archive;
  readonly string[] paths;
  readonly CancellationToken ct;
  readonly int total;
  readonly Dictionary<int,Tile> tiles=[];
  int first=-1,last,direction=1;
  long settleAt;
  double cellWidth;
  bool diskBusy,webBusy;
  CancellationTokenSource request;
  int fetching=-1;
  DateTimeOffset retryAfter;
  public bool Busy=>diskBusy||webBusy;
  sealed record Tile(int Index,StackPanel Box,Image Picture,TextBlock Hint){
   public bool Started;
  }
  public PreviewStrip(Shelf owner,string[] paths,PreviewArchive archive,Image cover,CancellationToken ct){
   this.owner=owner;this.paths=paths;this.archive=archive;this.cover=cover;this.ct=ct;
   total=archive?.Count??paths.Length;
   canvas=Add(owner.drawer,new Canvas{Height=Math.Ceiling((double)total/columnCount)*rowHeight,Background=Brushes.Transparent});
   owner.drawerScroll.ScrollChanged+=Scrolled;
   canvas.SizeChanged+=Resized;
   ct.Register(Stop);
  }
  void Scrolled(object sender,ScrollChangedEventArgs e){
   if(e.OriginalSource==owner.drawerScroll)UpdateRows();
  }
  void Resized(object sender,SizeChangedEventArgs e)=>UpdateRows();
  void Stop(){
   owner.drawerScroll.ScrollChanged-=Scrolled;canvas.SizeChanged-=Resized;
   owner.previewTop.Visibility=Visibility.Collapsed;
   request?.Cancel();
   foreach(var tile in tiles.Values)tile.Picture.Source=null;
   tiles.Clear();canvas.Children.Clear();
   if(!diskBusy)archive?.Dispose();
   if(owner.preview==this)owner.preview=null;
  }
  void UpdateRows(){
   if(ct.IsCancellationRequested||canvas.ActualWidth<=0||!canvas.IsDescendantOf(owner.drawer))return;
   double offset=owner.drawerScroll.VerticalOffset;
   var range=PageWindow.For(owner.drawerScroll,owner.drawer,canvas,total,columnCount,rowHeight);
   owner.previewTop.Visibility=offset>=rowHeight?Visibility.Visible:Visibility.Collapsed;
   if(offset>=rowHeight)
    owner.previewTop.Content=range.End>0?$"{Math.Min(total,range.First+1)}–{range.End} / {total}   ↑ 顶部":"↑ 回到顶部";
   double w=canvas.ActualWidth/columnCount;
   if(first==range.First&&last==range.End&&cellWidth==w)return;
   if(first>=0&&first!=range.First){
    direction=range.First>first?1:-1;
    settleAt=Environment.TickCount64+85;
   }
   first=range.First;last=range.End;cellWidth=w;
   int lo=range.StartBuffer,hi=range.EndBuffer;
   foreach(int i in tiles.Keys.Where(i=>i<lo||i>=hi).ToArray()){
    var old=tiles[i];tiles.Remove(i);old.Picture.Source=null;canvas.Children.Remove(old.Box);
   }
   if(fetching>=0&&!tiles.ContainsKey(fetching))request?.Cancel();
   for(int i=lo;i<hi;i++){
    if(!tiles.TryGetValue(i,out var tile))tiles[i]=tile=Create(i);
    if(!tile.Started&&archive==null&&owner.PreviewFromMemory(paths[i]) is {} hit){
     tile.Picture.Source=hit;tile.Hint.Text="";tile.Started=true;
    }
    tile.Box.Width=Math.Max(1,w-8);
    Canvas.SetLeft(tile.Box,(i%columnCount)*w+4);Canvas.SetTop(tile.Box,i/columnCount*rowHeight);
   }
   Start();
  }
  Tile Create(int i){
   var panel=Add(canvas,new StackPanel{Tag=i});
   var frame=Add(panel,new Grid{Height=223,Background=ColorOf("#E9EBF5"),Cursor=Cursors.Hand,ClipToBounds=true});
   var pic=Add(frame,new Image{Stretch=Stretch.Uniform});
   var hint=Txt(frame,"读取中…",12,muted);hint.HorizontalAlignment=HorizontalAlignment.Center;
   var page=Txt(panel,$"第 {i+1} 页",12,muted,false,new Thickness(0,5,0,0));page.HorizontalAlignment=HorizontalAlignment.Center;
   var tile=new Tile(i,panel,pic,hint);
   frame.MouseLeftButtonUp+=(_,e)=>{
    if(ct.IsCancellationRequested)return;
    if(pic.Source!=null)owner.ZoomPage(pic.Source,page.Text);
    else if(hint.Text!="读取中…"){
     retryAfter=default;tile.Started=false;hint.Text="读取中…";frame.ToolTip=null;Start();
    }
   };
   return tile;
  }
  void Start(){
   if(!diskBusy)_=Load(false);
   if(archive==null&&!webBusy)_=Load(true);
  }
  // A slow uncached page must not hold up local hits. Each worker asks for
  // the next visible page on completion instead of enqueuing a whole book.
  async Task Load(bool web){
   owner.engine.QuickRequest.Value=true;
   owner.engine.ForegroundPreview.Value=true;
   if(web)webBusy=true;else diskBusy=true;
   try{
    while(!ct.IsCancellationRequested){
     if(web&&settleAt>Environment.TickCount64){
      await Task.Delay((int)Math.Clamp(settleAt-Environment.TickCount64,1,85),ct);
      continue;
     }
     var tile=tiles.Values.Where(t=>!t.Started)
      .OrderBy(t=>t.Index>=first&&t.Index<last?0:(t.Index>=last)==(direction>0)?1:2)
      .ThenBy(t=>t.Index<first?-t.Index:t.Index)
      .FirstOrDefault(t=>web==(archive==null&&!Engine.Cached(owner.home,paths[t.Index])));
     if(tile==null)break;
     tile.Started=true;
     int i=tile.Index;BitmapSource img=null;
     string error=null;
     try{
      if(archive!=null){
       img=await Task.Run(()=>archive.Read(i),ct);
       if(!ct.IsCancellationRequested&&i==0)cover.Source=img;
      }else{
       if(web){fetching=i;request=CancellationTokenSource.CreateLinkedTokenSource(ct);}
       bool offline=owner.DetailOffline||owner.db.Until>DateTimeOffset.UtcNow||retryAfter>DateTimeOffset.UtcNow;
       img=await owner.engine.Picture(owner.home,paths[i],720,web?request.Token:ct,offline);
       if(img==null)error=offline?"任务或站点等待结束后可重试":"此页暂无预览";
      }
     }catch(OperationCanceledException)when(ct.IsCancellationRequested||request?.IsCancellationRequested==true){continue;}
      catch(Exception ex){
       error=ex.Message;
       if(ex is Halt)retryAfter=DateTimeOffset.UtcNow.AddSeconds(30);
      }
      finally{if(web){request.Dispose();request=null;fetching=-1;}}
     if(ct.IsCancellationRequested||!tiles.TryGetValue(i,out var current)||current!=tile)continue;
     tile.Picture.Source=img;
     tile.Hint.Text=img==null?"点击重试":"";
     ((Grid)tile.Picture.Parent).ToolTip=error;
    }
   }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
   finally{
    owner.engine.ForegroundPreview.Value=false;
    owner.engine.QuickRequest.Value=false;
    if(web)webBusy=false;
    else{diskBusy=false;if(ct.IsCancellationRequested)archive?.Dispose();}
   }
  }
 }
}
