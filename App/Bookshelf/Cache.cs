#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 CancellationTokenSource cacheStop;
 Task front=Task.CompletedTask,reading=Task.CompletedTask;
 bool shutting,pending,cacheBusy;
 string signature="";
 int[] Scope()=>FavoriteOrder().Concat(db.Pick).Concat(db.Queue).Where(id=>!db.Retired.Contains(id)).Distinct().ToArray();
 void EngineNotice(string s){
  if(engine.QuickRequest.Value)return;
  if(cacheBusy&&!Busy&&reading.IsCompleted&&front.IsCompleted){
   if(s.Contains("限流")||s.Contains("重试"))cacheStatus.Text=s;
   return;
  }
  Note(s);
  if(Downloading&&NetworkScope.Purpose(Feature.None) is Feature.Package or Feature.Download or Feature.Pages)transferNotice=s;
 }
 void ToggleCache(){
  if(cacheStop!=null){
   db.AutoCache=false;if(offerBackground)StopOfferCovers();Save();cacheStop.Cancel();cacheToggle.IsEnabled=false;
  }else{
   db.AutoCache=true;Save();signature="";KickCache();if(view==ExploreView&&!LoadingTrail)Render();
  }
 }
 void KickCache(){
  if(shutting||testing)return;
  if(Settings.Offline||Disabled(Feature.Metadata)&&Disabled(Feature.Pictures)){
   cacheToggle.Content="缓存已停";cacheToggle.IsEnabled=false;
   cacheStatus.Text=Settings.Offline?"离线模式":"资料和封面已关闭";
   return;
  }
  cacheToggle.IsEnabled=true;
  var ids=Scope();
  var sig=(db.CacheSamples?"1":"0")+":"+(Settings.DisabledNetwork&(Feature.Pictures|Feature.Metadata))+":"+string.Join(",",ids);
  if(cacheStop!=null){if(signature!=sig)pending=true;return;}
  if(!db.AutoCache||ids.Length==0){
   cacheToggle.Content="继续缓存";cacheToggle.IsEnabled=ids.Length!=0;cacheStatus.Text=ids.Length==0?"暂无作品":"已暂停 · 进度已保留";return;
  }
  if(signature==sig)return;
  signature=sig;_=Warm(ids);
 }
 async Task Idle(CancellationToken ct){
  ct.ThrowIfCancellationRequested();
  while(ReceivingPackage||EditingFavorites||exploring!=null||offerBackground||!reading.IsCompleted||preview?.Busy==true||!front.IsCompleted||
        host?.ReadingBusy==true||rates.Remaining>TimeSpan.Zero){
   cacheStatus.Text=rates.Remaining>TimeSpan.Zero?"等待站点恢复":host?.ReadingBusy==true?"优先在线阅读":ReceivingPackage?"优先整包下载":"等待前台任务";
   await Task.Delay(350,ct);
  }
 }
 async Task Warm(int[] ids){
  using var use=NetworkScope.Enter(Feature.Cache);
  engine.Background.Value=true;cacheStop=new();var ct=cacheStop.Token;
  cacheToggle.Content="暂停缓存";cacheToggle.IsEnabled=true;
  var errors=new HashSet<int>();
  bool artwork=!Disabled(Feature.Pictures),metadata=!Disabled(Feature.Metadata);
  int dirty=0,completed=0;
  void Status(string phase,int n,int total){
   cacheMeter.Maximum=Math.Max(1,total);cacheMeter.Value=n;
   cacheStatus.Text=phase+"  "+n+" / "+total;
   cacheStatus.ToolTip="范围：收藏、已选清单和下载队列，共 "+ids.Length+" 本，按编号去重。";
  }
  async Task Try(int id,Func<Task> action){
   await Idle(ct);cacheBusy=true;
   try{await action();}
   catch(Exception ex)when(ex is not OperationCanceledException and not Halt and not IOException and not UnauthorizedAccessException){
    errors.Add(id);cacheStatus.ToolTip="#"+id+" "+ex.Message;
   }finally{cacheBusy=false;}
  }
  bool Ready(Manga m)=>(!metadata||!string.IsNullOrEmpty(m.Title+m.JP)&&m.Thumbs.Length>0)&&
   (!artwork||(m.Cover==""&&!metadata||Engine.Cached(home,m.Cover))&&(!db.CacheSamples||m.Thumbs.Take(3).All(x=>Engine.Cached(home,x))));
  try{
   await Task.Yield();
   var books=ids.Select(db.Item).ToArray();
   int total=books.Length;
   // Finish the newest shelf page before working through the rest of the library.
   var recent=books.Take(Math.Min(12,FavoriteOrder().Count())).Where(m=>!Ready(m)).ToArray();
   int index=0;
   foreach(var m in recent){
    Status("最近收藏",index++,recent.Length);
    await Try(m.Id,async()=>{
     if(artwork&&m.Cover!=""&&!Engine.Cached(home,m.Cover))await CacheCover(m,ct);
     await Idle(ct);
     if(metadata&&m.Thumbs.Length==0){await engine.Detail(db,m.Id,ct);dirty++;RefreshCard(m);}
     if(artwork&&db.CacheSamples)foreach(var path in m.Thumbs.Take(3)){
      await Idle(ct);
      if(!Engine.Cached(home,path))await engine.Picture(home,path,720,ct,false);
     }
    });
   }
   if(dirty>0){Save();dirty=0;}
   var missing=books.Where(m=>artwork&&(metadata||m.Cover!="")&&!Engine.Cached(home,m.Cover)).ToArray();
   Status("封面",total-missing.Length,total);
   int n=total-missing.Length;
   foreach(var m in missing){
    await Try(m.Id,async()=>{
     if(m.Cover==""){await engine.Detail(db,m.Id,ct);dirty++;RefreshCard(m);}
     if(!Engine.Cached(home,m.Cover))await CacheCover(m,ct);
     if(Engine.Cached(home,m.Cover))n++;
    });
    Status("封面",n,total);
    if(dirty>=10){Save();dirty=0;}
   }
   if(metadata&&books.Any(m=>m.TagIds.Any(id=>!db.Labels.ContainsKey(id)))){
    await Try(0,()=>engine.Tags(db,ids,(a,b)=>Status("标签批次",a,b),ct,Idle));Save();
   }
   var gaps=books.Where(m=>metadata&&m.Thumbs.Length==0).ToArray();
   n=total-gaps.Length;Status("详情",n,total);
   foreach(var m in gaps){
    await Try(m.Id,async()=>{
     if(metadata&&m.Thumbs.Length==0){await engine.Detail(db,m.Id,ct);dirty++;RefreshCard(m);}
     if(m.Thumbs.Length>0)n++;
    });
    Status("详情",n,total);if(dirty>=10){Save();dirty=0;}
   }
   Save();dirty=0;
   if(artwork&&db.CacheSamples){
    var samples=books.SelectMany(m=>m.Thumbs.Take(3).Select(path=>(m.Id,path))).Where(x=>x.path!="").Distinct().ToArray();
    n=samples.Count(x=>Engine.Cached(home,x.path));Status("预览",n,samples.Length);
    foreach(var (id,path) in samples.Where(x=>!Engine.Cached(home,x.path))){
     if(!db.CacheSamples)break;
     await Try(id,async()=>{await engine.Picture(home,path,720,ct,false);n++;});
     Status("预览",n,samples.Length);
    }
   }
   completed=books.Count(Ready);Status(completed==total?"已缓存":"已完成",completed,total);
   if(completed<total)cacheStatus.Text+="\n"+(total-completed)+" 本待重试";
  }catch(OperationCanceledException){cacheStatus.Text="已暂停 · 进度已保留";}
   catch(Exception ex){cacheStatus.Text="缓存中断 · 可重试";cacheStatus.ToolTip=ex.Message;}
   finally{
    engine.Background.Value=false;cacheStop.Dispose();cacheStop=null;cacheBusy=false;
    if(!shutting){
     cacheToggle.Content=!db.AutoCache?"继续缓存":completed==ids.Length?"检查缺失":"重试缺失";
     cacheToggle.IsEnabled=true;Save();
     if(pending||signature==""||Settings.Offline){pending=false;KickCache();}
    }
   }
 }
}
