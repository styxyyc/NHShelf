#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 Image exploreCover;
 TextBlock metaSpacer;
 void FitExploreCover(){
  if(view!=ExploreView||exploreCover==null||scroll.ActualHeight<1)return;
  if(host==null)exploreCover.Height=Math.Clamp(scroll.ActualHeight-108,260,420);
  else {
   bool generous=scroll.ActualHeight>375;
   if(metaSpacer!=null)metaSpacer.Visibility=generous?Visibility.Visible:Visibility.Collapsed;
   double height=Math.Clamp(Math.Min(scroll.ActualHeight-(generous?95:65),scroll.ActualWidth*.415),210,478);
   exploreCover.Height=height;
   if(exploreCover.Parent is Grid art){art.Width=Math.Round(height*.715);art.Height=height;}
  }
 }
 static string Highlight=>dark?"#BCABFF":"#6141C6";
 static void SingleLine(TextBlock t){
  t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=t.Text;
 }
 static void Chip(Panel p,string text){
  var label=Txt(null,text,12,Highlight,true);SingleLine(label);label.MaxWidth=182;
  Add(p,new Border{Child=label,CornerRadius=new CornerRadius(6),Background=ColorOf(soft),Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,0,7,6)});
 }
 void DrawOffer(Trail trail){
  var offer=trail.List[trail.Position];var m=db.Item(offer.Id);
  int id=m.Id;
  var layout=new Grid();Box(body,layout,18);
  layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.33,GridUnitType.Star),MaxWidth=302,MinWidth=188});
  layout.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(.67,GridUnitType.Star)});
  var left=Add(layout,new Grid{Background=ColorOf("#E9EBF5"),MinHeight=268,Cursor=Cursors.Hand,ToolTip="查看详情与内页预览"});
  left.MouseLeftButtonUp+=(_,_)=>ShowBook(m);
  var placeholder=Txt(left,db.Covers?"正在读取封面…":"封面缓存已关闭",13,muted);placeholder.TextAlignment=TextAlignment.Center;
  var image=Add(left,new Image{Stretch=Stretch.Uniform,Height=354,VerticalAlignment=VerticalAlignment.Center});
  exploreCover=image;FitExploreCover();
  var right=Add(layout,new StackPanel{Margin=new Thickness(23,4,0,0),VerticalAlignment=VerticalAlignment.Center});Grid.SetColumn(right,1);
  var top=Add(right,new DockPanel{Margin=new Thickness(0,0,0,10)});
  var order=Txt(null,$"{trail.Position+1:00}  /  {trail.List.Count:00}",14,Highlight,true);Right(top,order);
  SingleLine(Txt(top,$"#{id}"+(m.Pages>0?$"     ·     {m.Pages} 页":"")+(m.Likes>0?$"     ·     ♥ {m.Likes:N0}":"")+
   (m.Tag("language")!=""?"     ·     "+m.Tag("language"):""),13,muted));
  var title=Txt(right,m.Name(),20,ink,true);title.ToolTip=m.Name();title.LineHeight=28;title.MaxHeight=84;title.TextTrimming=TextTrimming.CharacterEllipsis;
  title.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
  var creators=string.Join("    ·    ",new[]{("作者","artist"),("社团","group"),("原作","parody")}.Where(t=>m.Tag(t.Item2)!="").Select(t=>t.Item1+"  "+m.Tag(t.Item2)));
  if(creators!="")SingleLine(Txt(right,creators,13,muted,false,new Thickness(0,7,0,0)));
  var tags=Add(right,new WrapPanel{Margin=new Thickness(0,14,0,4),MaxHeight=68,ClipToBounds=true});
  foreach(string tag in m.Tags.GetValueOrDefault("character",[]).Take(2).Concat(m.Tags.GetValueOrDefault("tag",[])).Take(7))Chip(tags,tag);
  var whyBox=new StackPanel();
  Add(right,new Border{Child=whyBox,Background=ColorOf(dark?"#292B3E":"#F5F3FF"),Padding=new Thickness(14,10,14,11),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,3,0,13)});
  var reasonLine=Add(whyBox,new DockPanel());
  EditionSkip suggestion=null;
  var compare=Btn(null,"与收藏对照",()=>{if(suggestion!=null)CompareEdition(suggestion,-1);});
  compare.Padding=new Thickness(8,2,8,2);compare.Margin=new Thickness(0);compare.FontSize=12;compare.Visibility=Visibility.Collapsed;
  Right(reasonLine,compare);Txt(reasonLine,"推荐理由",12,Highlight,true);
  var why=Txt(whyBox,string.Join("    /    ",offer.Why),13,ink,false,new Thickness(0,4,0,0));why.ToolTip=why.Text;why.MaxHeight=42;why.TextTrimming=TextTrimming.CharacterEllipsis;
  var actions=Add(right,new WrapPanel());
  Btn(actions,LastRead(id)>0?"继续阅读":"在线阅读",()=>OpenOnline(id,true),true);
  Btn(actions,"查看详情",()=>ShowBook(m));
  var select=Btn(actions,"",()=>{Toggle(id);Render();});StyleChoice(select,id);
  bool saved=IsSaved(id);
  var favorite=offerHeart=Btn(actions,saved?CancelFavorite:"收藏到官网",()=>SetFavorite(id,!saved),false,!EditingFavorite(id)&&key!=""&&FavoriteUnavailable==null);
  if(saved){favorite.Background=favorite.BorderBrush=ColorOf(soft);favorite.Foreground=ColorOf(Highlight);}
  favorite.ToolTip=FavoriteUnavailable??(key==""?"请先在设置中保存 API Key":saved?"从官网收藏夹中移除，保留当前作品的位置":"收藏成功后，同时勾选「多推这类」");
  ToolTipService.SetShowOnDisabled(favorite,true);
  foreach(Button b in actions.Children.OfType<Button>()){b.Padding=new Thickness(12,8,12,8);b.Margin=new Thickness(0,0,7,6);}
  // The footer stays fixed even on a small screen or with a very long title.
  var meter=Add(body,new UniformGrid{Rows=1,Columns=trail.List.Count,Height=6,Margin=new Thickness(0,7,0,8)});
  for(int i=0;i<trail.List.Count;i++){
   int n=i;bool visited=(Reviewing||i<=trail.Furthest)&&!Unavailable(trail,i);
   var step=Add(meter,new Border{Background=ColorOf(i==trail.Position?accent:i<=trail.Furthest?"#9987EA":"#E3E6F0"),CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,4,0)});
   if(visited){step.ToolTip="回看第 "+(i+1)+" 本";step.Cursor=Cursors.Hand;step.MouseLeftButtonUp+=(_,_)=>{trail.Position=n;db.SaveExplore(home);Render();};}
  }
  bool liked=Picks.Votes.GetValueOrDefault(id)?.Value==1;
  var next=Btn(null,trail.Position==trail.List.Count-1&&(!Filling||trail.List.Count>=Picks.Size)?(Reviewing?"完成回看  ✓":"完成探索  ✓"):"下一本  →",()=>MoveOffer(1),true);
  next.MinWidth=126;next.Margin=new Thickness(0);Right(bar,next);next.ToolTip="→  下一本，不影响偏好";
  Btn(bar,"←  上一本",()=>MoveOffer(-1),false,BackIndex(trail)>=0);
  var feel=Row(bar);feel.HorizontalAlignment=HorizontalAlignment.Center;
  Btn(feel,liked?"✓  已喜欢":"♡  多推这类",()=>Vote(1),liked).ToolTip="仅在本机影响推荐，重复点击可撤回";
  bool edition=Picks.OtherEditions.ContainsKey(id);
  if(!saved||edition){
   var duplicate=Btn(feel,edition?"✓  已藏同作":"已收藏其他版本",()=>ToggleEdition(id),edition);
   duplicate.ToolTip=edition?"撤销同作标记，保留此前手动点过的喜欢":"这本换过名字或版本。我已经收藏过同一作品。联动「多推这类」，以后不再推荐此编号，不改动官网收藏。";
  }
  Btn(feel,"不感兴趣",()=>Vote(-1)).ToolTip="不再推荐这本，并减少相似作品。可在探索记录中恢复";
  if(trail.Position>0&&Picks.Hidden(trail.List[trail.Position-1].Id)){
   int prev=trail.List[trail.Position-1].Id;
   Btn(feel,"撤销",()=>{UndoVote(prev);MoveOffer(-1);});
  }
  string hint=$"第 {trail.Round+1} 轮    ·    从 {trail.Pool} 本候选中推荐";
  if(!Reviewing&&trail.FilteredEditions>0)hint+=$"    ·    自动跳过 {trail.FilteredEditions} 本同作";
  if(Reviewing)hint="回看时可点进度条跳转，当前队列的位置会保留";
  if(Filling)hint+="    ·    正在补充榜单，已看顺序不变";
  if(trail.Status!="")hint+="    ·    "+trail.Status;
  if(db.WebChanged||db.CursorState!=null)hint+="    ·    收藏待同步";
  else if(db.Favorites.Count==0&&!trail.Status.Contains("暂无收藏"))hint+="    ·    同步后可过滤已有收藏";
  var caption=Txt(body,hint,12,muted,false,new Thickness(0,2,0,0));SingleLine(caption);
  if(!Reviewing&&trail.FilteredEditions>0){
   caption.Cursor=Cursors.Hand;caption.ToolTip=hint+"\n点击查看自动去重记录";
   caption.MouseLeftButtonUp+=(_,_)=>ExploreHistory(4);
  }
  paint=new();
  if(db.Covers&&shade.Visibility!=Visibility.Visible)front=ExploreCovers(trail,image,placeholder,paint.Token,match=>{
   suggestion=match;compare.ToolTip=match.Reason;compare.Visibility=Visibility.Visible;
  });
 }
 void FinishTrail(Trail t){
  var group=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(18,38,18,32)};
  Box(body,group,24);
  var ids=t.List.Select(x=>x.Id).ToArray();
  var n=ids.Count(Picks.Seen.ContainsKey);
  Txt(group,"✓",36,Highlight,true).TextAlignment=TextAlignment.Center;
  Txt(group,Reviewing?"上一队列已看完":"本轮探索完成",23,ink,true,new Thickness(0,10,0,12)).TextAlignment=TextAlignment.Center;
  Txt(group,$"查看 {n} 本   ·   喜欢 {ids.Count(i=>Picks.Votes.GetValueOrDefault(i)?.Value==1)} 本   ·   已选 {ids.Count(db.Pick.Contains)} 本   ·   收藏 {ids.Count(db.Favorites.Contains)} 本",14,muted).TextAlignment=TextAlignment.Center;
  Txt(group,Reviewing?"返回当前队列后，可从原来的位置继续。":"下一轮会避开最近 14 天展示过的作品。",13,muted,false,new Thickness(0,8,0,20)).TextAlignment=TextAlignment.Center;
  var buttons=Row(group);buttons.HorizontalAlignment=HorizontalAlignment.Center;
  Btn(buttons,"回看上一本",()=>MoveOffer(-1),false,BackIndex(t)>=0);
  if(Reviewing){
   Btn(buttons,"从头回看",()=>{t.Position=0;PrepareOffer(t,true);Render();});
   Btn(buttons,"返回当前队列",TogglePrevious,true);
   return;
  }
  Btn(buttons,"重新生成队列",NewTrail,true);
  if(db.Pick.Count>0)Btn(buttons,"查看已选",()=>Go(3));
  if(ids.Any(id=>Picks.Votes.GetValueOrDefault(id)?.Value==1))Btn(buttons,"查看喜欢",()=>ExploreHistory(1));
  if(ids.Length>0&&Picks.Hidden(ids[^1]))Btn(buttons,"撤销不感兴趣",()=>{UndoVote(ids[^1]);MoveOffer(-1);});
 }
 void ChooseSource(){
  Pane("以哪本作品为起点？");
  Txt(drawer,"输入编号或作品链接，也可以直接选择近期阅读。",13,muted);
  var top=Add(drawer,new DockPanel{Margin=new Thickness(0,12,0,8)});
  var input=new TextBox{Margin=new Thickness(0,0,8,0)};
  var msg=Txt(null,"",12,"#AD3245");
  void Choose(){
   int[] ids=Engine.Parse(input.Text).ToArray();
   if(ids.Length!=1){msg.Text="请填写一个有效的作品编号或链接。";return;}
   Similar(ids[0]);
  }
  Right(top,Btn(null,"找相似",Choose,true));Add(top,input);Add(drawer,msg);
  input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Choose();}};input.Focus();
  var list=db.Visits.Where(v=>v.Page>0).Concat(db.Visits.Where(v=>v.Page==0)).Select(v=>v.Id).Prepend(RecentSource()).Where(id=>id>0&&!LocalBooks.Independent(id)).Distinct().Take(20);
  foreach(int id in list){
   var item=db.Items.GetValueOrDefault(id);var row=Add(drawer,new DockPanel{Margin=new Thickness(0,12,0,0)});
   Right(row,Btn(null,id==Picks.Source?"当前起点":"使用这本",()=>Similar(id),false,id!=Picks.Source));
   var col=Add(row,new StackPanel());SingleLine(Txt(col,item?.Name()??"#"+id,14,ink,true));
   SingleLine(Txt(col,"#"+id+(LastRead(id)>0?"    ·    读至第 "+LastRead(id)+" 页":""),12,muted));
  }
 }
 void ExploreHistory(int section=0,int start=0){
  Pane("探索记录");
  var tabs=Add(drawer,new WrapPanel{Margin=new Thickness(0,2,0,12)});
  var items=Add(drawer,new StackPanel());
  void Paint(){
   drawerScroll.ScrollToTop();items.Children.Clear();tabs.Children.Clear();drawerActions.Children.Clear();
   string[] labels=["近 14 天","喜欢","不感兴趣","已藏同作","自动去重"];
   for(int i=0;i<labels.Length;i++){
    int index=i;Btn(tabs,labels[i],()=>{section=index;start=0;Paint();},section==index);
   }
   if(section==4){EditionReview(items,start,n=>{start=n;Paint();});return;}
   var ids=section==0?Picks.Seen.Reverse().Where(g=>Today.DayNumber-g.Value.DayNumber<14&&!Picks.Hidden(g.Key)).OrderByDescending(g=>g.Value).Select(g=>g.Key).ToArray():
    section==3?Picks.OtherEditions.OrderByDescending(x=>x.Value.At).Select(x=>x.Key).ToArray():
    Picks.Votes.Where(kv=>kv.Value.Value==(section==1?1:-1)).OrderByDescending(kv=>kv.Value.At).Select(kv=>kv.Key).ToArray();
   if(ids.Length==0){Txt(items,"暂无记录",14,muted,false,new Thickness(0,16,0,0));return;}
   start=Math.Clamp(start,0,(ids.Length-1)/10*10);
   foreach(int id in ids.Skip(start).Take(10)){
    var row=Add(items,new DockPanel{Margin=new Thickness(0,6,0,6)});
    var book=db.Items.GetValueOrDefault(id);
    if(section==3)Right(row,Btn(null,"撤销标记",()=>{ToggleEdition(id,true);Paint();}));
    else if(Picks.Votes.ContainsKey(id))Right(row,Btn(null,"撤销反馈",()=>{UndoVote(id);Paint();}));
    if(section!=2&&book!=null){
     var b=Btn(null,"",()=>{Toggle(id);Paint();});StyleChoice(b,id);Right(row,b);
     Right(row,Btn(null,"详情",()=>ShowBook(book)));
    }
    var title=Add(row,new StackPanel{Margin=new Thickness(0,0,10,0)});
    SingleLine(Txt(title,book?.Name()??"作品 #"+id,14,ink,true));
    var label=section==3?"已收藏其他版本  ·  "+Picks.OtherEditions[id].At.LocalDateTime.ToString("MM-dd HH:mm"):
     Picks.Votes.TryGetValue(id,out var v)?(v.Value==1?"喜欢":"不感兴趣")+"  ·  "+v.At.LocalDateTime.ToString("MM-dd HH:mm"):Picks.Seen[id].ToString("MM-dd");
    SingleLine(Txt(title,"#"+id+"   ·   "+label,12,muted));
   }
   Btn(drawerActions,"上一页",()=>{start-=10;Paint();},false,start>0);
   Txt(drawerActions,$"{start/10+1} / {(ids.Length+9)/10}",13,muted,false,new Thickness(3,0,10,0));
   Btn(drawerActions,"下一页",()=>{start+=10;Paint();},false,start+10<ids.Length);
  }
  Paint();
 }
 void ExploreSettings(){
  Pane("推荐偏好");
  Txt(drawer,"调整推荐范围",16,ink,true);
  var line=Add(drawer,new WrapPanel{Margin=new Thickness(0,12,0,8)});
  int size=Picks.Size,lang=Picks.Language;
  Combo(line,["每轮 6 本","每轮 12 本","每轮 20 本"],size==6?0:size==20?2:1,i=>size=new[]{6,12,20}[i]);
  Combo(line,["自动偏好语言","仅中文","仅日文","仅英文","全部语言"],lang,i=>lang=i);
  var value=Txt(drawer,"",13,ink,true,new Thickness(0,16,0,8));
  var slider=Add(drawer,new Slider{Minimum=0,Maximum=50,Value=Picks.Variety,TickFrequency=1,IsSnapToTickEnabled=true});
  void SliderLabel()=>value.Text=$"探索比例   {(int)slider.Value}%";
  slider.ValueChanged+=(_,_)=>SliderLabel();SliderLabel();
  Txt(drawer,"调高后会优先探索新作者，降低重复题材的排序。候选不足时仍能查看同一作者的其他作品。",12,muted,false,new Thickness(0,3,0,14));
  var dedup=Add(drawer,new CheckBox{Content="自动跳过已收藏作品的其他版本",IsChecked=Picks.FilterEditions,Margin=new Thickness(0,3,0,5)});
  Txt(drawer,"核对原题、署名、分卷、页数和已有图片。同作者或题材相近的新作仍会推荐。可在「探索记录 → 自动去重」中对照并恢复。",12,muted,false,new Thickness(0,0,0,14));
  var exclude=ExclusionPicker();
  var readingPref=Add(drawer,new CheckBox{Content="用近期阅读进度调整推荐",IsChecked=Picks.UseReading,Margin=new Thickness(0,18,0,14)});
  Txt(drawer,"推荐如何计算",16,ink,true,new Thickness(0,8,0,10));
  var table=Add(drawer,new UniformGrid{Columns=4,Rows=9});
  foreach(string name in (string[])["基础权重",..feedNames])Txt(table,name,13,Highlight,true,new Thickness(0,2,0,4));
  for(int i=0;i<8;i++){
   Txt(table,DiscoveryRanker.Names[i],13,ink,false,new Thickness(0,2,0,2));
   foreach(var row in DiscoveryRanker.Weights)Txt(table,row[i]+"%",13,muted);
  }
  Txt(drawer,"上表是各模式的初始权重。每日推荐会降低重复上榜的加分。根据收藏会穿插熟悉的作者和新题材，比例随近期收藏变化。当前阅读优先找与起点具体相似的作品。",12,muted,false,new Thickness(0,12,0,9));
  Txt(drawer,"阅读进度、喜欢和不感兴趣会调整后续排序。点「下一本」只记为看过。缺失的热度以候选中位数估算。",12,muted,false,new Thickness(0,0,0,9));
  Txt(drawer,"偏好记录保留在本机。获取候选时会向站点请求榜单、标签编号或相关作品，不发送整份书库。",12,muted);
  Txt(drawer,"在「探索记录」中可以找回看过的作品，并撤销喜欢和不感兴趣。",12,muted,false,new Thickness(0,8,0,0));
  Btn(drawerActions,"恢复默认",()=>{slider.Value=20;dedup.IsChecked=true;exclude.Reset();readingPref.IsChecked=true;var fields=line.Children.OfType<ComboBox>().ToArray();fields[0].SelectedIndex=1;fields[1].SelectedIndex=0;});
  Btn(drawerActions,"保存偏好",()=>{
   bool changed=Picks.FilterEditions!=(dedup.IsChecked==true)||size!=Picks.Size||lang!=Picks.Language||!exclude.Keys.SetEquals(Picks.ExclusionSet())||
     (int)slider.Value!=Picks.Variety||Picks.UseReading!=(readingPref.IsChecked==true);
   if(changed){
    StopExplore();Picks.FilterEditions=dedup.IsChecked==true;Picks.Size=size;Picks.Language=lang;Picks.Variety=(int)slider.Value;Picks.SetExclusions(exclude.Keys);
    Picks.UseReading=readingPref.IsChecked==true;reviewPrevious=false;Picks.ChangePreferences();Save();
   }
   ClosePane();exploreError="";Render();
  },true).ToolTip="更改偏好后重新生成队列，保留历史和反馈";
 }
}
