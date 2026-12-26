#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 void PreviewImport(int[] source){
  var ids=source.Distinct().ToArray();
  var selected=new HashSet<int>();
  int index=0;
  const int size=8;
  bool Available(int id)=>Free(id)&&!db.Pick.Contains(id);
  void Draw(){
   Pane("挑选作品");
   var ct=detail.Token;
   var batch=ids.Skip(index*size).Take(size).ToArray();
   var top=Add(drawer,new DockPanel{Margin=new Thickness(0,0,0,12)});
   Right(top,Btn(null,"取消本页",()=>{selected.ExceptWith(batch);Draw();}));
   Right(top,Btn(null,"全选本页",()=>{selected.UnionWith(batch.Where(Available));Draw();}));
   Txt(top,$"共 {ids.Length} 本    ·    已自动去重",14,ink,true);
   var grid=Add(drawer,new UniformGrid{Columns=2});
   var pics=new List<(int id,Image img,TextBlock title,TextBlock info)>();
   var accept=Btn(drawerActions,"",()=>{
    var add=ids.Where(i=>selected.Contains(i)&&Available(i)).ToArray();
    if(add.Length==0)return;
    db.Retired.ExceptWith(add);db.Pick.AddRange(add);Save();Go(3);
    Note($"已加入 {add.Length} 本。确认后再加入下载队列。");
   },true);
   void Update(){accept.Content=$"加入已选  ({selected.Count})";accept.IsEnabled=selected.Count>0;}
   Update();
   foreach(int id in batch){
    var m=db.Item(id);
    var row=new DockPanel();
    var tile=Box(grid,row,9);tile.Margin=new Thickness(0,0,9,9);
    var check=Add(row,new CheckBox{IsChecked=selected.Contains(id),IsEnabled=Available(id),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,9,0),Tag=id});
    var img=Add(row,new Image{Width=59,Height=84,Stretch=Stretch.Uniform});
    var meta=Add(row,new StackPanel{Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center});
    var title=Txt(meta,m.Name(),13,ink,true);title.MaxHeight=38;title.TextTrimming=TextTrimming.CharacterEllipsis;
    var info=Txt(meta,"",12,muted,false,new Thickness(0,6,0,0));
    if(!Available(id))info.Text=files.ContainsKey(id)?"已下载":db.Pick.Contains(id)?"已选":"队列中";
    else info.Text="#"+id;
    pics.Add((id,img,title,info));
    void ToggleTile(){
     if(check.IsChecked==true)selected.Add(id);else selected.Remove(id);
     tile.Background=ColorOf(check.IsChecked==true?soft:dark?"#20232F":"#FFFFFF");
     tile.BorderBrush=ColorOf(check.IsChecked==true?accent:"#E3E6F0");Update();
    }
    check.Checked+=(_,_)=>ToggleTile();check.Unchecked+=(_,_)=>ToggleTile();ToggleTile();
    tile.Cursor=check.IsEnabled?Cursors.Hand:Cursors.Arrow;
    tile.MouseLeftButtonUp+=(_,_)=>{if(check.IsEnabled&&!check.IsMouseOver)check.IsChecked=check.IsChecked!=true;};
   }
   var pager=Row(drawer);pager.HorizontalAlignment=HorizontalAlignment.Center;
   Btn(pager,"上一页",()=>{index--;Draw();},false,index>0);
   Txt(pager,$"{index+1} / {(ids.Length+size-1)/size}",13,muted,false,new Thickness(9,0,16,0));
   Btn(pager,"下一页",()=>{index++;Draw();},false,(index+1)*size<ids.Length);
   Txt(drawer,"勾选会跨页保留。仅加入已选清单，确认入队后才会下载。",12,muted,false,new Thickness(0,12,0,0));
   async Task Load(){
    foreach(var (id,img,title,info) in pics.OrderByDescending(p=>Engine.Cached(home,db.Item(p.id).Cover))){
     if(ct.IsCancellationRequested)return;
     var m=db.Item(id);
     try{
      bool offline=Settings.Offline||!db.Covers||db.Retired.Contains(id);
      if(!offline&&!Disabled(Feature.Metadata)&&m.Cover==""&&!files.ContainsKey(id)){
       using var contact=NetworkScope.Enter(Feature.Metadata);await engine.Detail(db,id,ct);
      }
      ct.ThrowIfCancellationRequested();title.Text=m.Name();title.ToolTip=m.Name();
      if(Available(id)&&m.Pages>0)info.Text=$"#{id}  ·  {m.Pages} 页";
      if(files.TryGetValue(id,out var path))img.Source=await Task.Run(()=>LocalPic(path,0,180),ct);
      else if(m.Cover!="")img.Source=await engine.Picture(home,m.Cover,180,ct,offline||Disabled(Feature.Pictures));
     }catch(OperationCanceledException){return;}
      catch(Exception ex){title.ToolTip=ex.Message;if(ex is Halt){Note(ex.Message);return;}}
    }
   }
   reading=Load();
  }
  Draw();
 }
 void HistoryPage(){
  var records=CompletedRows().ToList();
  Btn(tools,"打开目录",OpenDir);
  if(records.Count==0){Empty("暂无下载记录","完成下载后，可在这里查看下载方式、时间和文件大小。","查看下载队列",()=>Go(4));return;}
  Btn(tools,db.Naming.HistoryByName?"按完成时间":"按文件名",()=>{db.Naming.HistoryByName=!db.Naming.HistoryByName;page=1;SaveChanges();Render();});
  var wrap=Add(filters,new Grid());
  var search=Add(wrap,new TextBox{Text=query,ToolTip="按标题或编号查找"});
  var hint=Txt(wrap,"搜索下载记录中的标题或编号",13,muted,false,new Thickness(12,0,0,0));hint.IsHitTestVisible=false;
  var count=Txt(filters,"",12,muted,false,new Thickness(0,8,0,12));
  void Draw(){
   body.Children.Clear();bar.Children.Clear();scroll.ScrollToTop();
   hint.Visibility=search.Text==""?Visibility.Visible:Visibility.Collapsed;
   var list=records.Where(h=>Path.GetFileName(h.Filename).Contains(query,StringComparison.OrdinalIgnoreCase)||db.Item(h.Id).Match(query)).ToList();
   count.Text=list.Count==0?"没有匹配的下载记录":$"共 {list.Count} 条    ·    "+(db.Naming.HistoryByName?"按文件名排列":"按时间倒序")+(records.Count>db.History.Count?"    ·    已有本地文件按修改时间显示":"");
   int pages=Math.Max(1,(list.Count+19)/20);page=Math.Clamp(page,1,pages);
   foreach(var h in list.Skip((page-1)*20).Take(20)){
    var row=new DockPanel();Box(body,row);
    bool exists=File.Exists(h.Filename)&&LocalBooks.Supported(h.Filename);
    Right(row,Btn(null,exists?"打开 "+Path.GetExtension(h.Filename)[1..].ToUpperInvariant():"文件已移走",()=>Open(h.Filename),false,exists));
    if(exists)Right(row,Btn(null,"文件位置",()=>NativeShelf.UI.FileLocation.Show(h.Filename,Note,true)));
    var meta=Add(row,new StackPanel());
    var title=Txt(meta,Path.GetFileNameWithoutExtension(h.Filename),14,ink,true);title.ToolTip=h.Filename;title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
    Txt(meta,$"{h.Time.LocalDateTime:yyyy-MM-dd  HH:mm}    ·    {h.Mode}    ·    {(h.Bytes<1048576?Math.Max(1,h.Bytes/1024)+" KB":$"{h.Bytes/1048576d:N2} MB")}",12,muted,false,new Thickness(0,5,0,0));
   }
   if(pages>1){
    var group=Row(bar);group.HorizontalAlignment=HorizontalAlignment.Center;
    Btn(group,"上一页",()=>{page--;Draw();},false,page>1);
    Txt(group,$"{page} / {pages}",13,muted,false,new Thickness(9,0,16,0));
    Btn(group,"下一页",()=>{page++;Draw();},false,page<pages);
   }
  }
  search.TextChanged+=(_,_)=>{query=search.Text.Trim();page=1;Draw();};Draw();
 }
}
