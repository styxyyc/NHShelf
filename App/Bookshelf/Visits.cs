#nullable disable
namespace NativeShelf.Bookshelf;

partial class Engine{
 public BitmapSource Memory(string home,string path){
  string f=CachePath(home,path);
  return bitmaps.TryGetValue((f,360),out var item)||bitmaps.TryGetValue((f,720),out item)?item.bmp:null;
 }
}
internal partial class Shelf{
 static string ImagePath(Uri uri){
  if(uri==null||uri.Scheme!="https"||!Regex.IsMatch(uri.Host,@"^t\d*\.nhentai\.net$"))return "";
  string path=uri.AbsolutePath.TrimStart('/');
  return Regex.IsMatch(path,@"^galleries/\d+/(?:cover|thumb|\d+t)\.(?:webp|jpg|jpeg|png|gif|avif)(?:\.webp)?$",RegexOptions.IgnoreCase)?path:"";
 }
 string PickOnline(int id,string name,string image){
  if(id<=0)return "Invalid gallery ID";
  if(!Free(id))return files.ContainsKey(id)?"Downloaded":"Queued";
  if(db.Pick.Contains(id))return "Already selected";
  var m=db.Item(id);
  if(m.Title==""&&!string.IsNullOrWhiteSpace(name))m.Title=name;
  if(m.Cover==""&&Uri.TryCreate(image,UriKind.Absolute,out var uri))m.Cover=ImagePath(uri);
  db.Pick.Add(id);db.Retired.Remove(id);Save();Nav();UpdateReview();KickCache();
  if(choices.TryGetValue(id,out var b))StyleChoice(b,id);
  if(view==3)Results();
  return "Added #"+id+" to selection";
 }
 void RecordVisit(int id,int p,int total,string title,string image){
  if(shutting)return;
  dirtyBooks.Add(id);
  if(p>0&&!LocalBooks.Independent(id)&&host?.PreviewingQueue!=true)fromReader=id;
  var old=db.Visits.FirstOrDefault(x=>x.Id==id);
  var m=db.Item(id);if(m.Title=="")m.Title=title;
  if(m.Cover==""&&Uri.TryCreate(image,UriKind.Absolute,out var u))m.Cover=ImagePath(u);
  if(total>0)m.Pages=total;
  if(old!=null&&old==db.Visits.FirstOrDefault()&&(p==0||old.Page==p)&&old.Total==m.Pages)return;
  db.Visits.RemoveAll(x=>x.Id==id);db.Visits.Insert(0,NativeShelf.Bookshelf.Visit.Next(old,id,p,m.Pages,DateTime.Now));
  visitTimer.Stop();visitTimer.Start();
 }
 readonly System.Windows.Threading.DispatcherTimer visitTimer=new(){Interval=TimeSpan.FromMilliseconds(900)};
 void ClearVisits(){
  if(MessageBox.Show("清除所有浏览历史和阅读进度？","浏览历史",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
  ForgetHistory();Render();
 }
 int LastRead(int id)=>db.Visits.FirstOrDefault(x=>x.Id==id)?.Page??0;
 string Markers(int id){
  var last=LastRead(id);return string.Join("  ",new[]{db.Favorites.Contains(id)?"♥":"",db.Fresh.Contains(id)?"NEW":"",last>0?"P"+last:""}.Where(x=>x!=""));
 }
 async Task<BitmapSource[]> HoverImages(int id,CancellationToken ct){
  if(!db.Tracking.Hover)return [];
  using var scope=NetworkScope.Enter(Feature.Hover);
  if(!db.Items.TryGetValue(id,out var m)||m.Thumbs.Length==0){
   if(Settings.Offline||testing||!db.Covers||db.Retired.Contains(id))return [];
   await engine.Detail(db,id,ct);m=db.Item(id);
  }
  var list=new List<BitmapSource>();
  foreach(string thumb in m.Thumbs.Take(3)){
   var img=await engine.Picture(home,thumb,360,ct,Settings.Offline);if(img!=null)list.Add(img);
  }
  return list.ToArray();
 }
}
