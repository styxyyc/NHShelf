#nullable disable
namespace NativeShelf.Bookshelf;

using System.IO.Compression;
internal partial class Shelf{
 internal async Task CheckPreviewZoom(){
  var id=Journey.Current;
  ShowBook(new Manga{Id=id,Title="Test gallery",Cover="galleries/777/thumb.png",Thumbs=Enumerable.Range(1,39).Select(i=>$"galleries/777/{i}t.png").ToArray()});
  for(int n=0;n<100&&(preview==null||preview.Busy||drawer.Children.OfType<Canvas>().FirstOrDefault()?.Children.Count==0);n++)await Task.Delay(25);
  var pages=drawer.Children.OfType<Canvas>().Single();
  var first=(Grid)((StackPanel)pages.Children[0]).Children[0];
  var firstImage=((Image)first.Children[0]).Source;
  Assert(firstImage!=null,"zoom source ready");
  bool clicked=false,escaped=false;
  _=Dispatcher.InvokeAsync(()=>{
   var win=host.OwnedWindows.OfType<Window>().FirstOrDefault();
   if(win==null)return;
   try{
    clicked=win.Title=="第 1 页"&&win.Content is Image img&&img.Source==firstImage;
    win.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
    escaped=!win.IsVisible;
   }finally{if(win.IsVisible)win.Close();}
  },System.Windows.Threading.DispatcherPriority.Background);
  first.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=MouseLeftButtonUpEvent});
  Assert(clicked&&escaped&&shade.IsVisible,"open preview and return via Esc");
  ClosePane();Assert(Journey.Current==id,"stay on offer");
 }
 void CheckPreviews(string dir){
  var surface=(FrameworkElement)Content;
  void Layout(int w=1120,int h=738){
   surface.Measure(new Size(w,h));surface.Arrange(new Rect(0,0,w,h));surface.UpdateLayout();
  }
  Canvas Strip()=>drawer.Children.OfType<Canvas>().Single();
  IEnumerable<StackPanel> Tiles()=>Strip().Children.OfType<StackPanel>();
  Image Photo(StackPanel p)=>(Image)((Grid)p.Children[0]).Children[0];
  void Ready(int page,int w=1120,int h=738){
   Pump(()=>{
    Layout(w,h);
    return preview!=null&&!preview.Busy&&Tiles().Any(t=>(int)t.Tag==page-1&&Photo(t).Source!=null);
   });
   Assert(Tiles().Count()<=18&&Tiles().All(t=>Photo(t).Source!=null),"preview window");
  }
  var book=db.Item(1);
  ShowBook(book);Ready(1);
  Assert(Tiles().Count()==6&&previewTop.Visibility==Visibility.Collapsed,"nearby thumbnails");
  Shot(Path.Combine(dir,"details.png"));
  void Wheel(){
   var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.MouseWheelEvent};
   Photo(Tiles().First()).RaiseEvent(e);Layout();
   Assert(e.Handled&&drawerScroll.VerticalOffset>0,"wheel over preview");
  }
  Wheel();drawerScroll.ScrollToEnd();Ready(6);
  Assert(drawerScroll.VerticalOffset>0&&drawerScroll.VerticalOffset==drawerScroll.ScrollableHeight,"last preview visible");
  ClosePane();Assert(preview==null,"preview cleanup");
  var longBook=new Manga{Id=2,Title="山海纪行    ·    长篇合集",Pages=1201,Cover=book.Cover,Tags=book.Tags,
   Thumbs=Enumerable.Range(0,1201).Select(i=>book.Thumbs[i%6]).ToArray()};
  ShowBook(longBook);Ready(1);var old=Photo(Tiles().First());
  Assert(drawerScroll.VerticalOffset==0&&drawerScroll.ScrollableHeight>100000,"full scroll extent");
  drawerScroll.ScrollToEnd();Ready(1201);
  Assert(old.Source==null&&previewTop.Visibility==Visibility.Visible&&Tiles().All(t=>(int)t.Tag>1180),"release offscreen pages");
  drawerScroll.ScrollToVerticalOffset(drawerScroll.ScrollableHeight/2);Ready(601);
  Assert(Tiles().All(t=>Math.Abs((int)t.Tag-600)<14),"middle preview");
  Shot(Path.Combine(dir,"details-scroll.png"));
  drawerScroll.ScrollToEnd();Ready(1201,900,580);Click(previewTop);Ready(1,900,580);
  Assert(drawerScroll.VerticalOffset==0,"back to top");
  ClosePane();
  string cbz=Path.Combine(home,"3001 - preview.cbz");
  using(var z=ZipFile.Open(cbz,ZipArchiveMode.Create)){
   foreach(int n in new[]{10,1,4,6,5,3,2})
    z.CreateEntryFromFile(Path.Combine(home,"thumbs",n+"-thumb.webp"),"page"+n+".webp");
   z.CreateEntry("ComicInfo.xml");
  }
  using(var zip=ZipFile.OpenRead(cbz))Assert(OrderedPages(zip).Select(e=>e.Name).SequenceEqual(new[]{"page1.webp","page2.webp","page3.webp","page4.webp","page5.webp","page6.webp","page10.webp"}),"CBZ numeric order");
  files[3001]=cbz;ShowBook(new Manga{Id=3001,Title="本地预览"});Ready(1);drawerScroll.ScrollToEnd();Ready(7);
  var local=preview;ClosePane();Pump(()=>!local.Busy);
  using(File.Open(cbz,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
  files.Remove(3001);File.Delete(cbz);
  Pump(()=>front.IsCompleted);
 }
}
