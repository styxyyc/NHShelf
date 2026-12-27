#nullable disable
namespace NativeShelf.Bookshelf;

using Microsoft.Win32;
internal partial class Shelf:UserControl{
 const string accent="#D72C53",muted="#71798D",ink="#20232E",soft="#FDECF1";
 Library db;Engine engine;
 string home;HttpClient http;
 Dictionary<int,string> files=new();
 string[] titles=["高级搜索","我的收藏","下载历史","已选清单","下载队列","本地书架","设置","浏览历史","探索队列"];
 string[] icons=["\uE721","\uEB51","\uE81C","\uE73A","\uE896","\uE8F1","\uE713","\uE81C","\uE1D2"];
 int view,page=1,sort,filter,lang,localLang;
 int[] found=[];int hits,pages,remote=1;string query="",last="",lastOrder="date";
 string[] queries=new string[9];int[] positions=new int[9],savedSort=new int[9],savedFilter=new int[9],savedLang=new int[9];
 List<int> visible=[],matched=[];string key="";
 CancellationTokenSource paint=new(),detail=new();
 Dictionary<int,Button> choices=new();
 Button review;TextBlock count;int active;string progress="";
 bool testing;
 static Brush ColorOf(string s)=>(Brush)new BrushConverter().ConvertFromString(Palette(s));
 static T Add<T>(Panel p,T c) where T:UIElement{p.Children.Add(c);return c;}
 static StackPanel Row(Panel p=null){
  var panel=new StackPanel{Orientation=Orientation.Horizontal};if(p!=null)Add(p,panel);return panel;
 }
 static TextBlock Txt(Panel p,string s,double size=13,string color=ink,bool bold=false,Thickness m=default){
  var t=new TextBlock{Text=s,FontSize=size,Foreground=ColorOf(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,Margin=m,VerticalAlignment=VerticalAlignment.Center};
  if(p!=null)Add(p,t);return t;
 }
 Button Btn(Panel p,string name,Action action,bool primary=false,bool enabled=true){
  var b=new Button{Content=name,Margin=new Thickness(0,0,7,0),IsEnabled=enabled,HorizontalContentAlignment=HorizontalAlignment.Center};
  if(primary){b.Background=b.BorderBrush=ColorOf(accent);b.Foreground=Brushes.White;}
  b.Click+=(o,e)=>{try{action();}catch(Exception err){Note(err.Message);}};
  if(p!=null)Add(p,b);return b;
 }
 static Border Box(Panel p,UIElement child,int pad=14){
  return Add(p,new Border{Background=ColorOf(dark?"#20232F":"#FFFFFF"),CornerRadius=new CornerRadius(11),Child=child,Padding=new Thickness(pad),Margin=new Thickness(0,0,0,10),BorderBrush=ColorOf("#E3E6F0"),BorderThickness=new Thickness(1)});
 }
 static void Right(Panel p,UIElement c){DockPanel.SetDock(c,Dock.Right);Add(p,c);}
 void Note(string s){if(s!=""&&log.LastOrDefault()!=s){log.Enqueue(DateTime.Now.ToString("HH:mm:ss")+"  "+s);if(log.Count>80)log.Dequeue();}activity.Text=s;activity.ToolTip=s;}
 readonly HashSet<int> dirtyBooks=[];
 void Save(){if(shutting)return;db.Save(home);dirtyBooks.Clear();}
 void SaveChanges(){if(shutting)return;db.SaveChanges(home,dirtyBooks);dirtyBooks.Clear();}
 internal Shelf(string root,HttpMessageHandler handler=null, bool demo=false, bool isolated=false, Func<DateTimeOffset> clock=null){
  rates=new(clock);
  InitializeComponent();testing=handler!=null||isolated;demonstration=demo;
  // Reserve status text for the active operation, even with simultaneous cache
  // progress and a visible server-wait button in the smaller split layouts.
  taskStatus.SizeChanged+=(_,args)=>{
   double w=args.NewSize.Width;
   queueStatus.MaxWidth=Math.Clamp(Math.Floor((w-365)*.56),140,218);
   cacheStatus.MaxWidth=Math.Clamp(Math.Floor((w-365)*.44),90,175);
  };
  home=root;bool hadCatalog=File.Exists(Catalog.PathFor(home));db=Library.Load(home);
  if(!demo&&hadCatalog&&(db.WithoutNativeState||db.WithoutTracking))db.WriteSnapshot(home,"before-5.1");
  else if(!demo&&hadCatalog&&db.WithoutNetworkPreferences)db.WriteSnapshot(home,"before-5.1.1");
  else if(!demo&&hadCatalog&&db.WithoutChoices)db.WriteSnapshot(home,"before-5.2");
  if(testing){db.Folder=home;db.AutoResume=false;}
  db.ReaderState??=new();
  if(db.Tray)db.ReaderState.CloseToTray??=true;
  if(demo){
   key="preview-only";db.Between=0;db.AutoCache=false;db.ReaderState.Options.Offline=false;
   demoSource=handler as ReviewSource;
   if(demoSource!=null&&db.ReaderState.DemoFavorites is {} ids)demoSource.Favorites=[..ids];
  }
  else RestoreKey();
  db.ConvertWorkspace(testing?null:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ShelfDesktop","marks.json"),hadCatalog&&!demo);
  SyncOptions();ApplyTheme();
  http=new(new LibraryHandler(this,handler)){Timeout=TimeSpan.FromSeconds(50),MaxResponseContentBufferSize=100*1024*1024};
  engine=new(http,EngineNotice,()=>db.Until,v=>{db.Until=v;db.RetryUntil=engine.ServerUntil;SharePause();Save();}){Gap=testing?0:db.Gap,Metadata=j=>db.Read(j)};
  engine.ServerUntil=db.RetryUntil??default;SharePause();
  engine.Waiting=show=>{
   retryNow.Visibility=show?Visibility.Visible:Visibility.Collapsed;
   retryNow.IsEnabled=engine.ServerUntil<=DateTimeOffset.UtcNow;
   retryNow.Content=retryNow.IsEnabled?"结束等待":"等待服务器";retryNow.ToolTip=db.RetryUntil==null?"旧版只记录了等待截止时间，无法区分等待来源。":retryNow.IsEnabled?"只结束本地等待，继续暂停计时中的任务":"服务器指定的等待时间尚未结束";
  };
  retryNow.Click+=(s,e)=>{if(engine.ResumeDelay()){retryNow.Visibility=Visibility.Collapsed;Note("已结束本地等待，正在恢复…");}};
  previewTop.Click+=(_,_)=>drawerScroll.ScrollToTop();
  dismiss.Click+=(s,e)=>ClosePane();shade.MouseDown+=(s,e)=>{if(e.OriginalSource==shade)ClosePane();};
  scroll.SizeChanged+=(_,_)=>FitExploreCover();
  cacheToggle.Click+=(_,_)=>ToggleCache();
  visitTimer.Tick+=(_,_)=>{visitTimer.Stop();SaveChanges();};
  Scan();view=db.LastView is >=1 and <=8?db.LastView:1;page=Math.Max(1,db.LastPage);
 }
 void Scan(){
  files.Clear();
  var attached=db.ReaderState.Opened;
  var managed=attached.Values.Select(x=>x.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
  try{
   if(Directory.Exists(db.Folder))foreach(var f in Directory.EnumerateFiles(db.Folder,"*.cbz")){
    if(managed.Contains(f)||!QueueFiles.Identify(f,out int id,out string name))continue;
    try{
     if(new FileInfo(f).Length<=22)continue;
     files[id]=f;var m=db.Item(id);if(m.Title==""&&m.JP==""&&m.Pretty==""){m.Title=name;dirtyBooks.Add(id);}
    }catch(Exception e)when(e is IOException or UnauthorizedAccessException){ /* The file moved while scanning. */ }
   }
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Note("部分本地文件暂时无法访问，请检查下载目录。");}
  foreach(var (id,record) in attached)
    if(id>0&&!files.ContainsKey(id)&&!db.Queue.Contains(id)&&record.Current())files[id]=record.File;
  foreach(var (id,file) in db.ReaderState.Links)if(id>0&&!managed.Contains(file)&&!files.ContainsKey(id)&&NativeImport.LocalArchive(file))files[id]=file;
  db.Queue.RemoveAll(files.ContainsKey);db.Pick.RemoveAll(files.ContainsKey);IndexArchives();
 }
 void Go(int i){
  if(host!=null){host.LibraryPage(i);return;}
  ShowPage(i);
 }
 internal void ShowPage(int i,Route legacy=null,bool refresh=false,int archiveFocus=0){
  RememberListPosition();
  var wasOnline=away;away=false;
  if(i!=ExploreView){StopExplore();reviewPrevious=false;}
  if(i==ExploreView&&wasOnline&&Journey is {} old&&Picks.UseReading)Adapt(old);
  exploreError="";
  positions[view]=page;queries[view]=query;savedSort[view]=sort;savedFilter[view]=filter;savedLang[view]=localLang;
  Note("");view=i;localLang=i==3?0:savedLang[i];query=i==3?"":queries[i]??"";page=Math.Max(1,positions[i]);sort=savedSort[i];filter=savedFilter[i];
  locateBook=i==5?archiveFocus:0;
  if(locateBook>0){query="";filter=localLang=0;}
  if(i==1&&legacy!=null)ApplyOfficialRoute(legacy);
  ClosePane();if(view is 2 or 5)Scan();Render();
  if(i==1&&host!=null)OpenFavorites(refresh);
  else if(i==1&&db.WebChanged&&!Syncing){if(key!="")StartFavorites(key,false);else Sync();}
 }
 void Nav(){
  refreshManagement?.Invoke();
  UpdateTransferStatus();
  refreshDetail?.Invoke();
  host?.ShelfChanged();
 }
 void Render(){
  if(shutting)return;
  if(away){Nav();return;}
  if(view==4&&queueSurface!=null){Nav();queueSurface.Update();return;}
  refreshManagement=null;
  exploreCover=null;metaSpacer=null;offerHeart=null;
  if(view!=ExploreView||!Filling)StopExplore();
  paint.Cancel();if(view is 2 or 4 or 6 or ExploreView){cards.Clear();choices.Clear();visible=[];}
  foreach(Panel p in new Panel[]{tools,filters,body,bar})p.Children.Clear();
  scroll.ScrollToTop();heading.Text=titles[view];Nav();
  if(ShowNativePage())return;
  if(view==1&&Syncing)Btn(tools,"暂停同步",PauseSync);
  if(view==4&&QueueBusy)Btn(tools,PreparingNames?"停止补全":"暂停下载",PauseQueue);
  if(view==0&&Running(Work.Search))Btn(tools,"停止搜索",()=>Stop(Work.Search));
  if(view==5&&Running(Work.Verify))Btn(tools,"停止校验",()=>Stop(Work.Verify));
  if(host!=null){
   if(view==1)Btn(tools,"刷新收藏",RefreshPage);
   if(view==3)Btn(tools,"批量导入",Import);
   if(view==4)Btn(tools,"下载历史",()=>Go(2));
   if(view==5)Btn(tools,"封面视图",()=>host.Go(new(Area.Downloads)));
   if(view==7)Btn(tools,"继续阅读",()=>host.Go(new(Area.History)));
   if(view==6)Btn(tools,"阅读与账号",host.OpenAccountSettings);
  }
  if(view==ExploreView){
   ShowExplore();
   if(exploreCover==null||!db.Covers||shade.Visibility==Visibility.Visible)StopOfferCovers();
   return;
  }
  StopOfferCovers();
  if(view!=6&&view!=5)Btn(tools,"刷新页面",RefreshPage).ToolTip="F5 · 重新显示当前列表和本地缓存，不发起收藏同步";
  if(view==6){ManagementSettings();return;} 
  if(view==4){QueuePage();return;}
  if(view==1&&!Syncing){
   if(db.CursorState==null&&db.Favorites.Any(i=>db.Item(i).TagIds.Any(t=>!db.Labels.ContainsKey(t))))
    Btn(tools,"补全作者与标签",()=>_=Run(Work.Labels,async ct=>{await engine.Tags(db,db.Favorites.ToArray(),(n,t)=>heading.Text=$"标签  ·  {n} / {t}",ct);return "作者和标签已更新，可按语言或作者筛选。";}),false,!Running(Work.Labels));
   if(db.CursorState is {} cursor){
    Btn(tools,"从头同步",Sync);
    Btn(tools,"恢复同步 · 第 "+cursor.Next+" 页",ResumeFavorites,true).ToolTip="已读取 "+cursor.Ids.Count+" 本，继续未完成的分页";
   }else{
    if(key!=""&&db.Favorites.Count>0)Btn(tools,"全部同步",()=>StartFavorites(key,false,allPages:true)).ToolTip="从第一页核对到末页，清理已取消的收藏";
    Btn(tools,"同步收藏",Sync,true).ToolTip="从最新开始，连续 5 页未变时停止";
   }
  }
  if(view==2){HistoryPage();return;}
  if(view==5){Btn(tools,"校验文件",VerifyFiles,false,!Running(Work.Verify)&&files.Count>0);Btn(tools,"刷新页面",RefreshPage);Btn(tools,"打开目录",OpenDir);}
  if(view==7)Btn(tools,"清除历史",ClearVisits);
  if(view==3)Btn(tools,"清空已选",()=>{db.Pick.Clear();Save();Render();},false,db.Pick.Count>0);
  if(view==0){Btn(tools,"最新上架",()=>Online(1,true,true),false,!Running(Work.Search));Btn(tools,"在线浏览",()=>OpenOnline());}
  var line=Add(filters,new DockPanel{Margin=new Thickness(0,0,0,12)});
  var input=searchBox=new TextBox{Text=query,MinHeight=39,FontSize=14};
  Action search=()=>{query=input.Text.Trim();page=1;if(view==0) Online(1,true);else Results();};
  if(view==0)Right(line,Btn(null,"搜索",search,true,!Running(Work.Search)));
  else Right(line,Btn(null,"清空",()=>input.Clear()));
  var wrap=Add(line,new Grid{Margin=new Thickness(0,0,9,0)});Add(wrap,input);
  var hint=Txt(wrap,view==0?"搜索标题、编号、作品链接或 artist:作者":"按标题、编号、已加载的作者或标签筛选",13,muted,false,new Thickness(13,0,0,0));hint.IsHitTestVisible=false;
  hint.Visibility=query==""?Visibility.Visible:Visibility.Collapsed;
  input.TextChanged+=(s,e)=>{query=input.Text;hint.Visibility=query==""?Visibility.Visible:Visibility.Collapsed;if(view!=0){page=1;Results();}};
  input.KeyDown+=(s,e)=>{if(e.Key==Key.Enter)search();};
  var chips=Add(filters,new WrapPanel());chips.Margin=new Thickness(0,0,0,14);
  if(view==0){
   Combo(chips,["全部语言","中文","日文","英文"],lang,i=>lang=i);
   Combo(chips,["最新发布","最多收藏","本周热门","本月热门"],sort,i=>sort=i);
  }else Combo(chips,[view==1?"最近收藏":"原始顺序","最新发布","收藏最多","页数从少到多","页数从多到少","标题排序"],sort,i=>{sort=i;page=1;Results();});
  if(view is 1 or 3 or 5)Combo(chips,["全部语言","中文","日文","英文","语言未知"],localLang,i=>{localLang=i;page=1;Results();});
  if(view is 1 or 0)Combo(chips,["全部状态","未下载且未排队","已下载","队列中","已勾选"],filter,i=>{filter=i;page=1;Results();});
  if(view==1)ExtraFilters(chips);
  count=Txt(chips,"",12,muted);count.MaxWidth=140;count.TextWrapping=TextWrapping.NoWrap;count.TextTrimming=TextTrimming.CharacterEllipsis;
  if(view==1)syncInfo=Txt(filters,Syncing?"正在同步收藏…":(key==""?"未保存 API Key   ·   ":"")+(db.LastSync==""?"尚无同步结果，当前显示本地记录。":db.LastSync),12,muted,false,new Thickness(0,0,0,10));
  Results();
 }
 void RefreshPage(){
  if(nativeList!=null){if(view==5)Scan();if(view==1)OpenFavorites(true);else nativeList.Request(false);return;}
  if(view==ExploreView){if(exploring==null){exploreError="";Render();}return;}
  double y=scroll.VerticalOffset;
  if(view is 2 or 5)Scan();
  if(view==4&&queueSurface!=null)queueSurface.Update(true);else if(view is 2 or 4){RememberListPosition();Render();}else{Nav();Results(false,true);}
  scroll.ScrollToVerticalOffset(y);
  Note($"已刷新本页  ·  {DateTime.Now:HH:mm:ss}  ·  未重新同步网站");
 }
 static void Combo(Panel p,string[] options,int index,Action<int> changed){
  var combo=Add(p,new ComboBox{ItemsSource=options,SelectedIndex=index,Height=32,Padding=new Thickness(9,4,8,4),MinWidth=136,Margin=new Thickness(0,0,12,0),Background=Brushes.White,BorderBrush=ColorOf("#D9DDEA")});
  combo.SelectionChanged+=(s,e)=>changed(combo.SelectedIndex);
 }
 void Results(bool live=false,bool localOnly=false){
  if(away)return;
  if(nativeList!=null){nativeList.Request(live);return;}
  if(IsLoaded&&!live&&!localOnly)KickCache();
  if(view==3&&db.Pick.Count==0&&tools.Children.Count>0)tools.Children[^1].IsEnabled=false;
  var previous=visible;var offset=scroll.VerticalOffset;int oldPages=(matched.Count+11)/12;
  IEnumerable<int> source=view switch{0=>found,1=>FavoriteOrder(),3=>db.Pick,7=>db.Visits.Select(x=>x.Id),_=>files.Keys};
  var indexed=view==0||live||string.IsNullOrWhiteSpace(query)?null:db.SearchIndex(home,query);
  var items=source.Select(db.Item).Where(m=>MatchesRule(m)&&(view==0||string.IsNullOrWhiteSpace(query)||(indexed==null||indexed.Contains(m.Id))&&m.Match(query))&&(localLang==0||(localLang==4?m.Tag("language")=="":m.Tag("language").Contains(new[]{"","chinese","japanese","english"}[localLang])))&&(filter switch{1=>Free(m.Id),2=>files.ContainsKey(m.Id),3=>db.Queue.Contains(m.Id),4=>db.Pick.Contains(m.Id),_=>true}));
  var sorted= (view==0?items:sort switch{1=>items.OrderByDescending(m=>m.Date),2=>items.OrderByDescending(m=>m.Likes),3=>items.OrderBy(m=>m.Pages),4=>items.OrderByDescending(m=>m.Pages),5=>items.OrderBy(m=>m.Name()),_=>items}).ToArray();
  int size=view==0?Math.Max(1,found.Length):12;
  matched=sorted.Select(x=>x.Id).ToList();
  var total=view==0?Math.Max(pages,1):Math.Max(1,(sorted.Length+size-1)/size);
  page=view==0?remote:Math.Clamp(page,1,total);
  visible=sorted.Skip(view==0?0:(page-1)*size).Take(size).Select(x=>x.Id).ToList();
  count.Text=view==0&&last!=""?$"共 {hits} 本  ·  本页 {visible.Count} 本":$"{sorted.Length} 本";count.ToolTip=last;
  if(live&&previous.SequenceEqual(visible)&&oldPages==total&&visible.Count>0){
   foreach(var id in visible)RefreshCard(db.Item(id));
   return;
  }
  var reuse=live?choices.ToDictionary(p=>p.Key,p=>(card:cards[p.Key],button:p.Value)):null;
  var kept=live?cards.ToDictionary(kv=>kv.Key,kv=>kv.Value.img.Source):null;
  paint.Cancel();paint=new();choices.Clear();cards.Clear();body.Children.Clear();bar.Children.Clear();if(!live)scroll.ScrollToTop();
  if(view==7&&db.Visits.Count==0)Empty("暂无浏览历史","打开在线详情或开始阅读后，可在这里继续。","在线浏览",()=>OpenOnline());
  else if(view==0&&last=="")Empty("从一本喜欢的作品开始","输入标题、作者或编号。也可以同步收藏，在本地筛选想下载的作品。","浏览我的收藏",()=>Go(1));
  else if(visible.Count==0){
   if(view==1&&db.Favorites.Count==0&&db.CursorState!=null)Empty("收藏同步未完成","已读取 "+db.CursorState.Ids.Count+" 本，完成前不会替换收藏。",!Syncing?"恢复同步":"暂停同步",()=>{if(!Syncing)ResumeFavorites();else PauseSync();});
   else if(view==1&&db.Favorites.Count==0)Empty("收藏夹还没有同步","同步只会获取作品信息，不会自动勾选或下载。","连接收藏夹",Sync);
   
   else Empty(view==3&&db.Pick.Count==0?"还没有选中作品":view==5&&files.Count==0?"书架里还没有作品":"没有匹配的作品","可以换个关键词，或返回收藏继续挑选。","我的收藏",()=>Go(1));
  }else{
   var panel=Add(body,new WrapPanel());BoxSelect(panel);panel.SizeChanged+=(s,e)=>ResizeCards(panel);
   foreach(int id in visible){if(reuse!=null&&reuse.TryGetValue(id,out var old)&&old.button.Tag is Border tile){(tile.Parent as Panel)?.Children.Remove(tile);panel.Children.Add(tile);cards[id]=old.card;choices[id]=old.button;RefreshCard(db.Item(id));continue;}Card(panel,db.Item(id));if(kept!=null&&kept.TryGetValue(id,out var img))cards[id].img.Source=img;}
   ResizeCards(panel);
   front=Covers(visible.ToArray(),paint.Token,localOnly||live);
  }
  Actions(total);if(live)scroll.ScrollToVerticalOffset(offset);
 }
 void ResizeCards(WrapPanel p){
  double w=Math.Max(300,p.ActualWidth>0?p.ActualWidth:ActualWidth-60);
  int n=Math.Max(1,(int)(w/db.CardWidth));foreach(FrameworkElement c in p.Children)c.Width=Math.Floor(w/n)-12;
 }
 void Empty(string title,string desc,string action,Action go){
  var box=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(12,48,12,52)};
  Box(body,box);var glyph=Txt(box,icons[view],34,accent);glyph.FontFamily=new FontFamily("Segoe MDL2 Assets");glyph.HorizontalAlignment=HorizontalAlignment.Center;
  Txt(box,title,19,ink,true,new Thickness(0,15,0,8)).TextAlignment=TextAlignment.Center;Txt(box,desc,13,muted).TextAlignment=TextAlignment.Center;
  var b=Btn(box,action,go,true);b.Margin=new Thickness(0,22,0,0);b.HorizontalAlignment=HorizontalAlignment.Center;
 }
 bool Free(int id)=>!LocalBooks.Independent(id)&&!files.ContainsKey(id)&&!db.Queue.Contains(id);
 void Actions(int total){
  if(view!=5){
   review=Btn(null,"",()=>{if(view==3){int n=db.Enqueue(matched.ToArray(),files);Save();Go(4);Note($"已加入 {n} 本，点击「开始下载」后才会下载。");}else Go(3);},true);
   Right(bar,review);UpdateReview();
   if(view!=3&&visible.Count>0){
    Add(bar,Btn(null,"全选本页",()=>{foreach(int id in visible.Where(Free))if(!db.Pick.Contains(id))db.Pick.Add(id);Changed();}));
    Add(bar,Btn(null,"取消本页",()=>{db.Pick.RemoveAll(visible.Contains);Changed();}));
   }
  }
  if(total==1)return;
  var group=Row(bar);group.HorizontalAlignment=HorizontalAlignment.Center;
  void Flip(int n){if(view==0)Online(n,false);else{page=n;Results();}}
  Btn(group,"‹",()=>Flip(page-1),false,page>1);var jump=Add(group,new TextBox{Text=page.ToString(),Width=48,Padding=new Thickness(4),TextAlignment=TextAlignment.Center,ToolTip="输入页码并按 Enter 跳转"});
  jump.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){if(int.TryParse(jump.Text,out int n)&&n>=1&&n<=total)Flip(n);else jump.Text=page.ToString();}};
  Txt(group,$"/ {total}",13,muted,false,new Thickness(5,0,11,0));Btn(group,"›",()=>Flip(page+1),false,page<total);
 }
 void UpdateReview(){if(review!=null){review.Content=view==3?(matched.Count<db.Pick.Count?"加入筛选结果":"加入队列")+"  ("+matched.Count+")":"查看已选  ("+db.Pick.Count+")";review.IsEnabled=view==3?matched.Count>0:db.Pick.Count>0;}}
 void Changed(){
  SaveChanges();Nav();UpdateReview();
  if(nativeList!=null){nativeList.SelectionChanged();return;}
  if(view==3||filter==4&&view is 1 or 0){Results();return;}
  foreach(var (id,b) in choices)StyleChoice(b,id);
 }
 void StyleChoice(Button b,int id){
  bool chosen=db.Pick.Contains(id);
  if(b.Tag is Border box){box.BorderBrush=ColorOf(chosen?accent:"#E3E6F0");box.Background=ColorOf(chosen?"#F1EEFF":dark?"#20232F":"#FFFFFF");}
  b.Content=files.ContainsKey(id)?"已下载":db.Queue.Contains(id)?"队列中":chosen?"✓  已选":"+  选择";
  b.IsEnabled=Free(id);b.Background=ColorOf(chosen?accent:"#F1F2F8");b.Foreground=ColorOf(chosen?"#FFFFFF":ink);b.BorderThickness=new Thickness(0);
 }
 void Toggle(int id){anchor=id;if(!Free(id))return;if(!db.Pick.Remove(id))db.Pick.Add(id);Changed();}
}
