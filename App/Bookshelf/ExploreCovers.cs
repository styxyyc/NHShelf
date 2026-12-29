#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 // Keep the transfer separate from the controls that display it. A new render
 // can adopt the same request when a chart finishes or the user presses Next.
 CancellationTokenSource offerStop;
 Task<BitmapSource> offerTransfer;
 string offerPath="";
 bool offerBackground;
 void StopOfferCovers(){
  var old=offerStop;offerStop=null;offerTransfer=null;offerPath="";offerBackground=false;
  old?.Cancel();
 }
 async Task<BitmapSource> OfferImage(string path,bool background,CancellationToken ct){
  ct.ThrowIfCancellationRequested();
  if(string.IsNullOrEmpty(path))return null;
  using var use=NetworkScope.Enter(Feature.Pictures,background?Urgency.Background:Urgency.Interactive);
  if(offerStop!=null&&offerPath==path){
   if(!background)offerBackground=false;
   return await offerTransfer;
  }
  // Local hits never have to wait for the thumbnail channel.
  bool offline=Settings.Offline||Disabled(Feature.Pictures)||db.Until>DateTimeOffset.UtcNow;
  if(offline||Engine.Cached(home,path))return await engine.Picture(home,path,360,ct,offline);
  StopOfferCovers();
  using var source=offerStop=new();
  try{
   offerPath=path;offerBackground=background;
   engine.Background.Value=background;
   offerTransfer=engine.Picture(home,path,360,source.Token,false);
   return await offerTransfer;
  }finally{
   if(offerStop==source){offerStop=null;offerTransfer=null;offerPath="";offerBackground=false;}
  }
 }
 async Task ExploreCovers(Trail trail,Image cover,TextBlock hint,CancellationToken ct,Action<EditionSkip> showComparison){
  engine.QuickRequest.Value=true;
  try{
   var m=db.Item(trail.Current);
   var bitmap=await OfferImage(m.Cover,false,ct);
   ct.ThrowIfCancellationRequested();
   cover.Source=bitmap;
   if(bitmap==null)hint.Text="封面暂不可用\n点击查看详情";else hint.Visibility=Visibility.Collapsed;
  }catch(OperationCanceledException){return;}
   catch(Exception ex){
    if(!ct.IsCancellationRequested){hint.Text="封面暂不可用\n点击查看详情";hint.ToolTip=ex.Message;}
    if(ex is Halt)return;
   }
  if(db.AutoCache&&!Disabled(Feature.Pictures)&&!ct.IsCancellationRequested)_=WarmOffers(trail,ct);
  if(ct.IsCancellationRequested||shutting||Reviewing||trail!=Journey||trail.Done||!Picks.FilterEditions)return;
  int id=trail.Current;
  try{
   var match=await db.Editions.Possible(home,db.Item(id),ct);
   if(match!=null&&!ct.IsCancellationRequested&&trail==Journey&&trail.Current==id&&!shutting)showComparison(match);
  }catch(OperationCanceledException){}
   catch(IOException){/* An unavailable optional comparison must never block reading. */}
 }
 async Task WarmOffers(Trail trail,CancellationToken ct){
  if(trail.Position<0||trail.Position>=trail.List.Count)return;
  var plan=RustCore.Available?RustCore.Ahead(trail.Position,trail.Position,trail.List.Count,explore:true):null;
  var indices=plan?.indices??
    Enumerable.Range(trail.Position+1,Math.Min(4,trail.List.Count-trail.Position-1)).ToArray();
  foreach(int i in indices){
   if(ct.IsCancellationRequested||shutting||ReceivingPackage||!db.AutoCache||!db.Covers||Settings.Offline||view!=ExploreView||
      db.Until>DateTimeOffset.UtcNow||trail!=Journey||shade.Visibility==Visibility.Visible||away)return;
   if(SkipOffer(trail,i))continue;
   var m=db.Item(trail.List[i].Id);
   if(string.IsNullOrEmpty(m.Cover))continue;
   try{
    await OfferImage(m.Cover,true,ct);
    ct.ThrowIfCancellationRequested();
    if(Picks.FilterEditions&&!Reviewing&&trail==Journey&&i>trail.Furthest){
     db.Editions.Images.Available(m.Cover);
     await db.Editions.Prepare(home,[m],trail.Seed,ct);
    }
   }catch(OperationCanceledException){return;}
    catch(Halt){return;}
    catch(Exception){/* Leave a single failed cover for a foreground retry. */}
  }
  if(plan?.more!=true||Reviewing||trail.Preliminary||trail!=Journey||ct.IsCancellationRequested||
     !db.AutoCache||Settings.Offline||Disabled(Feature.Cache)||Disabled(Feature.Explore)||away||shutting||ReceivingPackage)return;
  int round=trail.Round+1;
  if(round%3!=0&&trail.Pool-trail.List.Count>=Picks.Size*3)return;
  try{
   using var use=NetworkScope.Enter(Feature.Explore,Urgency.Background);
   engine.QuickRequest.Value=false;
   var sources=new DiscoverySources(db,engine,home,files.Keys,DateTimeOffset.Now,round,_=>{});
   await sources.WarmChart(ct);
  }catch(Exception){/* The next explicit batch can retry a missing chart. */}
 }
}
