#nullable disable
namespace NativeShelf.Bookshelf;

using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;

sealed class CatalogFormatError():Halt("接口未返回有效 JSON，请检查站点状态");
sealed class CatalogMissing():Exception("HTTP 404");
partial class Engine(HttpClient http, Action<string> report, Func<DateTimeOffset> cooldown, Action<DateTimeOffset> save){
 public int Gap=4;
 public readonly AsyncLocal<bool> QuickRequest=new(),ForegroundPreview=new();
 // One public image transfer at a time. For a visible preview count the
 // transfer itself toward the interval, and back off after any throttle.
 internal const int PreviewSpacingMs=320;
 DateTimeOffset conservativeThumbUntil;
 public Task<JsonElement> PublicCatalog(string route,CancellationToken ct)=>Api(route,null,ct);
 public DateTimeOffset ServerUntil;
 public Action<bool> Waiting;
 public bool ResumeDelay(){
  if(cooldown()<=DateTimeOffset.UtcNow||ServerUntil>DateTimeOffset.UtcNow)return false;
  save(default);return true;
 }
 int waitingForReset;
 async Task Delay429(CancellationToken ct){
  if(cooldown()<=DateTimeOffset.UtcNow)return;
  Interlocked.Increment(ref waitingForReset);
  try{
   while(cooldown()>DateTimeOffset.UtcNow){
    ct.ThrowIfCancellationRequested();
    var now=DateTimeOffset.UtcNow;bool required=ServerUntil>now;
    Waiting?.Invoke(true);
    report((required?"服务器指定等待":"本地等待，可手动恢复")+"  ·  "+Math.Ceiling(((required?ServerUntil:cooldown())-now).TotalSeconds)+" 秒");
    await Task.Delay(500,ct);
   }
  }finally{if(Interlocked.Decrement(ref waitingForReset)==0)Waiting?.Invoke(false);}
 }
 DateTimeOffset next{get=>gate.Next;set=>gate.Next=value;}
 DateTimeOffset nextThumb{get=>thumbnailGate.Next;set=>thumbnailGate.Next=value;}
 void RecordLimit(RetryConditionHeaderValue hint,TimeSpan fallback){
  conservativeThumbUntil=DateTimeOffset.UtcNow.AddMinutes(30);
  var server=hint?.Date??DateTimeOffset.UtcNow.Add(hint?.Delta??fallback);
  if(server>ServerUntil)ServerUntil=server;
  var until=Limit(hint);
  if(ServerUntil>until)until=ServerUntil;
  var previous=cooldown();save(until>previous?until:previous);
 }
 async Task RequestSlot(DateTimeOffset at,CancellationToken ct,string label="请求间隔"){
  // The other lane can receive a 429 while this lane is in its normal gap.
  if(QuickRequest.Value&&cooldown()>DateTimeOffset.UtcNow)throw new Halt("站点限流中，暂时使用缓存");
  await Wait(at,label,ct);
  ct.ThrowIfCancellationRequested();
  if(QuickRequest.Value&&cooldown()>DateTimeOffset.UtcNow)throw new Halt("站点限流中，暂时使用缓存");
  await Delay429(ct);
  ct.ThrowIfCancellationRequested();
 }
 public static IEnumerable<int> Parse(string s,bool html=false){
  if(html) s=string.Join("\n",Regex.Matches(s,@"(?i)href\s*=\s*[""']((?:https?://nhentai\.net)?/g/\d+/?)[""']").Select(m=>m.Groups[1].Value));
  return Regex.Split(s,@"[\s,，;；]+").Select(x=>Regex.Match(x,@"(?i)^(?:(?:https?://)?(?:www\.)?nhentai\.net/g/|/g/|#)?([0-9]{1,9})(?:/\d+)?/?(?:[?#].*)?$")).Where(m=>m.Success).Select(m=>int.Parse(m.Groups[1].Value)).Where(i=>i>0).Distinct();
 }
 public async Task Wait(DateTimeOffset until,string label,CancellationToken ct){
  while(until>DateTimeOffset.UtcNow){
   var d=until-DateTimeOffset.UtcNow;
   report(label+"  ·  "+Math.Ceiling(d.TotalSeconds)+" 秒");
   await Task.Delay(Math.Clamp((int)Math.Min(1000,d.TotalMilliseconds),1,1000),ct);
  }
 }
 public static DateTimeOffset Limit(RetryConditionHeaderValue h){
  var now=DateTimeOffset.UtcNow;
  var end=h?.Date??now.Add(h?.Delta??TimeSpan.Zero);
  return end>now.AddMinutes(10)?end:now.AddMinutes(10);
 }
 async Task<byte[]> Fetch(string url,string key,CancellationToken ct,bool thumb,bool search){
  for(int i=0;;i++){
   ct.ThrowIfCancellationRequested();
   if(search&&searchTime>next)await RequestSlot(searchTime,ct,"搜索间隔");
   else await RequestSlot(thumb?nextThumb:next,ct);
   using var req=new HttpRequestMessage(HttpMethod.Get,url);
   req.Headers.UserAgent.ParseAdd("NHShelf/5.6.2 (Windows x64 desktop reader)");
   if(!string.IsNullOrEmpty(key)) req.Headers.Authorization=new AuthenticationHeaderValue("Key",key);
   report("正在请求"+(url.StartsWith("https://nhentai.net/")?"目录":url.Contains("t1.nhentai.net")?"缩略图":"原图"));
   try{
    // A cancelled in-flight transfer must still leave a gap before the next one.
    if(search&&Gap>0)searchTime=DateTimeOffset.UtcNow.AddSeconds(7);
    bool preview=thumb&&ForegroundPreview.Value&&DateTimeOffset.UtcNow>=conservativeThumbUntil;
    if(thumb)nextThumb=DateTimeOffset.UtcNow.AddMilliseconds(Gap<=0?0:preview?PreviewSpacingMs:1000);
    else next=DateTimeOffset.UtcNow.AddSeconds(Gap);
    using var res=await http.SendAsync(req,ct);
    if(!thumb)next=DateTimeOffset.UtcNow.AddSeconds(Gap);
    else if(!preview)nextThumb=DateTimeOffset.UtcNow.AddSeconds(Math.Min(Gap,1));
    int code=(int)res.StatusCode;
    if(code==429){
     RecordLimit(res.Headers.RetryAfter,TimeSpan.Zero);
     if(QuickRequest.Value)throw new Halt("站点要求稍后再试，暂时使用缓存");
     if(i>=3) throw new Halt("多次限流，队列已停止。稍后再试");
     continue;
    }
    if(code==401||code==403) throw new Halt($"HTTP {code} · 访问被拒，请检查 API Key、权限或站点验证");
    if(code>=500||code==408)throw new HttpRequestException("HTTP "+code);
    if(code==404)throw new CatalogMissing();
    if(code!=200)throw new Exception("HTTP "+code);
    var bytes=await res.Content.ReadAsByteArrayAsync(ct);
    if(res.Content.Headers.ContentType?.MediaType=="text/html")throw new Halt("服务器返回网页，请检查站点访问状态");
    return bytes;
   }catch(Exception ex) when((ex is HttpRequestException || ex is TaskCanceledException)&&!ct.IsCancellationRequested){
    if(QuickRequest.Value)throw new Halt("网络暂不可用，优先使用本地数据");
    if(i>=3)throw new Halt("网络请求失败，已停止 · "+ex.Message);
    await Wait(DateTimeOffset.UtcNow.AddSeconds(10<<i),"网络错误，重试 "+(i+1)+"/3",ct);
   }
  }
 }
 async Task<JsonElement> Api(string path,string key,CancellationToken ct){
  var bytes=await Get("https://nhentai.net/api/v2/"+path,key,ct);
  try{return JsonSerializer.Deserialize<JsonElement>(bytes);}catch(JsonException){throw new CatalogFormatError();}
 }
 public async Task Favorites(string key,Func<JsonElement[],Task> append,CancellationToken ct,int first=1,Action<int,int> progress=null,Action<int,int,int?> validate=null,Func<bool> done=null,Func<int,CancellationToken,Task<JsonElement>> official=null){
  if(!Regex.IsMatch(key,@"^[!-~]+$"))throw new Halt("请填入 API Key，或改用本地文件");
  for(int p=first;;p++){
   var obj=official!=null?await official(p,ct):await Api("favorites?sort=favorited&page="+p,key,ct);
   var ids=obj.GetProperty("result").EnumerateArray().ToArray();
   int total=obj.GetProperty("num_pages").GetInt32();
   if(total<0||p>Math.Max(1,total)||(ids.Length==0&&total>1)||(total==0&&ids.Length>0))throw new Halt("收藏分页已变化，请从头同步。");
   int? count=obj.TryGetProperty("total",out var v)&&v.ValueKind==JsonValueKind.Number?v.GetInt32():null;
   validate?.Invoke(p,total,count);
   await append(ids);
   progress?.Invoke(p,total);
   if(p>=total||ids.Length==0||done?.Invoke()==true)break;
  }
 }
 static string Format(byte[] b){
  if(b.Length<16)return null;
  if(b[0]==255&&b[1]==216&&b[^2]==255&&b[^1]==217)return "jpg";
  if(b.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})&&b.AsSpan(^8).StartsWith("IEND"u8))return "png";
  if(b.AsSpan().StartsWith("GIF8"u8)&&b[^1]==59)return "gif";
  if(b.AsSpan().StartsWith("RIFF"u8)&&b.AsSpan(8).StartsWith("WEBP"u8)&&BitConverter.ToUInt32(b,4)+8==b.Length)return "webp";
  if(b.AsSpan(4).StartsWith("ftypavi"u8))return "avif";
  return null;
 }
 public static string Existing(string dir,int id)=>QueueFiles.Find(dir,id);
 public async Task<string> Book(string dir,int id,Action<string,string> update,CancellationToken ct,Library library=null,JsonElement? prepared=null){
  using var requests=NetworkScope.Enter(Feature.Pages);
  var old=Existing(dir,id);
  if(old!=null)return old;
  var data=prepared??await Api("galleries/"+id,null,ct);
  if(data.GetProperty("id").GetInt32()!=id)throw new Exception("编号不匹配");
  if(prepared==null){
   if(Metadata!=null)Metadata(data);else library?.Read(data);
   library?.LateTitle(id);
  }
  var titles=data.GetProperty("title");
  string title=new[]{"pretty","english","japanese"}.Select(k=>titles.TryGetProperty(k,out var v)?v.GetString():null).FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))??"Untitled";
  var pages=data.GetProperty("pages").EnumerateArray().OrderBy(x=>x.GetProperty("number").GetInt32()).ToArray();
  if(pages.Length==0||pages.Length!=data.GetProperty("num_pages").GetInt32())throw new Exception("页数不完整");
  var folder=Path.Combine(dir,".nh-cache",id.ToString());
  Directory.CreateDirectory(folder);
  var safe=string.Concat(title.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).Take(100)).TrimEnd(' ','.');
  if(safe.Length>0&&char.IsHighSurrogate(safe[^1]))safe=safe[..^1];
  string target=library==null?Path.Combine(dir,id+" - "+safe+".cbz"):Filename(library,id,safe),tmp=Path.Combine(folder,"building.tmp");
  List<(string file,string name)> files=new();
  for(int i=0;i<pages.Length;i++){
   ct.ThrowIfCancellationRequested();
   var path=pages[i].GetProperty("path").GetString().TrimStart('/');
   if(!Regex.IsMatch(path,@"^[\w./-]+$")||path.Contains(".."))throw new Exception("图片路径异常");
   string stem=(i+1).ToString("D5");
   string file=Path.Combine(folder,stem+"-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..16]+".page");
   update(title,$"{i} / {pages.Length}");
   var ext=File.Exists(file)?Format(await File.ReadAllBytesAsync(file,ct)):null;
   if(ext==null){
    var bytes=await Get("https://i1.nhentai.net/"+path,null,ct);
    ext=Format(bytes)??throw new Exception("第 "+(i+1)+" 页图片不完整或格式未知");
    await File.WriteAllBytesAsync(file+".tmp",bytes,ct);
    File.Move(file+".tmp",file,true);
   }
   files.Add((file,stem+"."+ext));
   update(title,$"{i+1} / {pages.Length}");
  }
  report("正在打包 CBZ");
  await Task.Run(()=>{
   using(var fs=File.Create(tmp))
   using(var z=new ZipArchive(fs,ZipArchiveMode.Create))
    foreach(var f in files){ct.ThrowIfCancellationRequested();z.CreateEntryFromFile(f.file,f.name,CompressionLevel.NoCompression);}
   using(var z=ZipFile.OpenRead(tmp)){
    if(z.Entries.Count!=files.Count)throw new Exception("打包页数错误");
    foreach(var entry in z.Entries){ct.ThrowIfCancellationRequested();using var input=entry.Open();input.CopyTo(Stream.Null);}
   }
   ct.ThrowIfCancellationRequested();
   VerifyArchive(tmp,pages.Length,ct);ct.ThrowIfCancellationRequested();
   target=QueueFiles.Available(target,id);File.Move(tmp,target);
   foreach(var f in files)try{File.Delete(f.file);}catch(IOException){}
  },ct);
  return target;
 }
}
