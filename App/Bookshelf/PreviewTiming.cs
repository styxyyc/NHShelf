#nullable disable
namespace NativeShelf.Bookshelf;

internal partial class Shelf{
 static void VerifyPreviewSpeed(string dir,string root){
  string home=Path.Combine(root,"speed44");var data=File.ReadAllBytes(Path.Combine(root,"thumbs","1-thumb.webp"));
  var net=new InteractiveFixture(data);var s=new Shelf(home,net);s.engine.Gap=4;s.db.AutoCache=false;
  var m=new Manga{Id=5010,Title="山间小镇的周末",Pages=6,Cover="galleries/5010/thumb.webp",
   Thumbs=Enumerable.Range(1,6).Select(n=>"galleries/5010/"+n+"t.webp").ToArray()};
  s.db.Items[m.Id]=m;Directory.CreateDirectory(Path.Combine(home,"thumbs"));File.WriteAllBytes(Engine.CachePath(home,m.Cover),data);
  void Layout(){var surface=(FrameworkElement)s.Content;surface.Measure(new Size(1120,738));surface.Arrange(new Rect(0,0,1120,738));surface.UpdateLayout();}
  bool Complete()=>s.preview!=null&&!s.preview.Busy&&Visuals<Image>(s.drawer.Children.OfType<Canvas>().Single()).Count(i=>i.Source!=null)==6;
  var watch=Stopwatch.StartNew();s.ShowBook(m);Layout();Pump(Complete);
  var cold=watch.ElapsedMilliseconds;int decodes=s.engine.Decodes;
  Assert(net.Media.SequenceEqual(m.Thumbs)&&net.Peak==1&&cold>=1450&&cold<4800,"preview pacing "+cold+"ms "+net.Media.Count);
  s.ClosePane();watch.Restart();s.ShowBook(m);Layout();Pump(Complete);var warm=watch.ElapsedMilliseconds;
  Assert(s.engine.Decodes==decodes&&net.Media.Count==6,"instant cached preview");
  File.WriteAllText(Path.Combine(dir,"preview-times.txt"),$"6 previews · cold {cold} ms · warm {warm} ms · total requests {net.Media.Count} · peak {net.Peak}");
  s.ClosePane();s.Close();
 }
}
