#nullable disable
namespace NativeShelf.Bookshelf;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;
using SixLabors.ImageSharp.Formats;

class Manga{
 internal NormalizedFeatures Features;
 // Metadata writers replace arrays and dictionaries. A worker can keep the
 // previous field references while newly resolved labels reach the UI.
 internal Manga Capture() => (Manga)MemberwiseClone();
 public int Id{get;set;}
 public string Title{get;set;}="";
 public string JP{get;set;}="";
 public string Pretty{get;set;}="";
 public string Cover{get;set;}="";
 public string[] Thumbs{get;set;}=[];
 public int[] TagIds{get;set;}=[];
 public int Pages{get;set;}
 public int Likes{get;set;}
 [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
 public bool HasVoteCount{get;set;}
 public long Date{get;set;}
 public Dictionary<string,string[]> Tags{get;set;}=new();
 public string Tag(string k)=>Tags.TryGetValue(k,out var list)?string.Join(" · ",list):"";
 public string Name()=>Title!=""?Title:JP!=""?JP:Pretty!=""?Pretty:"作品 #"+Id;
 public bool Match(string q)=>q.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(s=>string.Join(" ",Id,Title,JP,string.Join(" ",Tags.Values.SelectMany(x=>x))).Contains(s.TrimStart('#'),StringComparison.OrdinalIgnoreCase));
 public static Manga Read(JsonElement j,Manga prev=null){
  string S(JsonElement el,string k)=>el.TryGetProperty(k,out var v)?v.ToString():"";
  int N(string k)=>int.TryParse(S(j,k),out var x)?x:0;
  var m=prev??new Manga();
  m.Id=N("id"); if(m.Id<=0)throw new Exception("接口缺少编号");
  if(j.TryGetProperty("num_favorites",out var votes)&&int.TryParse(votes.ToString(),out int n)&&n>=0){m.Likes=n;m.HasVoteCount=true;}
  if(N("num_pages")>0)m.Pages=N("num_pages");
  if(long.TryParse(S(j,"upload_date"),out var t))m.Date=t;
  if(j.TryGetProperty("title",out var title)){
   if(S(title,"english") is {Length:>0} english)m.Title=english;
   if(S(title,"japanese") is {Length:>0} original)m.JP=original;
   if(S(title,"pretty") is {Length:>0} pretty)m.Pretty=pretty;
   if(m.Title=="")m.Title=m.Pretty;
   if(m.Cover==""&&j.TryGetProperty("cover",out var cover))m.Cover=S(cover,"path");
   if(j.TryGetProperty("pages",out var p))m.Thumbs=p.EnumerateArray().OrderBy(x=>x.GetProperty("number").GetInt32()).Select(x=>S(x,"thumbnail")).ToArray();
   if(j.TryGetProperty("tags",out var tags)&&tags.ValueKind==JsonValueKind.Array){
    m.Tags=tags.EnumerateArray().GroupBy(x=>S(x,"type")).ToDictionary(g=>g.Key,g=>g.Select(x=>S(x,"name")).ToArray());
    var ids=tags.EnumerateArray().Select(t=>int.TryParse(S(t,"id"),out var n)?n:0).Where(n=>n>0).ToArray();
    if(ids.Length>0)m.TagIds=ids;
   }
  }else{
   if(j.TryGetProperty("tag_ids",out var ids)&&ids.ValueKind==JsonValueKind.Array&&ids.GetArrayLength()>0)m.TagIds=ids.EnumerateArray().Select(x=>x.GetInt32()).ToArray();
   if(S(j,"english_title") is {Length:>0} en)m.Title=en;
   if(S(j,"japanese_title") is {Length:>0} jp)m.JP=jp;
   if(S(j,"pretty_title") is {Length:>0} shortName)m.Pretty=shortName;
   if(m.Cover=="")m.Cover=S(j,"thumbnail");
  }
  return m;
 }
}
record LabelData(string Type,string Name);
record FavoriteCursor(int Next,int Pages,List<int> Ids,bool Incremental=false,int? Expected=null,bool AllPages=false,int Stable=0,int NextIndex=-1,bool Live=false);
record CompletedBook(int Id,string Filename,string Mode,DateTimeOffset Time,long Bytes);
partial class Library{
 public List<CompletedBook> History{get;set;}=[];
 public List<DateTimeOffset> Grants{get;set;}=[];
 public bool WebChanged{get;set;}
 public string LastSync{get;set;}="";
 public bool NeedFullFavorites{get;set;}
 public bool? PendingNewAccount{get;set;}
 public FavoriteCursor CursorState{get;set;}
 public DateTimeOffset? RetryUntil{get;set;}
 public Dictionary<int,LabelData> Labels{get;set;}=new();
 public void MapTags(IEnumerable<int> ids){
  foreach(var m in ids.Select(Item).Where(m=>m.TagIds.Length>0&&m.Thumbs.Length==0))
    m.Tags=m.TagIds.Where(Labels.ContainsKey).Select(i=>Labels[i]).GroupBy(x=>x.Type).ToDictionary(g=>g.Key,g=>g.Select(t=>t.Name).ToArray());
 }
 public string Folder{get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"NHShelf");
 public int Gap{get;set;}=4;
 public int Between{get;set;}=15;
 public DateTimeOffset Until{get;set;}
 public Dictionary<int,Manga> Items{get;set;}=new();
 public List<int> Favorites{get;set;}=[];
 public HashSet<int> Retired{get;set;}=new();
 public HashSet<string> PendingImages{get;set;}=new();
 public List<int> Inbox{get;set;}=[];
 public List<int> Queue{get;set;}=[];
 public List<int> Pick{get;set;}=[];
 public bool AutoCache{get;set;}=true;
 public bool CacheSamples{get;set;}=true;
 public bool Covers{get;set;}=true;
 public Dictionary<int,string> Errors{get;set;}=new();
 public Manga Item(int n)=>Items.TryGetValue(n,out var m)?m:Items[n]=new Manga{Id=n};
 public Manga Read(JsonElement j){
  var m=Manga.Read(j,Item(j.GetProperty("id").GetInt32()));
  if(j.TryGetProperty("tags",out var tags)&&tags.ValueKind==JsonValueKind.Array)LearnLabels(tags);
  if(j.TryGetProperty("is_favorited",out var fav)&&fav.ValueKind==JsonValueKind.True)Explore.Collected.Add(m.Id);
  return m;
 }
 public void LearnLabels(JsonElement tags){
  foreach(var t in tags.EnumerateArray()){
   if(t.TryGetProperty("id",out var id)&&id.TryGetInt32(out int n)&&n>0&&
      t.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&
      t.TryGetProperty("type",out var type)&&type.ValueKind==JsonValueKind.String)
    Labels[n]=new(type.GetString(),name.GetString());
  }
 }
 public int Enqueue(IEnumerable<int> ids,Dictionary<int,string> files){
  int old=Queue.Count;
  Queue=Queue.Concat(ids.Where(x=>!files.ContainsKey(x))).Distinct().ToList();
  if(old==0&&Queue.Count>0)Naming.ManualOrder=false;
  if(Queue.Count!=old)PlanQueue();
  if(Pick.Count>0){var queued=Queue.ToHashSet();Pick.RemoveAll(i=>queued.Contains(i)||files.ContainsKey(i));}
  return Queue.Count-old;
 }
 static Library Legacy(string home){
  Directory.CreateDirectory(home);
  var file=Path.Combine(home,"library-v2.json");
  if(File.Exists(file))return JsonSerializer.Deserialize<Library>(File.ReadAllBytes(file))??throw new InvalidDataException();
  var old=Path.Combine(home,"queue.json");if(!File.Exists(old))return new();
  var data=JsonSerializer.Deserialize<Library>(File.ReadAllBytes(old));
  var j=JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(old));
  data.Inbox=j.GetProperty("Ids").EnumerateArray().Select(x=>x.GetInt32()).Distinct().ToList();
  return data;
 }

}
partial class Engine{
 readonly System.Collections.Concurrent.ConcurrentDictionary<(Feature,bool),TransferGate> lanes=new();
 TransferGate Lane(bool thumb)=>lanes.GetOrAdd((NetworkScope.Purpose(thumb?Feature.Pictures:Feature.Browse),thumb),_=>new());
 TransferGate gate=>Lane(false);
 TransferGate thumbnailGate=>Lane(true);
 DateTimeOffset searchTime{get=>gate.SearchTime;set=>gate.SearchTime=value;}
 public Action<JsonElement> Metadata;
 async Task<byte[]> Get(string url,string key,CancellationToken ct){
  bool thumb=key==null&&url.StartsWith("https://t1.nhentai.net/galleries/",StringComparison.Ordinal);
  var fallback=Background.Value?Feature.Cache:thumb?Feature.Pictures:Feature.Browse;
  using var use=NetworkScope.Purpose(Feature.None)==Feature.None?NetworkScope.Enter(fallback):null;
  var lane=thumb?thumbnailGate:gate;
  bool search=url.Contains("/api/v2/search?");
  await lane.WaitAsync(ct,thumb&&ForegroundPreview.Value?0:Background.Value?4:url.Contains("/favorites?")||search?0:url.StartsWith("https://i1.")?3:1);
  try{return await Fetch(url,key,ct,thumb,search);}
  finally{lane.Release();}
 }
 public async Task<(int[],int,int)> Search(Library db,string query,string order,int page,CancellationToken ct){
  var res=await Api(query==""?$"galleries?page={page}&per_page=24":$"search?query={Uri.EscapeDataString(query)}&sort={order}&page={page}",null,ct);
  return(res.GetProperty("result").EnumerateArray().Where(x=>!x.TryGetProperty("blacklisted",out var b)||!b.GetBoolean()).Select(x=>db.Read(x).Id).ToArray(),res.GetProperty("num_pages").GetInt32(),res.GetProperty("total").GetInt32());
 }
 public async Task Tags(Library db,int[] ids,Action<int,int> notify,CancellationToken ct,Func<CancellationToken,Task> wait=null){
  var chunks=ids.SelectMany(i=>db.Item(i).TagIds).Distinct().Where(id=>!db.Labels.ContainsKey(id)).Chunk(100).ToList();
  int n=0;
  try{
   foreach(var set in chunks){
    if(wait!=null)await wait(ct);notify(++n,chunks.Count);
    var array=await Api("tags/ids?ids="+string.Join(",",set),null,ct);
    foreach(var j in array.EnumerateArray())db.Labels[j.GetProperty("id").GetInt32()]=new(j.GetProperty("type").GetString(),j.GetProperty("name").GetString());
   }
  }finally{db.MapTags(ids);}
 }
 async Task ReadDetails(Library db,int id,CancellationToken ct){
  var data=await Api("galleries/"+id,null,ct);
  if(data.GetProperty("id").GetInt32()!=id)throw new Exception("作品编号不匹配");
  db.Read(data);
 }
 public static BitmapSource Decode(byte[] bytes,int width){
  using var image=SixLabors.ImageSharp.Image.Load<SixLabors.ImageSharp.PixelFormats.Bgra32>(new DecoderOptions{MaxFrames=1,TargetSize=new SixLabors.ImageSharp.Size(width,width*2)},bytes);
  if(image.Width>width)image.Mutate(x=>x.Resize(width,0));
  int stride=checked(image.Width*4);var pixels=new byte[checked(stride*image.Height)];
  image.CopyPixelDataTo(pixels);
  var bitmap=BitmapSource.Create(image.Width,image.Height,96,96,PixelFormats.Bgra32,null,pixels,stride);bitmap.Freeze();return bitmap;
 }
 public static string CachePath(string home,string path){
  if(MediaAddress.ValidPath(path)){
   var shared=Pictures.DiskPath(home,path);
   if(File.Exists(shared))return shared;
  }
  return Pictures.LegacyThumb(home,path);
 }
 public static bool Cached(string home,string path)=>!string.IsNullOrEmpty(path)&&File.Exists(CachePath(home,path));
 readonly Dictionary<(string,int),(BitmapSource bmp,long use,long stamp)> bitmaps=new();
 long pixelsHeld,clock;
 public int Hits,Decodes;
 public void ResetImages(){bitmaps.Clear();pixelsHeld=0;}
 public void DropImages(HashSet<string> prefixes){
  foreach(var entry in bitmaps.Keys.ToArray()){
   string name=Path.GetFileName(entry.Item1);
   int cut=name.IndexOf('-');
   if(cut<1||!prefixes.Contains(name[..(cut+1)]))continue;
   var bmp=bitmaps[entry].bmp;
   pixelsHeld-=(long)bmp.PixelWidth*bmp.PixelHeight;
   bitmaps.Remove(entry);
  }
 }
 void StoreImage((string,int) k,BitmapSource bmp){
  if(bitmaps.Remove(k,out var old))pixelsHeld-=(long)old.bmp.PixelWidth*old.bmp.PixelHeight;
  bitmaps[k]=(bmp,++clock,File.GetLastWriteTimeUtc(k.Item1).Ticks);
  pixelsHeld+=(long)bmp.PixelWidth*bmp.PixelHeight;
  while(bitmaps.Count>128||pixelsHeld>24000000){
   var item=bitmaps.MinBy(x=>x.Value.use);
   bitmaps.Remove(item.Key);pixelsHeld-=(long)item.Value.bmp.PixelWidth*item.Value.bmp.PixelHeight;
  }
 }
 static async Task SavePicture(string file,byte[] bytes,CancellationToken ct){
  ct.ThrowIfCancellationRequested();
  Directory.CreateDirectory(Path.GetDirectoryName(file));
  var tmp=file+".tmp";
  try{
   await File.WriteAllBytesAsync(tmp,bytes,ct);ct.ThrowIfCancellationRequested();
   File.Move(tmp,file,true);
  }finally{File.Delete(tmp);}
 }
 async Task<BitmapSource> LoadPicture(string home,string path,int width,CancellationToken ct,bool offline){
  if(!MediaAddress.ValidPath(path))return null;
  string file=CachePath(home,path);
  ct.ThrowIfCancellationRequested();
  if(bitmaps.TryGetValue((file,width),out var hit)&&File.GetLastWriteTimeUtc(file).Ticks==hit.stamp){
   Hits++;bitmaps[(file,width)]=(hit.bmp,++clock,hit.stamp);return hit.bmp;
  }
  byte[] bytes;
  bool fromDisk=File.Exists(file);
  if(fromDisk){
   await using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,4096,true);
   bytes=new byte[checked((int)stream.Length)];await stream.ReadExactlyAsync(bytes,ct);
  }
  else{
   if(offline)return null;
   bytes=await Get("https://t1.nhentai.net/"+path,null,ct);
  }
  BitmapSource img;Decodes++;
  try{img=await Task.Run(()=>Decode(bytes,width),ct);}
  catch(Exception ex)when(ex is not OperationCanceledException && !offline && File.Exists(file)){
   bytes=await Get("https://t1.nhentai.net/"+path,null,ct);
   img=await Task.Run(()=>Decode(bytes,width),ct);
   ct.ThrowIfCancellationRequested();
   await SavePicture(file,bytes,ct);
  }
  if(!fromDisk&&!File.Exists(file))await SavePicture(file,bytes,ct);
  ct.ThrowIfCancellationRequested();StoreImage((file,width),img);return img;
 }
}
