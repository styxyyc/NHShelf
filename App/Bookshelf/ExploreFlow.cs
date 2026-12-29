#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 const int ExploreView=8;
 Discovery Picks=>db.Explore;
 DateOnly Today=>DateOnly.FromDateTime(DateTime.Now);
 bool reviewPrevious;
 // A new day or seed can invalidate a queue before its replacement is ready.
 // Keep the most recent actual batch accessible even if generation then fails.
 Trail Prior=>Picks.Current(Today)==null&&Picks.Trails.TryGetValue(Picks.Mode,out var expired)&&expired.List.Count!=0?
  expired:Picks.Previous.GetValueOrDefault(Picks.Mode);
 bool Reviewing=>reviewPrevious&&Prior!=null;
 Trail Journey=>Reviewing?Prior:Picks.Current(Today);
 void TogglePrevious(){
  if(!Reviewing&&Prior==null)return;
  StopExplore();StopOfferCovers();replaceTrail=false;exploreError="";
  reviewPrevious=!Reviewing;
  if(Reviewing&&Prior.Done){Prior.Position=0;db.SaveExplore(home);}
  Render();
 }
 CancellationTokenSource exploring;
 Trail preliminary;
 bool Filling=>exploring!=null&&preliminary!=null&&preliminary==Journey;
 bool LoadingTrail=>exploring!=null&&!Filling;
 bool replaceTrail;
 int fromReader;
 string exploreError="";
 static readonly string[] feedNames=["今日推荐","根据收藏","相似作品"];
 int RecentSource()=>fromReader>0&&!LocalBooks.Independent(fromReader)?fromReader:db.Visits.FirstOrDefault(v=>v.Page>0&&!LocalBooks.Independent(v.Id))?.Id??db.Visits.FirstOrDefault(v=>!LocalBooks.Independent(v.Id))?.Id??0;
 void ReadManifestInfo(JsonElement data){
  if(shutting||!int.TryParse(data.GetProperty("id").ToString(),out int id)||id<=0||db.Retired.Contains(id))return;
  if(!data.TryGetProperty("title",out var title)||title.ValueKind!=JsonValueKind.Object)return;
  if(db.Items.TryGetValue(id,out var known)&&known.Tags.Count>0&&known.Thumbs.Length>0)return;
  if(data.GetProperty("tags").GetArrayLength()>500||data.GetProperty("pages").GetArrayLength()>5000)return;
  var m=Manga.Read(data);
  if(m.Id!=id||m.Cover!=""&&!Regex.IsMatch(m.Cover,@"^galleries/\d+/[\w.-]+$"))return;
  if(m.Thumbs.Any(p=>p!=""&&!Regex.IsMatch(p,@"^galleries/\d+/\d+t\.[\w.]+$")))return;
  db.LearnLabels(data.GetProperty("tags"));
  if(known==null)db.Items[id]=m;
  else{
   if(known.Title=="")known.Title=m.Title;
   if(known.JP=="")known.JP=m.JP;
   if(known.Pretty=="")known.Pretty=m.Pretty;
   if(known.Cover=="")known.Cover=m.Cover;
   if(known.Thumbs.Length==0&&m.Thumbs.All(p=>p!=""))known.Thumbs=m.Thumbs;
   known.Tags=m.Tags;if(m.TagIds.Length>0)known.TagIds=m.TagIds;
   if(m.Pages>0)known.Pages=m.Pages;if(m.Likes>0)known.Likes=m.Likes;
  }
  visitTimer.Stop();visitTimer.Start();
 }
 void Similar(int id){
  if(id<1||LocalBooks.Independent(id))return;
  reviewPrevious=false;fromReader=id;Picks.Source=id;Picks.Mode=Feed.Similar;
  Go(ExploreView);
 }
 void SelectFeed(Feed feed){
  if(Picks.Mode==feed&&exploring!=null)return;
  reviewPrevious=false;
  StopExplore();
  if(feed==Feed.Similar&&(Picks.Source==0||Picks.Mode!=feed&&RecentSource()>0))Picks.Source=RecentSource();
  Picks.Mode=feed;db.SaveExplore(home);replaceTrail=false;exploreError="";Render();
 }
 void NewTrail(){
  if(LoadingTrail||Reviewing)return;
  StopExplore();replaceTrail=true;exploreError="";Render();
 }
 void StopExplore(){
  var old=exploring;exploring=null;preliminary=null;old?.Cancel();
 }
 bool ExploreKeys(KeyEventArgs e){
  if(view!=ExploreView||away||shade.Visibility==Visibility.Visible||
   Keyboard.Modifiers!=ModifierKeys.None||e.OriginalSource is TextBox or ComboBox or Slider||LoadingTrail)return false;
  if(e.Key is not (Key.Left or Key.Right))return false;
  if(!e.IsRepeat)MoveOffer(e.Key==Key.Left?-1:1);
  return e.Handled=true;
 }
 // Do not let a pending response replace another tab, book, or a restored snapshot.
 async Task GenerateTrail(TextBlock label,int round,CancellationTokenSource source,Trail resume=null,bool mobile=false){
  using var use=NetworkScope.Enter(Feature.Explore);
  var ct=source.Token;
  try{
   await Task.Yield();ct.ThrowIfCancellationRequested();
   var feed=Picks.Mode;
   var generator=new DiscoverySources(db,engine,home,files.Keys,DateTimeOffset.Now,round,
     t=>{if(label!=null&&!ct.IsCancellationRequested)label.Text=t+"…";});
   // Archive once, only when a distinct queue has actually produced results.
   // Filling a provisional queue or resuming it must never replace its predecessor.
   bool published=resume!=null;
   void Publish(Trail trail){
    if(!published&&trail.List.Count>0){Picks.Archive(feed);published=true;}
    Picks.Trails[feed]=trail;
   }
   var fresh=await generator.Build(ct,early=>{
    if(exploring!=source||shutting||!mobile&&view!=ExploreView||feed!=Picks.Mode)return;
    Publish(early);preliminary=early;
    Save();if(!mobile||ActivePreview)Render();
   },resume);
   ct.ThrowIfCancellationRequested();
   if(exploring!=source||shutting||!mobile&&view!=ExploreView||feed!=Picks.Mode)return;
   Publish(fresh);
   foreach(var id in Picks.Seen.Where(x=>Today.DayNumber-x.Value.DayNumber>=14).Select(x=>x.Key).ToArray())Picks.Seen.Remove(id);
   exploreError="";Save();
  }catch(OperationCanceledException)when(ct.IsCancellationRequested){}
   catch(Exception ex){if(!ct.IsCancellationRequested){exploreError=ex.Message;if(Picks.EditionLog.Count>0)try{db.SaveExplore(home);}catch(IOException){/* Keep the original error. */}}}
  finally{
   source.Dispose();
   if(exploring==source){
    exploring=null;preliminary=null;
    if(!shutting&&view==ExploreView&&(!mobile||ActivePreview)){Note("");Render();}
   }
  }
 }
 void BeginTrail(){
  exploring=new();var source=exploring;
  var group=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(24,70,24,60)};
  Box(body,group,24);
  var label=Txt(group,"正在整理推荐…",18,ink,true);
  label.TextAlignment=TextAlignment.Center;
  Add(group,new ProgressBar{Height=5,Width=288,IsIndeterminate=true,Margin=new Thickness(0,18,0,18),BorderThickness=new Thickness(0),Foreground=ColorOf(accent),Background=ColorOf(soft)});
  Txt(group,"榜单和标签按需缓存，之后可以接着看。",13,muted).TextAlignment=TextAlignment.Center;
  var cancel=Btn(group,"停止生成",()=>{StopExplore();exploreError=Journey==null?"已停止生成，现有进度已保留。":"";Render();});
  cancel.HorizontalAlignment=HorizontalAlignment.Center;cancel.Margin=new Thickness(0,20,0,0);
  int round=(Journey?.Round??-1)+1;
  front=GenerateTrail(label,round,source);
 }
 bool Removed(int id)=>id<=0||Picks.Collected.Contains(id)||db.Favorites.Contains(id)||db.Retired.Contains(id)||
    liveIds?.Contains(id)==true||Picks.Hidden(id)||!db.Items.ContainsKey(id)||files.ContainsKey(id)||db.Queue.Contains(id);
 bool Unavailable(Trail t,int index){
  int id=t.List[index].Id;
  if(index<=t.Furthest&&t.SavedHere.Contains(id))return Picks.Hidden(id)||!db.Items.ContainsKey(id);
  if(t==Prior)return Picks.Hidden(id)||db.Retired.Contains(id)||!db.Items.ContainsKey(id);
  return Removed(id);
 }
 bool SkipOffer(Trail t,int index){
  int id=t.List[index].Id;
  return Unavailable(t,index)||t!=Prior&&index>t.Furthest&&(Picks.OtherEditions.ContainsKey(id)||Picks.Recent(id,Today)||db.Pick.Contains(id)||db.Visits.Any(v=>v.Id==id&&v.Total>0&&v.Page>=v.Total));
 }
 int BackIndex(Trail t){
  int n=t.Position-1;while(n>=0&&Unavailable(t,n))n--;
  return n;
 }
 // Recheck persisted 4.4 queues and newly warmed thumbnails. Never take
 // away a card that has already been displayed, including a manual save.
 bool TrimEditions(Trail t){
  if(!Picks.FilterEditions||t==Prior||t.Furthest+1>=t.List.Count)return false;
  db.Editions.Refresh();
  var kept=new List<Manga>();
  int before=t.List.Count;
  for(int i=0;i<t.List.Count;i++){
   var offer=t.List[i];
   if(!db.Items.TryGetValue(offer.Id,out var book))continue;
   if(i>t.Furthest){
    if(SkipOffer(t,i))continue;
    if(db.Editions.Reject(book,t.Seed)||kept.Any(peer=>db.Editions.Repeat(book,peer))){
     if(i<t.Position)t.Position--;
     t.List.RemoveAt(i--);t.FilteredEditions++;
     continue;
    }
   }
   kept.Add(book);
  }
  return before!=t.List.Count;
 }
 void PrepareOffer(Trail t,bool moved=false){
  Picks.Observe(db);
  bool trimmed=TrimEditions(t);
  int old=t.Position;
  while(!t.Done&&SkipOffer(t,t.Position))t.Position++;
  bool dirty=trimmed||old!=t.Position;
  if(!t.Done&&t.Position>t.Furthest){
   t.Furthest=t.Position;Picks.Seen[t.Current]=Today;dirty=true;
  }else if(t==Prior&&!t.Done&&!Picks.Seen.ContainsKey(t.Current)){
   Picks.Seen[t.Current]=Today;dirty=true;
  }
  if(dirty||moved)db.SaveExplore(home);
 }
 void MoveOffer(int delta){
  var t=Journey;
  if(LoadingTrail)return;
  if(t==null){if(Picks.Mode==Feed.Daily)Render();return;}
  if(delta<0){
   int back=BackIndex(t);if(back<0)return;t.Position=back;
  }else{
   if(t.Done)return;
   t.Position++;
  }
  PrepareOffer(t,true);if(ActivePreview||host==null)Render();
 }
 void Adapt(Trail trail){
  // Only reorder the unseen tail. The user can go back without losing their place.
  if(trail==Prior)return;
  TrimEditions(trail);
  int start=trail.Furthest+1;
  if(start>=trail.List.Count)return;
  var tail=trail.List.Skip(start).Where(o=>!Removed(o.Id)&&!Picks.OtherEditions.ContainsKey(o.Id)&&!Picks.Recent(o.Id,Today)).Select(o=>new Proposal(db.Items[o.Id],o.Rank)).ToArray();
  var ranker=new DiscoveryRanker(db,Picks.Mode,trail.Seed,trail.List.Where(x=>db.Items.ContainsKey(x.Id)).Select(x=>db.Items[x.Id]),DateTimeOffset.Now,trail.Round);
  trail.List=[..trail.List.Take(start),..ranker.Rank(tail,tail.Length,trail.List.Take(start).Select(o=>o.Id),db.Editions)];
 }
 void ToggleEdition(int id,bool fromHistory=false){
  if(id<1||!fromHistory&&(LoadingTrail||Journey?.Current!=id))return;
  bool undo=Picks.OtherEditions.Remove(id,out var mark);
  if(undo){
   if(mark.AddedLike&&Picks.Votes.TryGetValue(id,out var vote)&&vote.Value==1&&vote.At==mark.At&&!db.Favorites.Contains(id))
    Picks.Votes.Remove(id);
  }else{
   if(fromHistory)return;
   Picks.KeepSeparate.Remove(id);
   var at=DateTimeOffset.Now;
   bool add=Picks.Votes.GetValueOrDefault(id)?.Value!=1;
   bool linked=!add&&Picks.FavoriteLikes.TryGetValue(id,out var first)&&Picks.Votes[id].At==first;
   Picks.OtherEditions[id]=new(linked?Picks.FavoriteLikes[id]:at,add||linked);
   if(add)Picks.Votes[id]=new(1,at);
  }
  if(Journey is {} t)Adapt(t);
  db.SaveExplore(home);
  if(!fromHistory&&(ActivePreview||host==null)){
   Render();
   Note(undo?"已撤销同作标记":"已标记其他版本已收藏，并勾选「多推这类」。仅记录在本机。");
  }
 }
 void Vote(int value){
  if(Journey is not {Done:false} t||LoadingTrail)return;
  int id=t.Current;
  Picks.FavoriteLikes.Remove(id);
  if(value>0&&Picks.Votes.GetValueOrDefault(id)?.Value==1)Picks.Votes.Remove(id);
  else Picks.Votes[id]=new(value,DateTimeOffset.Now);
  Adapt(t);
  if(value<0)t.Position++;
  PrepareOffer(t,true);if(ActivePreview||host==null)Render();
 }
 void UndoVote(int id){
  if(!Picks.Votes.Remove(id))return;
  Picks.FavoriteLikes.Remove(id);
  if(Journey is {} t)Adapt(t);
  db.SaveExplore(home);
 }
 void ShowExplore(){
  bool refresh=replaceTrail;replaceTrail=false;
  if(Picks.Mode==Feed.Similar&&Picks.Source==0)Picks.Source=RecentSource();
  var trail=Journey;
  var feed=Picks.Mode;
  if(!Reviewing&&trail is {Preliminary:true}&&(!trail.Done||trail.List.Count<Picks.Size)&&!refresh&&exploring==null&&!shutting&&!away&&exploreError==""&&db.Until<=DateTimeOffset.UtcNow){
   exploring=new();preliminary=trail;front=GenerateTrail(null,trail.Round,exploring,trail);
  }
  if(host!=null)NativeExploreHeader(feed,trail,refresh);
  else {
  if(Filling)Btn(tools,"停止补充",()=>{trail.Preliminary=false;StopExplore();db.SaveExplore(home);Note("");Render();}).ToolTip="保留当前推荐和浏览进度";
  if(!Reviewing&&trail!=null&&!trail.Done&&!refresh)Btn(tools,"换一批",NewTrail,false).ToolTip="保留已浏览记录，生成一组新作品";
  Btn(tools,"探索记录",()=>ExploreHistory());
  Btn(tools,"推荐设置",ExploreSettings);
  var line=Add(filters,new WrapPanel{Margin=new Thickness(0,0,0,12)});
  foreach(Feed mode in Enum.GetValues<Feed>()){
   var b=Btn(line,feedNames[(int)mode],()=>SelectFeed(mode),feed==mode);
   b.Padding=new Thickness(18,8,18,8);
  }
  if(feed==Feed.Similar&&!Reviewing)Btn(line,"更换起点",ChooseSource);
  var history=Btn(line,Reviewing?"返回当前队列":"上一队列",TogglePrevious,Reviewing,Prior!=null&&!refresh);
  history.Margin=new Thickness(12,0,0,0);
  history.ToolTip=Reviewing?"回到本轮原来的位置":Prior==null?"换一批后，可回看上一轮":"回看上一次生成的推荐，保留本轮位置";
  ToolTipService.SetShowOnDisabled(history,true);
  }
  if(!Reviewing&&feed==Feed.Similar&&Picks.Source<1){
   Empty("先选一本作为起点","从最近阅读中选择，也可以直接粘贴作品编号或链接。","选择作品",ChooseSource);return;
  }
  if(!Reviewing&&feed==Feed.Favorites&&db.Favorites.Count==0){
   Empty("先打开我的收藏","根据收藏里的标签、作者和原作寻找新作品。也可以先看看今日推荐。","我的收藏",()=>Go(1));return;
  }
  string blurb=feed switch{
   Feed.Daily=>Today.ToString("M 月 d 日")+"    ·    结合你的偏好，探索今天和本周的热门作品",
   Feed.Favorites=>$"从 {db.Favorites.Count:N0} 本收藏中提取偏好，寻找你还没收藏过的作品",
   _=>"相似推荐    ·    #"+Picks.Source+"   "+db.Item(Picks.Source).Name()
  };
  if(Reviewing)blurb=$"正在回看上一队列    ·    {trail.Date:M 月 d 日}    ·    第 {trail.Round+1} 轮"+(trail.Seed>0?$"    ·    起点 #{trail.Seed}":"");
  var caption=Txt(filters,blurb,13,Reviewing?Highlight:muted,Reviewing,new Thickness(1,0,0,16));
  caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.ToolTip=blurb;
  if(exploreError!=""){
   if(trail==null){Empty("尚未生成推荐",exploreError, "重新尝试",NewTrail);return;}
   Txt(body,exploreError,13,"#AF3444",false,new Thickness(0,0,0,10));
  }
  if(trail==null||refresh){
   if(away)return;
   BeginTrail();return;
  }
  if(away)return;
  PrepareOffer(trail);
  if(trail.Done){
   if(Filling&&trail.List.Count<Picks.Size){
    var wait=new StackPanel{Margin=new Thickness(24,60,24,60),HorizontalAlignment=HorizontalAlignment.Center};
    Box(body,wait,20);
    Txt(wait,"正在补充下一本…",18,ink,true).TextAlignment=TextAlignment.Center;
    Add(wait,new ProgressBar{IsIndeterminate=true,Height=4,Width=245,Margin=new Thickness(0,15,0,15),Foreground=ColorOf(accent)});
    var actions=Row(wait);actions.HorizontalAlignment=HorizontalAlignment.Center;
    Btn(actions,"回看上一本",()=>MoveOffer(-1),false,BackIndex(trail)>=0);
    Btn(actions,"换一批",NewTrail);
   }else FinishTrail(trail);
   return;
  }
  if(host==null)DrawOffer(trail);else DrawDiscovery(trail);
 }
}
