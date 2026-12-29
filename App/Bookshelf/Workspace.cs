#nullable disable
namespace NativeShelf.Bookshelf;

using NativeShelf.UI;
using System.Security.Cryptography;
record Visit(int Id,int Page,int Total,DateTime At){
 public int Furthest {get;init;}=Page;
 public static Visit Next(Visit old,int id,int page,int total,DateTime at){
  int current=page==0?old?.Page??0:page;
  int prior=old?.Total==total?Math.Max(old.Page,old.Furthest):0;
  int far=current>0&&current<=total?RustCore.Progress(current,prior,current,current,total):current;
  return new(id,current,total,at){Furthest=far};
 }
}
partial class Library{
 public List<Visit> Visits{get;set;}=[];
 public Dictionary<string,HashSet<int>> Groups{get;set;}=new();
 public Dictionary<string,SelectionRule> Rules{get;set;}=new();
 public HashSet<int> Fresh{get;set;}=[];
 public string FilenamePattern{get;set;}="{id} - {title}";
 public int Theme{get;set;}=2;
 public bool Compact{get;set;}
 public int CardWidth{get;set;}=180;
 public int LastView{get;set;}=1;
 public int LastPage{get;set;}=1;
 public double W{get;set;} public double H{get;set;} public double X{get;set;} public double Y{get;set;}
 public bool Maximized{get;set;}
 public bool Tray{get;set;}
 public bool Alerts{get;set;}
 public bool AutoResume{get;set;}
 public string ResumeMode{get;set;}="";
 public int ResumeId{get;set;}
 public List<SavedTab> Windows{get;set;}=[];
 public int ActiveTab{get;set;}
 public bool WasWeb{get;set;}
 public bool RestoreTabs{get;set;}=true;
 public bool AutoNext{get;set;}=true;
 public int ReaderMode{get;set;}
 public bool RightFirst{get;set;}
}
internal partial class Shelf{
 static bool dark;
 static string Palette(string c){
  if(Design.StyleId!=Design.Classic){
   var p=Design.Palette;
   switch(c){
    case ink:return p.Ink;
    case muted:return p.Subtle;
    case soft:case "#F1EEFF":return p.Tint;
    case accent:return p.Brand;
    case "#E3E6F0":case "#D9DDEA":return p.Edge;
    case "#E9EBF5":case "#F2F4F8":case "#F1F2F8":return p.Fill;
    case "#FFFFFF":case "#20232F":return p.Surface;
    case "#161922":return p.Ground;
   }
  }
  return !dark?c:c switch{
  ink=>"#F0F2F7",muted=>"#B0BACD",soft=>"#432532","#F1EEFF"=>"#312C52","#E3E6F0"=>"#343948",
  "#E9EBF5" or "#F2F4F8"=>"#171922","#F1F2F8"=>"#35394C","#D9DDEA"=>"#43475B","#AD3245" or "#AF3444" or "#AC2C44"=>"#FF9CAB",_=>c
 };
 }
 internal bool ChooseAppearance(int? appearance=null,int? theme=null){
  if(shutting)return false;
  var prior=(db.Appearance,db.Theme);
  db.Appearance=appearance??db.Appearance;
  db.Theme=theme is >=0 and <=2 ? theme.Value : db.Theme;
  if(prior==(db.Appearance,db.Theme))return true;
  try{db.SaveAppearance(home,prior.Theme!=db.Theme);}
  catch(Exception e){
   (db.Appearance,db.Theme)=prior;
   host?.Notice("未保存外观设置，已保留原设置。"+UserError.Explain(e));
   return false;
  }
  ApplyTheme();
  return true;
 }
 void ApplyTheme(){
  dark=db.Theme==0||db.Theme==2&&AppIcons.SystemDark();
  Elements.SetTheme(dark,db.Appearance);
  Resources["Paper"]=db.Appearance==Design.Classic?ColorOf(dark?"#161922":"#FFFFFF"):Design.Canvas;
  Resources["ShelfGround"]=Design.Glass?Brushes.Transparent:Resources["Paper"];
  Resources["ActionColor"]=ColorOf(accent);
  Resources["ControlRadius"]=new CornerRadius(db.Appearance==Design.Classic?8:Design.Current.Radius);
  heading.FontFamily=Design.Heading;
  Resources["Tile"]=ColorOf(dark?"#20232F":"#FFFFFF");
  Resources["Text"]=ColorOf(ink);Resources["Secondary"]=ColorOf(muted);
  Resources["Edge"]=ColorOf("#E3E6F0");
  Foreground=ColorOf(ink);
  host?.ApplyShelfAppearance();
 }
 internal TrayController TrayController {get;private set;}
 bool quit;
 void RestoreWindow(){
  ApplyTheme();
  if(host==null)return;
  TrayController=new(host,db.Tray,demonstration?"NHShelf · 离线演示":"NHShelf",
   message=>host.Notice(message),ExitProgram,closeSetting:CloseToTray,dark:dark);
  Microsoft.Win32.SystemEvents.UserPreferenceChanged+=OnSystemTheme;
  if(testing)return;
  if(db.W>=900&&db.H>=580&&SystemParameters.VirtualScreenWidth>0){
   var work=SystemParameters.WorkArea;
   host.Width=Math.Min(db.W,work.Width);host.Height=Math.Min(db.H,work.Height);
   host.WindowStartupLocation=WindowStartupLocation.Manual;
   host.Left=Math.Clamp(db.X,work.Left,Math.Max(work.Left,work.Right-host.Width));host.Top=Math.Clamp(db.Y,work.Top,Math.Max(work.Top,work.Bottom-host.Height));
   if(db.Maximized)host.WindowState=WindowState.Maximized;
  }
  var backups=Path.Combine(home,"backups");
  if(!File.Exists(Path.Combine(home,".backup-"+DateTime.Today.ToString("yyyyMMdd")))){
   db.Snapshot(home,"auto");File.WriteAllText(Path.Combine(home,".backup-"+DateTime.Today.ToString("yyyyMMdd")),"");
  }
 }
 void OnSystemTheme(object o,Microsoft.Win32.UserPreferenceChangedEventArgs e){
  if(db.Theme==2&&!shutting)Dispatcher.InvokeAsync(()=>{
   if(shutting||db.Theme!=2)return;
   var before=dark;ApplyTheme();
   if(before!=dark){RememberListPosition();Render();}
  });
 }
 internal void SetTray(bool value){
  // An explicit change to the minimize button is not an upgrade. Preserve
  // the current X default, including on the next launch.
  if(value)db.ReaderState.CloseToTray??=false;
  db.Tray=value;
  if(TrayController==null)return;
  bool registered=TrayController.SetEnabled(value);
  if(value)host.Notice(registered?"托盘图标已启用，可在右下角的隐藏图标中找到 NHShelf":"托盘暂不可用，窗口会保留在任务栏。");
  else host.Notice("最小化时保留任务栏按钮");
 }
 internal bool CloseToTray=>db.ReaderState.CloseToTray==true;
 internal void SetCloseToTray(bool value){
  db.ReaderState.CloseToTray=value;
  if(TrayController==null)return;
  bool ok=TrayController.SetClose(value);
  host.Notice(!ok?"托盘暂不可用，点击关闭时将保留窗口。":value?
   "关闭窗口后继续运行，右键托盘图标可退出并保存。":"点击关闭按钮时保存并退出。");
 }
 internal void EndSession()=>quit=true;
 internal void ExitProgram(){quit=true;host.Close();}
 internal void BringBack()=>TrayController?.Restore();
 bool BeforeClosing(){
  if(!quit&&CloseToTray){TrayController.ContinueInTray();return false;}
  if(testing)return true;
  if(!quit&&db.ReaderState.CloseToTray==null&&(Busy||EditingFavorites)){
   var choice=MessageBox.Show("是否继续在托盘中运行？\n选择“否”将保存进度并退出。","任务仍在进行",MessageBoxButton.YesNoCancel);
   if(choice==MessageBoxResult.Cancel)return false;
   if(choice==MessageBoxResult.Yes){TrayController.ContinueInTray();return false;}
  }
  var b=host.RestoreBounds;if(!b.IsEmpty){db.X=b.X;db.Y=b.Y;db.W=b.Width;db.H=b.Height;}
  db.Maximized=host.SavedWindowState==WindowState.Maximized;db.LastView=view;db.LastPage=page;
  return true;
 }
 void AppSettings(Panel parent){
  var p=new StackPanel();Box(parent,p,18);Txt(p,"外观与操作",16,ink,true);
  var line=Row(p);line.Margin=new Thickness(0,12,0,10);
  Combo(line,["深色","浅色","跟随系统"],db.Theme,i=>{ChooseAppearance(theme:i);Render();});
  Btn(line,Design.HorizontalNav?"切换导航栏间距":Design.StyleId==Design.Night?"切换图标栏间距":"折叠 / 展开侧栏",CollapseNav);
  Btn(line,"备份与恢复",Backups);
  Btn(line,"缓存与诊断",Diagnostics);
  var look=Btn(p,"界面主题与动效  ·  "+Design.Current.Name,()=>host?.OpenAppearance());
  look.HorizontalAlignment=HorizontalAlignment.Left;look.Margin=new Thickness(0,0,0,5);
  void Flag(string label,bool value,Action<bool> set){
   var b=Add(p,new CheckBox{Content=label,IsChecked=value,Margin=new Thickness(0,6,0,6)});
   b.Click+=(_,_)=>{set(b.IsChecked==true);Save();};
  }
  Flag("启动时恢复在线标签页与浏览位置",db.RestoreTabs,x=>Settings.RestoreTabs=db.RestoreTabs=x);
  Flag("在线目录上下滚动时自动加载相邻页面",db.AutoNext,x=>Settings.AutoLoad=db.AutoNext=x);
  Flag("最小化到系统托盘",db.Tray,SetTray);
  Flag("下载完成时通知",db.Alerts,x=>db.Alerts=x);
  Flag("重启后继续上次正在下载的任务",db.AutoResume,x=>db.AutoResume=x);
  var names=Row(p);names.Margin=new Thickness(0,14,0,0);
  const string pauseNames="暂停下载或停止补全资料后可修改命名";
  GuardManagement(Btn(names,"命名与排序",NamingPane),()=>!QueueBusy,pauseNames);
  Txt(names,db.SmartNames?"当前使用智能命名":"当前使用编号模板",13,muted);
  Txt(p,"旧版文件名模板    {id} 编号   {title} 标题   {artist} 作者",13,muted,false,new Thickness(0,12,0,5));
  var row=Add(p,new DockPanel());var input=new TextBox{Text=db.FilenamePattern};
  var apply=Btn(null,"使用此模板",()=>{if(QueueBusy)return;db.FilenamePattern=input.Text.Trim()==""?"{id} - {title}":input.Text.Trim();db.Naming.Smart=false;ApplyNaming("已切换到旧版编号模板。");});
  Right(row,apply);Add(row,input);GuardManagement(apply,()=>!QueueBusy,pauseNames);
 }
 void Diagnostics(){
  Pane("缓存与诊断");
  var dir=Path.Combine(home,"thumbs");var list=Directory.Exists(dir)?new DirectoryInfo(dir).GetFiles():[];
  Txt(drawer,$"缩略图 {list.Length} 张   ·   {list.Sum(f=>f.Length)/1048576d:N1} MB");
  Txt(drawer,$"内存命中 {engine.Hits} 次    ·    解码 {engine.Decodes} 次");
  Txt(drawer,"采集记录仅限本机任务状态，不记录密钥。",13,muted);
  Btn(drawerActions,"清除内存图片",()=>{engine.ResetImages();Note("图片内存缓存已释放");ClosePane();});
  foreach(var line in log.Reverse().Take(25))Txt(drawer,line,12,muted,false,new Thickness(0,6,0,0));
 }
 readonly Queue<string> log=new();
 void CollapseNav(){Settings.Compact=db.Compact=!db.Compact;ApplyTheme();Save();Nav();}
 internal void Backups(){
  Pane("备份与恢复");var dir=Directory.CreateDirectory(Path.Combine(home,"backups")).FullName;
  Txt(drawer,"备份包括收藏、分组、进度、队列和设置。密钥、网站登录和漫画文件另行保留。",13,muted,false,new Thickness(0,0,0,12));
  Btn(drawerActions,"立即备份",()=>{db.Snapshot(home,"manual");Backups();},true);
  Btn(drawerActions,"打开目录",()=>Open(dir));
  Btn(drawerActions,"回退到 3.3.1",Rollback,false,!testing&&!Busy&&!EditingFavorites);
  foreach(var file in Directory.GetFiles(dir,"*.json").OrderDescending()){
   var row=new DockPanel();Box(drawer,row);
   Right(row,Btn(null,"恢复",()=>{
    if(Busy||EditingFavorites||MessageBox.Show("将先备份当前书库，再恢复此快照。继续吗？","恢复书库",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
    cacheStop?.Cancel();StopExplore();paint.Cancel();detail.Cancel();db=Library.RestoreBackup(home,file);
    db.ConvertWorkspace(null);dirtyBooks.Clear();SharePause();
    engine.Gap=db.Gap;engine.ServerUntil=db.RetryUntil??default;signature="";SyncOptions();ApplyTheme();Scan();rule=new();host?.ReloadLibrary();Go(1);Note("已恢复备份。");
   },false,!Busy&&!EditingFavorites));Txt(row,Path.GetFileNameWithoutExtension(file));
  }
 }
 string Previous=>Path.Combine(AppContext.BaseDirectory,"NHShelf-3.3.1.bak");
 void Rollback(){
  if(Busy||EditingFavorites||testing)return;
  string previous=Previous;
  if(!File.Exists(previous))previous=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","NHShelf45","NHShelf-3.3.1.bak"));
  if(!File.Exists(previous)){
   var picker=new Microsoft.Win32.OpenFileDialog{Title="选择 4.5 目录内的原版程序备份",FileName="NHShelf-3.3.1.bak",Filter="原版程序备份|NHShelf-3.3.1.bak"};
   if(picker.ShowDialog(host)!=true)return;
   previous=picker.FileName;
  }
  using var source=File.OpenRead(previous);
  if(Convert.ToHexString(SHA256.HashData(source))!="C6AB824161A9CADA9A53FB4FEE82606039DC77664505BC9B3F459ADE09DEE684")throw new IOException("旧版校验未通过");
  if(MessageBox.Show(host,"将备份书库、导出当前收藏和队列，并把此目录里的程序换成 3.3.1。5.8.0 程序将保留为 .bak，分组和阅读进度保留在 SQLite。回退后产生的变更不会自动合并。是否继续？","确认回退",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
  db.Snapshot(home,"rollback");var file=Path.Combine(home,"library-v2.json");
  if(File.Exists(file))File.Copy(file,file+"."+DateTime.Now.Ticks+".bak");
  File.WriteAllBytes(file+".new",JsonSerializer.SerializeToUtf8Bytes(db));File.Move(file+".new",file,true);
  ReplaceWithPrevious(Environment.ProcessPath,previous);
  quit=true;host.Close();
 }
 static void ReplaceWithPrevious(string exe,string previous){
  File.Copy(previous,exe+".restore",true);
  string rename=exe+"."+DateTime.Now.Ticks+".bak";
  File.Move(exe,rename);try{File.Move(exe+".restore",exe);}catch{File.Move(rename,exe);throw;}
 }
}
