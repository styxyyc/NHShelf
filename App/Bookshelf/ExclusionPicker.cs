#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 static IEnumerable<T> Visuals<T>(DependencyObject root) where T:DependencyObject{
  for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
   var child=VisualTreeHelper.GetChild(root,i);
   if(child is T t)yield return t;
   foreach(var descendant in Visuals<T>(child))yield return descendant;
  }
 }
 sealed class ExclusionChoice(string key,string caption,HashSet<string> selected,Action changed){
  public string Key=>key;
  public string Caption=>caption;
  public bool Checked{
   get=>selected.Contains(key);
   set{if(value?selected.Add(key):selected.Remove(key))changed();}
  }
 }
 sealed record ExclusionRow(ExclusionChoice Left,ExclusionChoice Right){
  public Visibility RightVisible=>Right==null?Visibility.Hidden:Visibility.Visible;
 }
 // Build the selection entirely from known names. The optional search box
 // narrows the visible list only and never becomes an exclusion itself.
 Dictionary<string,(string type,string name,int count)> ExclusionTerms(HashSet<string> selected){
  var terms=new Dictionary<string,(string type,string name,int count)>(StringComparer.OrdinalIgnoreCase);
  void AddName(string type,string name,bool seen){
   if(string.IsNullOrWhiteSpace(name))return;
   string key=type==""?name:type+":"+name;
   terms[key]=(type,name,terms.GetValueOrDefault(key).count+(seen?1:0));
  }
  foreach(var tag in db.Labels.Values)AddName(tag.Type,tag.Name,false);
  foreach(var m in db.Items.Values)
   foreach(var (type,values) in m.Tags)foreach(var name in values)AddName(type,name,true);
  foreach(string key in selected.Where(k=>!terms.ContainsKey(k))){
   int pos=key.IndexOf(':');AddName(pos<0?"":key[..pos],pos<0?key:key[(pos+1)..],false);
  }
  return terms;
 }
 (HashSet<string> Keys,Action Reset) ExclusionPicker(){
  var selected=Picks.ExclusionSet();
  var terms=ExclusionTerms(selected);
  var names=new Dictionary<string,string>{{"tag","标签"},{"artist","作者"},{"character","角色"},{"parody","原作"},{"group","社团"},{"category","分类"},{"language","语言"},{"","不限类型"}};
  string Kind(string type)=>names.GetValueOrDefault(type,type);
  var ordered=terms.OrderByDescending(p=>p.Value.count).ThenBy(p=>p.Value.name,StringComparer.OrdinalIgnoreCase).ToArray();
  var heading=Add(drawer,new DockPanel{Margin=new Thickness(0,4,0,8)});
  var clear=new Button{Content="清空勾选"};
  clear.Padding=new Thickness(9,4,9,4);clear.Margin=new Thickness(0);Right(heading,clear);
  Txt(heading,"排除推荐",15,ink,true);
  var tabs=Add(drawer,new WrapPanel());
  var row=Add(drawer,new DockPanel{Margin=new Thickness(0,7,0,6)});
  var tally=Txt(null,"",12,muted,false,new Thickness(12,0,4,0));tally.Width=72;Right(row,tally);
  var field=Add(row,new Grid());
  var query=Add(field,new TextBox{Padding=new Thickness(9,5,9,5),ToolTip="只筛选下方名称，勾选后才生效"});
  var hint=Txt(field,"查找名称（可选）",12,muted,false,new Thickness(11,0,0,0));hint.IsHitTestVisible=false;
  var panel=Add(drawer,new Grid{Height=202});
  var list=Add(panel,new ListBox{Background=(Brush)Resources["Tile"],BorderBrush=(Brush)Resources["Edge"],
   Foreground=ColorOf(ink),HorizontalContentAlignment=HorizontalAlignment.Stretch,ItemTemplate=(DataTemplate)Resources["RuleRow"],
   ItemContainerStyle=(Style)Resources["RuleContainer"],Padding=new Thickness(0),Tag="exclusion-list"});
  ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
  ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Auto);
  list.PreviewMouseWheel+=(_,e)=>{
   var scroll=Visuals<ScrollViewer>(list).FirstOrDefault();
   if(scroll==null||e.Delta>0&&scroll.VerticalOffset>0||e.Delta<0&&scroll.VerticalOffset<scroll.ScrollableHeight)return;
   e.Handled=true;
   drawerScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta){RoutedEvent=Mouse.MouseWheelEvent});
  };
  VirtualizingPanel.SetIsVirtualizing(list,true);
  VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
  var empty=Txt(panel,"",13,muted);empty.HorizontalAlignment=HorizontalAlignment.Center;
  Txt(drawer,"勾选的名称将从新推荐中排除。列表来自已知作品和已缓存的标签。",12,muted,false,new Thickness(0,7,0,0));
  string category="tag";
  Button chosen=null;
  void Counts(){
   if(chosen!=null)chosen.Content=$"已勾选 {selected.Count}";
   clear.IsEnabled=selected.Count!=0;
  }
  void Update(){
   Counts();
   if(category=="chosen")Dispatcher.InvokeAsync(()=>{if(list.IsDescendantOf(drawer)&&category=="chosen")Paint();});
  }
  void Paint(){
   string filter=query.Text.Trim();
   hint.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
   var choices=ordered.Where(p=>category switch{
    "chosen"=>selected.Contains(p.Key),
    "other"=>!DiscoveryRanker.Types.Contains(p.Value.type),
    _=>category==p.Value.type
   }).Where(p=>filter==""||p.Value.name.Contains(filter,StringComparison.OrdinalIgnoreCase))
    .Select(p=>new ExclusionChoice(p.Key,(category is "chosen" or "other"?Kind(p.Value.type)+" · ":"")+p.Value.name,selected,Update)).ToArray();
   var rows=choices.Chunk(2).Select(x=>new ExclusionRow(x[0],x.ElementAtOrDefault(1))).ToList();
   list.ItemsSource=rows;
   if(rows.Count>0)list.ScrollIntoView(rows[0]);
   empty.Text=rows.Count>0?"":filter!=""?"没有匹配的名称":category=="chosen"?"暂时没有勾选项":"暂无可选名称，浏览作品或同步收藏后再试";
   empty.IsHitTestVisible=false;
   tally.Text=$"共 {choices.Length:N0} 项";Counts();
  }
  void Tabs(){
   tabs.Children.Clear();
   foreach(string type in new[]{"tag","artist","character","parody","group","other","chosen"}){
    if(type=="other"&&!terms.Values.Any(t=>!DiscoveryRanker.Types.Contains(t.type)))continue;
    var b=Btn(tabs,type=="other"?"其他":Kind(type),()=>{category=type;query.Text="";Tabs();Paint();},type==category);
    b.Padding=new Thickness(11,6,11,6);b.Margin=new Thickness(0,0,5,2);b.Tag=type;
    if(type=="chosen")chosen=b;
   }
   Counts();
  }
  clear.Click+=(_,_)=>{selected.Clear();Paint();};
  query.TextChanged+=(_,_)=>Paint();
  Tabs();Paint();
  return (selected,()=>{selected.Clear();query.Text="";category="tag";Tabs();Paint();});
 }
}
