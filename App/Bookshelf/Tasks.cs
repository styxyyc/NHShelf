#nullable disable
namespace NativeShelf.Bookshelf;

using Microsoft.Win32;
internal partial class Shelf{
 void Open(string s)=>Process.Start(new ProcessStartInfo(s){UseShellExecute=true});
 void OpenDir(){Directory.CreateDirectory(db.Folder);Open(db.Folder);}
 List<int> liveIds;
 TextBlock syncInfo;
 int updates;bool syncComplete,quickStop;
 IEnumerable<int> FavoriteOrder(){
  IEnumerable<int> prefix=liveIds??db.CursorState?.Ids;
  if(AwaitingAccount)return prefix??[];
  return prefix==null?db.Favorites:prefix.Union(db.Favorites);
 }
 bool IsSaved(int id)=>(!AwaitingAccount&&db.Favorites.Contains(id))||liveIds?.Contains(id)==true||db.CursorState?.Ids.Contains(id)==true||observedFavorites.Contains(id);
 void ResumeFavorites(){
  if(Syncing)return;
  if(key==""||keyUnreadable){SyncPrompt(true);return;}
  if(db.CursorState?.Live==true && Disabled(Feature.LiveFavorites)){OfflineTask(Feature.LiveFavorites);return;}
  StartFavorites(key,true,live:db.CursorState?.Live==true);
 }
 internal bool Disabled(Feature feature)=>(Settings.DisabledNetwork&feature)!=0;
 bool OfflineTask(Feature feature=Feature.Sync){
  if(!Settings.Offline&&!Disabled(feature))return false;
  string hint=Settings.Offline?"离线模式只使用已有缓存和本地文件。请在设置中恢复联网。":$"已关闭「{NetworkScope.Label(feature)}」，可在设置的联网控制中开启。";
  Note(hint);host?.Notice(hint);return true;
 }
 void Sync()=>SyncPrompt(false);
 void SyncPrompt(bool resume){
  if(OfflineTask())return;
  if(Syncing){Note("正在同步收藏");return;}
  if(demonstration){StartFavorites(key,resume);return;}
  Pane(resume?"恢复同步":"同步我的收藏");
  Txt(drawer,resume?"从上次完成的页继续，沿用原同步方式和进度。":"从最新收藏开始，连续 5 页编号和顺序未变时停止。首次同步会读取全部收藏。",14,muted);
  Txt(drawer,"快速同步保留未核对的旧记录。要查找较早的变动、清理已取消的收藏，点「全部同步」。下载文件和队列会保留。",13,muted,false,new Thickness(0,8,0,0));
  Txt(drawer,"API Key",14,ink,true,new Thickness(0,18,0,0));
  var password=Add(drawer,new PasswordBox{Password=key,Padding=new Thickness(10),Margin=new Thickness(0,6,0,12)});
  Txt(drawer,keyUnreadable?"无法读取已保存的密钥。请重新输入有效的 API Key。":key!=""?"已自动填入本机保存的 API Key。替换后，验证成功才会更新。":"开始同步前会用 Windows 加密保存密钥，网络失败也能保留。",13,muted);
  var full=Add(drawer,new CheckBox{Content="全部同步并刷新已有作品的列表资料",Margin=new Thickness(0,16,0,8),IsChecked=resume?db.CursorState?.Incremental==false:false,IsEnabled=!resume});
  var error=Txt(drawer,"",13,"#AF3444");
  Btn(drawerActions,"查看官网密钥",KeySettings);
  Btn(drawerActions,"仅保存密钥",()=>{if(StoreInput(password,error,out _,true)){ClosePane();Render();Note("API Key 已加密保存，已验证可读取。");}});
  password.Focus();password.SelectAll();
  void StartSync(bool all){
   if(!StoreInput(password,error,out var candidate))return;
   StartFavorites(candidate,resume&&!all,full.IsChecked==true,all);
  }
  Btn(drawerActions,"全部同步",()=>StartSync(true)).ToolTip="从第一页重新核对到末页";
  Btn(drawerActions,resume?"继续同步":"开始同步",()=>StartSync(false),true);
 }
 void StartFavorites(string candidate,bool resume,bool full=false,bool allPages=false,bool live=false){
  if(Syncing||shutting||OfflineTask())return;
  if(candidate!=key&&EditingFavorites){Note("收藏正在确认，请稍后切换账号。");return;}
  automaticFavorites=live;
  if(live)lastFavoriteAttempt=DateTimeOffset.UtcNow;
  checkMessage="";
  replacingAccount=candidate!=key;
  if(resume)engine.ResumeDelay();
  syncComplete=quickStop=false;
  _=Run(Work.Sync,async stop=>{
   while(true){
    while(editsDrained!=null)await editsDrained.Task.WaitAsync(stop);
    stop.ThrowIfCancellationRequested();
    using var pass=CancellationTokenSource.CreateLinkedTokenSource(stop);
    syncPass=pass;
    try{return await ReadPages(pass.Token);}
    catch(OperationCanceledException)when(pass.IsCancellationRequested&&!stop.IsCancellationRequested){
     resume=false;
     Note("收藏有变动，正在从最新一页继续核对。");
    }finally{syncPass=null;}
   }
  });
  async Task<string> ReadPages(CancellationToken ct){
  var prior=resume&&candidate==key?db.CursorState:null;
  bool incremental=prior?.Incremental??(!full&&db.Favorites.Count>0&&(key==""||candidate==key));
  bool scanAll=allPages||!incremental||db.NeedFullFavorites||prior?.AllPages==true;
  var known=db.Favorites.ToHashSet();
  var match=scanAll?null:new FavoriteMatch(db.Favorites,prior);
  int checkedPages=0;
  int skipped=0;int? expected=prior?.Expected;int? pageCount=prior is {Pages:>0}?prior.Pages:null;
  bool duplicate=false;
  int first=prior?.Next??1;
  var ids=prior==null?new List<int>():new List<int>(prior.Ids);
  var seen=ids.ToHashSet();
  if(candidate!=key)db.NeedFullFavorites=true;
  if(prior==null)db.CursorState=new(1,0,[],incremental,null,scanAll);
  db.WebChanged=false;
  if(!live){db.LastSync=DateTime.Now.ToString("MM-dd HH:mm:ss")+"   上次同步未完成，可恢复同步。";Save();}
   liveIds=ids;updates=0;syncComplete=quickStop=false;
   if(!away&&view==1)syncInfo.Text=(demonstration?"示例账号":key==candidate?"密钥已加密保存":"正在验证替换密钥")+"   ·   正在读取第 "+first+" 页…";string saved="";bool verified=false;
   await engine.Favorites(candidate,async items=>{
    ct.ThrowIfCancellationRequested();
    if(!verified&&!live){saved=RememberKey(candidate);if(key!=candidate)throw new Halt(saved);verified=true;replacingAccount=false;}
    int start=ids.Count;
    foreach(var j in items){
     ct.ThrowIfCancellationRequested();
     int id=j.GetProperty("id").GetInt32();
     if(id<=0)throw new Halt("无效的收藏编号");
     if(syncEdits.TryGetValue(id,out var addedHere)&&!addedHere){db.CursorState=null;throw new Halt("官网列表仍含已取消的作品，已保留你的操作，请稍后重新同步。");}
     if(!seen.Add(id)){duplicate=true;continue;}
     ids.Add(id);db.Explore.Collected.Add(id);
     if(live)ReadFavoriteMetadata(j);
     else if(incremental&&known.Contains(id)&&db.Items.TryGetValue(id,out var old)&&(old.Title!=""||old.JP!=""))skipped++;
     else db.Read(j);
     updates++;
     if(live)continue;
     if(!away&&view==1){
      if(ids.Count<=page*12||!known.Contains(id)||sort!=0||filter!=0||localLang!=0||query.Length>0)Results(true);
      else if(cards.ContainsKey(id))RefreshCard(db.Item(id));
      syncInfo.Text=$"已核对 {ids.Count} / {(expected?.ToString()??"…")} 本    ·    当前 #{id}    ·    已复用 {skipped} 本";
      await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
     }else if(cards.ContainsKey(id))RefreshCard(db.Item(id));
    }
    ct.ThrowIfCancellationRequested();
    if(duplicate){db.CursorState=null;throw new Halt("收藏编号重复，已保留原列表和缓存，请重新同步。");}
    match?.Observe(ids,start);
   },ct,first,(p,total)=>{
    checkedPages=p;
    if(p<total&&expected.HasValue&&expected.Value<=ids.Count){
     db.CursorState=null;throw new Halt("收藏分页和总数不符，已保留原列表和缓存。");
    }
    quickStop=p<total&&match?.Pages>=FavoriteMatch.Required;
    if(live && p<total){
     // If count and order still agree, one GET is sufficient. A changed
     // suffix can only be discarded after a fully validated pass.
     bool same=p==1&&!scanAll&&match?.Pages==1&&(expected==db.Favorites.Count||expected==null&&ids.Count>0&&total==(db.Favorites.Count+ids.Count-1)/ids.Count);
     int growth=(expected??db.Favorites.Count)-db.Favorites.Count;
     bool addedOnly=p==1&&!scanAll&&growth>0&&ids.Count-growth>=Math.Min(8,db.Favorites.Count)&&
       ids.Take(growth).All(i=>!known.Contains(i))&&ids.Skip(growth).SequenceEqual(db.Favorites.Take(ids.Count-growth));
     quickStop=same||addedOnly;
    }
    if(p<total&&!quickStop){
     db.CursorState=candidate==key?new(p+1,total,ids.ToList(),incremental,expected,scanAll,match?.Pages??0,match?.NextIndex??-1,live):new(1,0,[],false,null,true);
     if(live)SaveChanges();else Save();
    }
    if(live && !away&&view==1){
     Nav();
     Results(true);
     syncInfo.Text=$"官网收藏 · 已读取 {ids.Count} 本 · 第 {p}/{Math.Max(1,total)} 页";
    }
    else if(!away&&view==1){
     Nav();
     syncInfo.Text=$"已核对 {ids.Count} 本   ·   已复用 {skipped} 本"+(scanAll?"   ·   全部同步":$"   ·   连续未变 {match.Pages}/5")+(p<total&&!quickStop?$"   ·   正在读取第 {p+1} 页":"");
     heading.Text=$"最近收藏  ·  第 {p} / {Math.Max(total,1)} 页";
    }
   },(p,pages,count)=>{
    ct.ThrowIfCancellationRequested();
    if((pageCount.HasValue&&pageCount!=pages)||(expected.HasValue&&count.HasValue&&expected!=count)){
     db.CursorState=null;throw new Halt("同步期间收藏发生变化，未清理缓存，请重新同步。");
    }
    pageCount=pages;expected??=count;
   },()=>quickStop,live?ReadOfficial:null);
   ct.ThrowIfCancellationRequested();
   while(editsDrained!=null)await editsDrained.Task.WaitAsync(ct);
   ct.ThrowIfCancellationRequested();
   if(!quickStop&&syncEdits.Any(edit=>edit.Value&&!seen.Contains(edit.Key))){
    db.CursorState=null;db.WebChanged=true;db.NeedFullFavorites=true;
    throw new Halt("官网列表尚未包含新收藏，已保留你的操作，请稍后重新同步。");
   }
   if(duplicate||!quickStop&&expected.HasValue&&expected.Value!=ids.Count){
    db.CursorState=null;throw new Halt("收藏编号重复或总数不符，已保留原列表和缓存，请重新同步。");
   }
   if(live&&ids.Count==0&&known.Count>0&&expected!=0){
    db.CursorState=null;throw new Halt("官网没有返回可确认的总数，已保留原收藏。");
   }
   var fresh=ids.Except(known).ToHashSet();int added=fresh.Count;
   if(!live||added>0)db.Fresh=fresh;
   if(!live)db.MapTags(incremental?ids.Except(known):ids);
   bool moved=!db.Favorites.Where(seen.Contains).SequenceEqual(ids.Where(known.Contains));
   if(quickStop){
    // The unseen suffix is not evidence of removal. Only a verified full
    // traversal may retire records or delete files.
    db.Favorites=ids.Concat(db.Favorites.Where(id=>!seen.Contains(id))).ToList();
    db.Retired.ExceptWith(seen);
    db.CursorState=null;syncComplete=true;
    if(live)return $"官网收藏 · {db.Favorites.Count:N0} 本"+(added>0?$" · 新增 {added} 本":"");
    return $"快速同步 · 已核对 {checkedPages} 页 · 新增 {added} · 连续 5 页未变，保留未核对的旧收藏"+(moved?" · 排序已更新":"")+saved;
   }
   db.PendingNewAccount=false;db.NeedFullFavorites=false;
   int removed=live?InstallOfficialOrder(ids,known):Reconcile(ids,known);syncComplete=true;
   if(live)return $"官网收藏 · {ids.Count:N0} 本"+(added>0&&known.Count>0?$" · 新增 {added} 本":"")+(removed>0?$" · 已取消 {removed} 本":"");
   return $"收藏 {ids.Count} 本 · 新增 {added} · 复用 {skipped} · 已取消 {removed}"+(moved?" · 排序已更新":added+removed==0?" · 列表未变化":"")+(db.PendingImages.Count>0?" · 部分缓存待清理":"")+saved;
  }
 }
 Feature searchPurpose;
 void Online(int n,bool fresh,bool latest=false){
  if(Running(Work.Search))return;
  string text=fresh?query.Trim():last,order=fresh?new[]{"date","popular","popular-week","popular-month"}[sort]:lastOrder;
  if(latest||(!fresh&&last=="最新上架")){text="";latest=true;query="";lang=sort=0;}
  var id=fresh?Engine.Parse(text).ToArray():[];
  if(fresh&&id.Length==0&&lang>0)text=(text+" language:"+new[]{"","chinese","japanese","english"}[lang]).Trim();
  if(!latest&&text==""){Note("请输入关键词、编号或选择语言");return;}
  if(id.Length>1){PreviewImport(id);return;}
  Feature purpose=latest?Feature.Browse:Feature.Search;
  if(OfflineTask(purpose))return;
  searchPurpose=purpose;
  _=Run(Work.Search,async ct=>{
   using var contact=NetworkScope.Enter(purpose);
   if(id.Length==1){
    await engine.Detail(db,id[0],ct);found=id;pages=hits=1;
   }else (found,pages,hits)=await engine.Search(db,text,order,n,ct);
   db.MapTags(found);last=latest?"最新上架":text;lastOrder=order;remote=n;if(fresh&&view==0)filter=0;return $"找到 {hits} 本";
  });
 }
 TextBlock taskText;ProgressBar taskBar;
 void QueuePage(){
  if(!QueueBusy&&db.PlanQueue())SaveChanges();
  Btn(tools,"命名与排序",NamingPane,false,!QueueBusy);
  if(!QueueBusy){
   Btn(tools,"开始下载",Start,true,db.Queue.Count>0);
   Btn(tools,"清空队列",()=>{if(MessageBox.Show("移除全部等待任务？保留已缓存的页面和本地文件。","下载队列",MessageBoxButton.YesNo)==MessageBoxResult.Yes){db.Queue.Clear();db.Errors.Clear();Save();Render();}},false,db.Queue.Count>0);
  }
  if(!QueueBusy&&db.Queue.Any(db.Errors.ContainsKey))Btn(tools,"重试失败",()=>{retryFailed=true;AskForPack(null);});
  Txt(filters,$"待处理 {db.Queue.Count} 本    ·    失败 {db.Queue.Count(db.Errors.ContainsKey)} 本    ·    优先官网 CBZ，整包不可用时逐页续传",13,muted,false,new Thickness(0,0,0,14));
  if(db.Queue.Count==0){Empty("队列为空","勾选作品后，在已选清单中确认加入队列。","查看已选",()=>Go(3));return;}
  int i=0;
  foreach(var id in db.Queue.ToArray()){
   var line=new DockPanel();Box(body,line);DragLine(line,id);
   if(id!=active&&QueueBusy)Right(line,Btn(null,"下一本",()=>Priority(id)));
   if(id!=active&&!QueueBusy){
    Right(line,Btn(null,"移除",()=>{db.Queue.Remove(id);db.Errors.Remove(id);Save();Render();}));
    Right(line,Btn(null,"置顶",()=>{db.MoveInQueue(id,0);Save();Render();},false,i>0));
   }
   var text=Add(line,new StackPanel{Margin=new Thickness(0,0,12,0)});var m=db.Item(id);
   var title=Txt(text,(++i)+".   "+(db.SmartNames?db.NameFor(id).Display:m.Name()),14,ink,true);title.Cursor=Cursors.Hand;title.MouseLeftButtonUp+=(s,e)=>ShowBook(m);
   if(active==id){
    taskText=Txt(text,progress,13,accent);taskBar=Add(text,new ProgressBar{Height=6,Foreground=ColorOf(accent),Margin=new Thickness(0,7,0,0)});Progress(progress);
   }else Txt(text,db.Errors.TryGetValue(id,out string err)?"失败 · "+err:$"#{id}   ·   等待下载",12,err==null?muted:"#AC2C44");
  }
 }
 string transferNotice="";
 void UpdateTransferStatus(){
  string text=active>0?"#"+active+"  ·  "+progress:db.Queue.Count>0?$"队列  {db.Queue.Count} 本   "+eta:"";
  queueStatus.Text=text;queueStatus.ToolTip=active>0?text+"  "+eta:text;
  host?.SetTransfer(active,progress);
  if(active==0&&activity.Text==transferNotice&&transferNotice!=""){
   activity.Text=transferNotice="";activity.ToolTip=null;
  }
 }
 void Progress(string s){
  progress=s;UpdateTransferStatus();
  if(view==4&&!away&&active>0&&Downloading&&(activity.Text is "" or "正在准备下载…"||activity.Text==transferNotice)){
   // Avoid repeating the same transfer in both halves of the footer. Leave
   // unrelated notices (e.g. a favorite confirmation) in place.
   transferNotice=queueStatus.IsVisible&&ReceivingPackage?
    (s.Contains("等待数据")||s.Contains("等待写盘")?"可打开「下载诊断」查看等待详情":"正在接收官网整包"):s;
   activity.Text=transferNotice;activity.ToolTip=s;
  }
  if(view!=4||taskText==null||taskBar==null)return;
  taskText.Text=s;taskText.ToolTip=s;
  var frac=Regex.Match(s,@"(\d+)\s*/\s*(\d+)$");
  var pct=Regex.Match(s,@"(\d+)%$");
  taskBar.IsIndeterminate=!frac.Success&&!pct.Success;
  if(frac.Success){taskBar.Maximum=int.Parse(frac.Groups[2].Value);taskBar.Value=int.Parse(frac.Groups[1].Value);}
  else if(pct.Success){taskBar.Maximum=100;taskBar.Value=int.Parse(pct.Groups[1].Value);}
 }
 void Start(){retryFailed=false;AskForPack(null);}
 void ManagementSettings(){
  AppSettings(body);
  var p=new StackPanel();Box(body,p,20);Txt(p,"文件保存",16,ink,true);Txt(p,db.Folder,13,muted,false,new Thickness(0,8,0,12));
  var row=Row(p);
  var folder=Btn(row,"更改目录",()=>{var d=new OpenFolderDialog{Title="保存 CBZ 的目录"};if(d.ShowDialog()==true&&!FolderInUse){Settings.DownloadFolder=db.Folder=d.FolderName;Scan();Save();Render();}});
  GuardManagement(folder,()=>!demonstration&&!FolderInUse,demonstration?"演示库使用独立目录":"请先暂停下载、补全或文件校验");
  Btn(row,"打开目录",OpenDir);
  p=new StackPanel();Box(body,p,20);
  Txt(p,"下载节奏",16,ink,true);
  Txt(p,"单任务下载。遇到 HTTP 429 默认等待 10 分钟。可手动结束本地等待，服务器指定的等待时间优先。",13,muted,false,new Thickness(0,7,0,15));
  row=Row(p);Txt(row,"请求间隔（秒）");var gap=Add(row,new TextBox{Width=68,Text=db.Gap.ToString()});
  Txt(row,"每本间隔（秒）",13,ink,false,new Thickness(20,0,0,0));var between=Add(row,new TextBox{Width=74,Text=db.Between.ToString()});
  var covers=Add(p,new CheckBox{Content="在书库显示封面，并按联网控制加载缺失资料",IsChecked=db.Covers,Margin=new Thickness(0,18,0,15)});
  var samples=Add(p,new CheckBox{Content="全库缓存时同时保存每本前 3 张内页缩略图",IsChecked=db.CacheSamples,Margin=new Thickness(0,0,0,14)});
  Btn(p,"保存设置",()=>{
   if(!int.TryParse(gap.Text,out int g)||g<4||g>300||!int.TryParse(between.Text,out int b)||b<15||b>3600){Note("请求间隔需为 4–300 秒，每本间隔需为 15–3600 秒");return;}
   engine.Gap=db.Gap=g;db.Between=b;db.Covers=covers.IsChecked==true;db.CacheSamples=samples.IsChecked==true;Save();KickCache();Note("设置已保存");
  },true).HorizontalAlignment=HorizontalAlignment.Left;
  p=new StackPanel();Box(body,p,20);Txt(p,"隐私与缓存",16,ink,true);
  if(demonstration){Txt(p,"演示环境使用本机示例数据，无法在这里连接或更换账号。",13,muted);return;}
  Txt(p,keyUnreadable?"本机密钥无法解密，请重新输入或清除。":key!=""?"API Key 已加密保存，当前 Windows 用户下次同步时会自动填入。":"尚未保存 API Key。可在此单独保存，无需联网。",13,muted,false,new Thickness(0,8,0,12));
  var secret=Add(p,new PasswordBox{Padding=new Thickness(9),IsEnabled=!Busy,ToolTip="粘贴新的 API Key"});
  var message=Txt(p,"",12);
  row=Row(p);var saveKey=Btn(row,"保存 API Key",()=>{if(StoreInput(secret,message,out _,true)){Render();Note("API Key 已加密保存，已验证可读取。");}},true);
  Btn(row,"打开数据目录",()=>Open(home));var clearKey=Btn(row,"清除已保存的 API Key",ForgetKey);
  const string locked="请等待收藏确认，或先暂停下载和同步，再更改账号";
  GuardManagement(secret,()=>!AccountInUse,locked);
  GuardManagement(saveKey,()=>!AccountInUse,locked);
  GuardManagement(clearKey,()=>!AccountInUse&&(key!=""||keyUnreadable),key!=""||keyUnreadable?locked:"本机未保存密钥");
 }
}
