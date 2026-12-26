#nullable disable
namespace NativeShelf.Bookshelf;

using System.Numerics;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

// A local-only image comparison. No network, full-size reads, persistent image
// index, or transmission of fingerprints. A missing/blank image is no evidence.
sealed class PagePrint{
 readonly byte[] cells;
 readonly ulong[] bits=new ulong[4];
 readonly double mean,norm;
 PagePrint(byte[] gray){
  cells=gray;
  mean=cells.Average(v=>(double)v);
  norm=Math.Sqrt(cells.Sum(v=>(v-mean)*(v-mean)));
  for(int i=0;i<256;i++){
   int p=(i/16)*17+i%16;
   if(gray[p]>gray[p+1])bits[i/64]|=1UL<<(i%64);
  }
 }
 public static PagePrint FromPixels(byte[] cells){
  if(cells?.Length!=17*16)return null;
  var f=new PagePrint(cells);
  int on=f.bits.Sum(BitOperations.PopCount);
  if(f.norm<210||on<24||on>232)return null;
  return f;
 }
 public int Difference(PagePrint other){
  int distance=0;
  for(int i=0;i<4;i++)distance+=BitOperations.PopCount(bits[i]^other.bits[i]);
  return distance;
 }
 public double Correlation(PagePrint other){
  double dot=0;
  for(int i=0;i<cells.Length;i++)dot+=(cells[i]-mean)*(other.cells[i]-other.mean);
  return dot/(norm*other.norm);
 }
 public bool Matches(PagePrint other)=>other!=null&&Difference(other)<=25&&Correlation(other)>=.955;
 public static PagePrint Load(string path){
  try{
   using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
   if(stream.Length==0||stream.Length>6*1024*1024)return null;
   var info=SixLabors.ImageSharp.Image.Identify(stream);
   if(info.Width<32||info.Height<32||(long)info.Width*info.Height>16_000_000)return null;
   stream.Position=0;
   var options=new DecoderOptions{MaxFrames=1,SkipMetadata=true,TargetSize=new SixLabors.ImageSharp.Size(128,160)};
   using var image=SixLabors.ImageSharp.Image.Load<L8>(options,stream);
   image.Mutate(t=>t.Resize(17,16,KnownResamplers.Box));
   var pixels=new byte[17*16];image.CopyPixelDataTo(pixels);
   return FromPixels(pixels);
  }catch(Exception e)when(e is not OutOfMemoryException){return null;}
 }
}
sealed class EditionImages{
 readonly Dictionary<string,PagePrint> prints=new();
 readonly HashSet<string> absent=new();
 public void Available(string name){if(!string.IsNullOrEmpty(name))absent.Remove(name);}
 public void NewPass(){absent.Clear();if(prints.Count>1500)prints.Clear();}
 public PagePrint Get(string name)=>string.IsNullOrEmpty(name)?null:prints.GetValueOrDefault(name);
 public int Count=>prints.Count;
 public void Set(string name,PagePrint print){if(print!=null)prints[name]=print;}
 public bool Cover(EditionKey a,EditionKey b)=>Get(a.Cover)?.Matches(Get(b.Cover))==true;
 public bool Inside(EditionKey a,EditionKey b){
  if(a.PagePhotos.Count<2||b.PagePhotos.Count<2)return false;
  // Same order and same offset. A common cover, blank/credit page, or
  // two copies of the same page may not count as two corroborating pages.
  var front=Get(a.Cover);var second=Get(b.Cover);
  for(int shift=-2;shift<=2;shift++){
   PagePrint first=null,paired=null;
   for(int i=0;i<a.PagePhotos.Count;i++){
    int j=i+shift;
    if(j<0||j>=b.PagePhotos.Count)continue;
    var x=Get(a.PagePhotos[i]);var y=Get(b.PagePhotos[j]);
    if(x==null||y==null||!x.Matches(y)||x.Matches(front)||y.Matches(second))continue;
    if((i==0&&front==null)||(j==0&&second==null))continue;
    if(first==null){first=x;paired=y;continue;}
    if(!x.Matches(first)&&!y.Matches(paired))return true;
   }
  }
  return false;
 }
 public bool HasSamples(EditionKey key){
  var cover=Get(key.Cover);
  PagePrint first=null;
  for(int i=cover==null?1:0;i<key.PagePhotos.Count;i++){
   var f=Get(key.PagePhotos[i]);
   if(f==null||f.Matches(cover))continue;
   if(first==null)first=f;
   else if(!first.Matches(f))return true;
  }
  return false;
 }
 public async Task Prepare(string home,IEnumerable<string> names,CancellationToken ct){
  if(string.IsNullOrEmpty(home))return;
  var needed=names.Where(k=>!string.IsNullOrEmpty(k)&&!prints.ContainsKey(k)&&!absent.Contains(k))
    .Distinct().Where(k=>Regex.IsMatch(k,@"^galleries/\d+/(?:thumb|cover|\d+t)\.[\w.]+$")).Take(600).ToArray();
  if(needed.Length==0)return;
  var result=await Task.Run(()=>{
   var entries=new (string key,PagePrint image)[needed.Length];
   Parallel.For(0,needed.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=2},i=>{
    string k=needed[i],path=Engine.CachePath(home,k);
    entries[i]=(k,File.Exists(path)?PagePrint.Load(path):null);
   });
   return entries;
  },ct);
  ct.ThrowIfCancellationRequested();
  foreach(var (key,image) in result){
   if(image==null)absent.Add(key);
   else Set(key,image);
  }
 }
}
