#nullable disable
namespace NativeShelf.Bookshelf;

partial class Engine{
 public async Task Favorite(int id,bool add,string key,CancellationToken ct){
  using var use=NetworkScope.Enter(Feature.Favorite);
  await gate.WaitAsync(ct);
  try{
   await RequestSlot(next,ct);
   using var msg=new HttpRequestMessage(add?HttpMethod.Post:HttpMethod.Delete,$"https://nhentai.net/api/v2/galleries/{id}/favorite");
   msg.Headers.Authorization=new("Key",key);
   using var reply=await http.SendAsync(msg,ct);next=DateTimeOffset.UtcNow.AddSeconds(Gap);
   string action=add?"收藏":"取消收藏";
   int code=(int)reply.StatusCode;
   if(code==429){
    RecordLimit(reply.Headers.RetryAfter,TimeSpan.FromMinutes(1));
    throw new Halt(action+"遇到限流，请稍后重试");
   }
   if(code is 401 or 403)throw new Halt($"{action}失败 · HTTP {code}，请核对密钥和账号权限");
   if(code is not (200 or 201 or 204))throw new Halt($"{action}失败 · HTTP {code}");
   if(code==204)return;
   var content=reply.Content;
   var type=content.Headers.ContentType?.MediaType;
   if(type=="text/html")throw new Halt(action+"未得到确认，站点返回了网页，请核对账号状态");
   if(type=="application/json"&&content.Headers.ContentLength!=0){
    try{
     using var json=JsonDocument.Parse(await content.ReadAsByteArrayAsync(ct));
     var obj=json.RootElement;
     if(obj.ValueKind==JsonValueKind.Object&&(
      obj.TryGetProperty("success",out var ok)&&ok.ValueKind==JsonValueKind.False||
      obj.TryGetProperty("error",out var err)&&err.ValueKind==JsonValueKind.String&&!string.IsNullOrWhiteSpace(err.GetString())||
      obj.TryGetProperty("is_favorited",out var flag)&&flag.ValueKind is JsonValueKind.True or JsonValueKind.False&&flag.GetBoolean()!=add))
      throw new Halt(action+"未得到确认，请同步收藏后再试");
    }catch(JsonException){throw new Halt(action+"响应异常，请同步收藏后再试");}
   }
  }finally{gate.Release();}
 }
}
internal partial class Shelf{
 SelectionRule rule=new();
 int anchor;
 bool MatchesRule(Manga m){
  if(view!=1)return true;
  if(rule.Fresh&&!db.Fresh.Contains(m.Id)||rule.Group!=""&&(!db.Groups.TryGetValue(rule.Group,out var group)||!group.Contains(m.Id)))return false;
  if(rule.Min>m.Pages||rule.Max>0&&rule.Max<m.Pages||!m.Tag("artist").Contains(rule.Artist,StringComparison.OrdinalIgnoreCase))return false;
  if(rule.Reading>0){
   var p=LastRead(m.Id);int state=p==0?1:p>=m.Pages&&m.Pages>0?3:2;
   if(rule.Reading!=state)return false;
  }
  if(rule.Include==""&&rule.Exclude=="")return true;
  var tags=m.Tags.Values.SelectMany(t=>t).ToHashSet(StringComparer.OrdinalIgnoreCase);
  string[] Parts(string raw)=>raw.Split([',','，'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
  return Parts(rule.Include).All(tags.Contains)&&!Parts(rule.Exclude).Any(tags.Contains);
 }
 Func<int,bool> confirmRemoval;
 bool ConfirmRemoval(int id)=>confirmRemoval?.Invoke(id)??host?.Confirm("取消官网收藏",$"将从官网收藏中移除 #{id}，本机文件和队列会保留。","确认移除")??MessageBox.Show(host,
  $"确定从官网取消收藏 #{id}？\n已下载的文件和下载队列会保留。",
  "取消收藏",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
 const string CancelFavorite="✓ 已收藏 · 取消";
 void SetFavorite(int id,bool add)=>UpdateFavorite(id,add,null);
 void CommitFavorite(int id,bool add,Trail trail,bool keepOpen){
   favoriteChange++;
   keepOpen|=Picks.KeepDisplayed(id);
   // A successful edit invalidates page offsets in a paused sync. Keep the
   // verified prefix and the unseen suffix, then restart from the newest page.
   var order=FavoriteOrder().ToList();
   // Discard only the stale pagination pass. The outer sync will restart
   // after outstanding edits settle, keeping the user's pause token intact.
   liveIds=null;
   if(Syncing)syncEdits[id]=add;
   syncPass?.Cancel();
   if(db.CursorState is {} paused){
    if(!AwaitingAccount)db.PendingNewAccount=false;
    db.NeedFullFavorites|=paused.AllPages||!paused.Incremental;
    db.LastSync="收藏已变动，已保留已核对的作品。下次同步从最新一页开始。";
   }
   var old=order.ToHashSet();var ids=order.Where(i=>i!=id).ToList();
   if(add){
    ids.Insert(0,id);db.Fresh.Add(id);
    if(trail!=null){
     trail.SavedHere.Add(id);
     if(Picks.Votes.GetValueOrDefault(id)?.Value!=1){
      var at=DateTimeOffset.Now;
      Picks.Votes[id]=new(1,at);Picks.FavoriteLikes[id]=at;
     }
     if(Journey==trail)Adapt(trail);
    }
    // A local edition and a site favorite can share one automatic vote.
    // Whichever is cleared last removes it, unless the user voted manually.
    if(Picks.OtherEditions.TryGetValue(id,out var linked)&&linked.AddedLike&&Picks.Votes.GetValueOrDefault(id)?.At==linked.At)
     Picks.FavoriteLikes[id]=linked.At;
   }else{
    db.Fresh.Remove(id);
    if(Picks.FavoriteLikes.Remove(id,out var at)&&Picks.Votes.TryGetValue(id,out var vote)&&vote.Value==1&&vote.At==at&&!Picks.OtherEditions.ContainsKey(id))
     Picks.Votes.Remove(id);
    trail?.SavedHere.Add(id);
    if(trail!=null&&Journey==trail)Adapt(trail);
   }
   if(demoSource!=null)db.ReaderState.DemoFavorites=demoSource.SnapshotFavorites();
   Reconcile(ids,old,!add&&(keepOpen||trail!=null)?id:0,Syncing?0:id);
 }
 void ExtraFilters(WrapPanel line){
  var b=Btn(line,rule==new SelectionRule()?"更多筛选":"筛选中",FiltersPane,rule!=new SelectionRule());b.Padding=new Thickness(10,5,10,5);
  Btn(line,"随机",()=>{if(matched.Count>0)ShowBook(db.Item(matched[Random.Shared.Next(matched.Count)]));}).Padding=b.Padding;
  var slider=Add(line,new Slider{Minimum=145,Maximum=265,Value=db.CardWidth,Width=84,VerticalAlignment=VerticalAlignment.Center,ToolTip="封面尺寸",Margin=new Thickness(4,0,12,0)});
  slider.ValueChanged+=(_,_)=>{db.CardWidth=(int)slider.Value;if(body.Children.OfType<WrapPanel>().FirstOrDefault() is {} panel)ResizeCards(panel);};
 }
 void ApplyRule(SelectionRule r){
  if(view==1&&(query!=r.Query||sort!=r.Sort)){CancelProjection();if(query!=r.Query)submitted="";}
  rule=r;query=r.Query;sort=r.Sort;localLang=r.Language;filter=r.State;page=1;ClosePane();Render();
 }
 void FiltersPane(){
  Pane("筛选我的收藏");
  var saved=Add(drawer,new WrapPanel());
  foreach(var pair in db.Rules.ToArray()){
   Btn(saved,pair.Key,()=>ApplyRule(pair.Value));Btn(saved,"×",()=>{db.Rules.Remove(pair.Key);Save();FiltersPane();}).ToolTip="删除此筛选";
  }
  TextBox Field(string label,string value){
   Txt(drawer,label,13,muted,false,new Thickness(0,10,0,4));return Add(drawer,new TextBox{Text=value});
  }
  var line=Add(drawer,new WrapPanel{Margin=new Thickness(0,16,0,8)});
  string[] groups=["全部分组",..db.Groups.Keys];
  int group=Math.Max(0,Array.IndexOf(groups,rule.Group)),reading=rule.Reading;
  Combo(line,groups,group,i=>group=i);Combo(line,["全部进度","未读","阅读中","已读完"],reading,i=>reading=i);
  Btn(line,"管理分组",()=>GroupsPane(0));
  var fresh=Add(drawer,new CheckBox{Content=$"仅上次同步新增的 {db.Fresh.Count} 本",IsChecked=rule.Fresh});
  var artist=Field("作者",rule.Artist);var tags=Field("包含所有标签，用逗号分隔",rule.Include);var blocked=Field("排除任意标签，用逗号分隔",rule.Exclude);
  var min=Field("最少页数",rule.Min==0?"":rule.Min.ToString());var max=Field("最多页数",rule.Max==0?"":rule.Max.ToString());
  var name=Field("保存此组合的名称（可选）","");
  var error=Txt(drawer,"",12,"#AD3245");
  Btn(drawerActions,"全部重置",()=>ApplyRule(new()));
  Btn(drawerActions,"应用筛选",()=>{
   if(!int.TryParse("0"+min.Text.Trim(),out int a)||!int.TryParse("0"+max.Text.Trim(),out int b)||b!=0&&b<a){error.Text="请检查页数范围";return;}
   var r=new SelectionRule(group==0?"":groups[group],artist.Text.Trim(),tags.Text,blocked.Text,a,b,reading,fresh.IsChecked==true,query,localLang,filter,sort);
   if(name.Text.Trim()!=""){db.Rules[name.Text.Trim()]=r;Save();}ApplyRule(r);
  },true);
 }
 void GroupsPane(int id){
  Pane(id==0?"管理分组":"收藏分组   ·   #"+id);
  Txt(drawer,id==0?"右键点击作品封面可将作品加入多个分组。":"分组只保存在本机。",13,muted);
  var field=Add(drawer,new TextBox{Margin=new Thickness(0,12,0,6)});
  Btn(drawer,"新建分组",()=>{string n=field.Text.Trim();if(n=="")return;db.Groups.TryAdd(n,[]);if(id>0)db.Groups[n].Add(id);Save();GroupsPane(id);});
  foreach(var (name,set) in db.Groups.ToArray()){
   var row=new DockPanel{Margin=new Thickness(0,12,0,0)};drawer.Children.Add(row);
   if(id==0){
    Right(row,Btn(null,"删除",()=>{if(MessageBox.Show("删除分组？作品仍保留。","分组",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;db.Groups.Remove(name);if(rule.Group==name)rule=rule with{Group=""};Save();GroupsPane(0);Render();}));
    Right(row,Btn(null,"查看",()=>ApplyRule(new(Group:name))));
   }else Right(row,Btn(null,set.Contains(id)?"移出分组":"加入分组",()=>{if(!set.Remove(id))set.Add(id);Save();GroupsPane(id);Render();}));
   Txt(row,name+"   ·   "+set.Count);
  }
 }
 void CardActions(Border tile,Grid top,Manga m){
  int id=m.Id;var menu=new ContextMenu();NativeShelf.UI.Elements.StyleMenu(menu,host);tile.ContextMenu=menu;
  void Item(string label,Action action){var option=new MenuItem{Header=label};option.Click+=(_,_)=>action();menu.Items.Add(option);}
  Item("在线阅读",()=>OpenOnline(id,true));Item("新标签页打开",()=>{host?.NewTab(new(Area.Detail,Id:id),false);});
  Item("找相似",()=>Similar(id));Item("分组…",()=>GroupsPane(id));Item(IsSaved(id)?"取消收藏":"收藏到官网",()=>SetFavorite(id,!IsSaved(id)));
  if(Free(id)){Item("优先加入队列",()=>Priority(id));Item(PageOnly?"逐页下载":"官网整包下载",()=>AskForPack(id));}
  Item("复制链接",()=>Clipboard.SetText("https://nhentai.net/g/"+id+"/"));
  string markers=Markers(id);
  if(markers!=""){
   var tag=Txt(null,markers,11,"#FFFFFF",true);
   top.Children.Add(new Border{Background=ColorOf("#CF312B5D"),CornerRadius=new CornerRadius(5),Margin=new Thickness(5),Padding=new Thickness(6,3,6,3),VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,Child=tag,IsHitTestVisible=false});
  }
  tile.PreviewMouseDown+=(_,e)=>{if(e.ChangedButton==MouseButton.Middle){e.Handled=true;host?.NewTab(new(Area.Detail,Id:id),false);}else if(e.ChangedButton==MouseButton.Left&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){e.Handled=true;Range(id);}};
  tile.PreviewMouseLeftButtonUp+=(_,e)=>{if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))e.Handled=true;};
  AttachHover(tile,m.Id);
 }
 void Range(int id){
  int a=matched.IndexOf(anchor),b=matched.IndexOf(id);if(a<0||b<0){Toggle(id);return;}
  foreach(int n in matched.Skip(Math.Min(a,b)).Take(Math.Abs(a-b)+1).Where(Free))if(!db.Pick.Contains(n))db.Pick.Add(n);
  Changed();
 }
 void AttachHover(FrameworkElement element,int id){
  if(!db.Tracking.Hover)return;
  var tip=new ToolTip{Content="正在加载预览…"};element.ToolTip=tip;ToolTipService.SetInitialShowDelay(element,650);
  CancellationTokenSource token=null;
  tip.Opened+=async(_,_)=>{
   token?.Cancel();var ct=(token=new()).Token;
   try{
    var pictures=await HoverImages(id,ct);if(ct.IsCancellationRequested)return;
    if(pictures.Length==0){tip.Content=db.Item(id).Name();return;}
    var strip=Row();foreach(var bmp in pictures)Add(strip,new Image{Source=bmp,Width=132,Height=188,Margin=new Thickness(3)});tip.Content=strip;
   }catch{tip.Content=db.Item(id).Name();}
  };
  tip.Closed+=(_,_)=>{token?.Cancel();tip.Content="正在加载预览…";};
 }
 void BoxSelect(WrapPanel panel){
  Point? origin=null;bool dragging=false;
  panel.PreviewMouseLeftButtonDown+=(_,e)=>origin=Keyboard.Modifiers==ModifierKeys.None&&view!=5&&CanDragFrom(e.OriginalSource as DependencyObject,panel)?e.GetPosition(panel):null;
  panel.MouseLeave+=(_,_)=>{if(!panel.IsMouseCaptureWithin)origin=null;};
  panel.LostMouseCapture+=(_,e)=>{
   if(!dragging||e.OriginalSource!=panel)return;
   dragging=false;origin=null;
   foreach(var b in choices.Values)if(b.Tag is Border box&&box.Parent==panel)box.Opacity=1;
  };
  panel.PreviewMouseMove+=(_,e)=>{
   if(origin==null||e.LeftButton!=MouseButtonState.Pressed)return;
   var pt=e.GetPosition(panel);if(!dragging&&(pt-origin.Value).Length<10)return;
   if(!dragging&&!(dragging=panel.CaptureMouse())){origin=null;return;}
   var area=new Rect(origin.Value,pt);
   foreach(var (id,b) in choices)if(b.Tag is Border box&&box.Parent==panel)box.Opacity=area.IntersectsWith(new Rect(box.TranslatePoint(new(),panel),box.RenderSize))?.55:1;
  };
  panel.PreviewMouseLeftButtonUp+=(_,e)=>{
   origin=null;if(!dragging)return;
   e.Handled=true;dragging=false;panel.ReleaseMouseCapture();
   foreach(var (id,b) in choices)if(b.Tag is Border box&&box.Opacity<1){box.Opacity=1;if(Free(id)&&!db.Pick.Contains(id))db.Pick.Add(id);}
   Changed();
  };
 }
}
