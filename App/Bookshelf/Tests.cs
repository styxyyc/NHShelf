#nullable disable
namespace NativeShelf.Bookshelf;

using System.IO.Compression;
using System.Net;
using SixLabors.ImageSharp;
using System.Net.Http.Headers;
class Tests:HttpMessageHandler{
 int calls;
 public bool rejectFirst,throttle,incrementalCase,reordered,badTotal;
 public List<int> requested=new();
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken token){
  calls++;
  string path=r.RequestUri.PathAndQuery;
  var res=new HttpResponseMessage(HttpStatusCode.OK);
  if(path.StartsWith("/api/v2/galleries/tagged")||path.EndsWith("/related"))return new FeedFixture().Catalog(r,token);
  if(path.EndsWith("/download?format=cbz")){
   if(r.Method!=HttpMethod.Post||r.Headers.Authorization?.Parameter!="test")throw new Exception("package auth");
   if(path.Contains("/123/"))res.StatusCode=HttpStatusCode.ServiceUnavailable;
   else if(path.Contains("/403/"))res.StatusCode=HttpStatusCode.Forbidden;
   else if(path.Contains("/429/")){res.StatusCode=HttpStatusCode.TooManyRequests;res.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));}
   else res.Content=new StringContent("""{"url":"https://i1.nhentai.net/mock.cbz","expires_at":4102444800}""");
   return Task.FromResult(res);
  }
  if(path=="/mock.cbz"){
   if(r.Headers.Authorization!=null)throw new Exception("cdn credential");
   using var bytes=new MemoryStream();
   using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true)){
    using var img=new Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(4,4);
    using var entry=zip.CreateEntry("01.png").Open();img.SaveAsPng(entry);
   }
   res.Content=new ByteArrayContent(bytes.ToArray());return Task.FromResult(res);
  }
  if(path.Contains("search?")||path.StartsWith("/api/v2/galleries?")){
   if(r.Headers.Authorization!=null)throw new Exception("credential scope");
   res.Content=new StringContent("""{"total":1,"num_pages":1,"result":[{"id":991,"english_title":"Test Book","japanese_title":"テスト","thumbnail":"galleries/1/thumb.webp","num_pages":20,"num_favorites":77,"tag_ids":[34,56]}]}""");
  }else if(path.StartsWith("/api/v2/tags/ids")){
   res.Content=new StringContent("""[{"id":34,"type":"artist","name":"testartist"},{"id":56,"type":"language","name":"chinese"}]""");
  }else if(path.Contains("favorites")){
   if(rejectFirst||r.Headers.Authorization?.Parameter!="test"){res.StatusCode=HttpStatusCode.Unauthorized;return Task.FromResult(res);}
   if(!path.Contains("sort=favorited&"))throw new Exception("favorite order");
   requested.Add(path[^1]-'0');
   if(incrementalCase){
    var batch=reordered?path[^1] switch{'1'=>new[]{17,1},'2'=>new[]{900},_=>new[]{2}}:path[^1] switch{'1'=>new[]{86,1},'2'=>new[]{2},_=>new[]{900,17}};
    res.Content=new StringContent(JsonSerializer.Serialize(new{num_pages=3,total=badTotal?12:reordered?4:5,result=batch.Select(id=>new{id,english_title="Fetched "+id})}));
    return Task.FromResult(res);
   }
   if(throttle&&path.EndsWith("=2")){throttle=false;res.StatusCode=HttpStatusCode.TooManyRequests;return Task.FromResult(res);}
   res.Content=new StringContent("{\"result\":[{\"id\":"+path[^1]+"}],\"num_pages\":2}");
  }else if(path.EndsWith("/987")){
   res.StatusCode=HttpStatusCode.TooManyRequests;res.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(900));
  }else if(path.EndsWith("/123")){
   res.Content=new StringContent("""{"id":123,"num_pages":2,"title":{"pretty":"demo:test"},"pages":[{"number":2,"path":"2.png"},{"number":1,"path":"1.png"}]}""");
  }else{
   if(r.Headers.Authorization!=null)throw new Exception("key leaked");
   using var b=new Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(path=="/1.png"?1:2,1);
   using var stream=new MemoryStream();b.SaveAsPng(stream);
   res.Content=new ByteArrayContent(stream.ToArray());
  }
  return Task.FromResult(res);
 }
 public static void Run(string log){
  try{
   
   Shelf.Verify(Path.GetDirectoryName(log));Task.Run(async()=>{
    string dir=Path.Combine(Path.GetDirectoryName(log),Guid.NewGuid().ToString());
    Directory.CreateDirectory(dir);
    var fake=new Tests();using var client=new HttpClient(fake);
    var until=DateTimeOffset.MinValue;var cancel=new CancellationTokenSource();
    var e=new Engine(client,s=>{},()=>until,v=>{until=v;cancel.Cancel();}){Gap=0};
    if(!Engine.Parse("123 123, https://nhentai.net/g/456/ bad").SequenceEqual(new[]{123,456})||Engine.Parse("<a href='/g/12/'>",true).Single()!=12)throw new Exception("parse");
    List<int> ids=new();await e.Favorites("test",x=>{ids.AddRange(x.Select(j=>j.GetProperty("id").GetInt32()));return Task.CompletedTask;},default);
    if(!ids.SequenceEqual(new[]{1,2}))throw new Exception("fav");
    using var stop=new CancellationTokenSource();
    try{await e.Book(dir,123,(s,p)=>{if(p=="1 / 2")stop.Cancel();},stop.Token);throw new Exception("pause");}catch(OperationCanceledException){}
    var f=await e.Book(dir,123,(s,p)=>{},default);
    await e.Book(dir,123,(s,p)=>{},default);
    if(fake.calls!=6)throw new Exception("resume "+fake.calls);
    using var z=ZipFile.OpenRead(f);
    if(z.Entries.Count!=2)throw new Exception("count");
    for(int i=1;i<=2;i++){using var stream=z.GetEntry(i.ToString("D5")+".png").Open();using var image=SixLabors.ImageSharp.Image.Load(stream);if(image.Width!=i)throw new Exception("page");}
    try{await e.Book(dir,987,(s,p)=>{},cancel.Token);}catch(OperationCanceledException){}
    if(until<DateTimeOffset.UtcNow.AddSeconds(895)||Engine.Limit(null)<DateTimeOffset.UtcNow.AddSeconds(595))throw new Exception("429");
   }).GetAwaiter().GetResult();
   File.WriteAllText(log,"PASS: edition identity, ambiguous negatives, paired visual hashes, review and restore, persisted and live queue checks, concentrated creator pools, paced 6-page preview and warm reopen, 5-page stable sync, full reconciliation & resume, shifted pages, local edition mark and like, previous queues, checkbox preferences, add/remove in queue and detail, declined removal, 204/403/HTML/JSON, delayed response, paused prefix, continuous detail previews, wheel/1201 pages/CBZ, favorite and like, replay, progressive covers, discovery daily/favorites/similar, eight factors, diversity, reading, positive & negative feedback, saved trail, refresh, exclusions, cooldown, cancellation, SQLite migration, trigram FTS, groups, filters, history, snapshot restore, range, priority, theme, template, import preview, cross-page selection, cancel, history, first HTTP 401 key retention, settings save, restart, official CBZ, 503 fallback, single mode, 429/403, memory cache, shared reading progress, per-item updates, manual page refresh, re-favorite reorder, unfavorite cleanup, incomplete sync protection, newest favorites first, skip known IDs across all pages and repeat, sync pause/restart page 2, local delay resume, server hold, whole-library cache, preview cap, duplicate scope, WPF cards, 608 legacy IDs, favorites pagination, author filter, page select, cross-page persistence, review, queue isolation, filtered enqueue, search, tags, WebP previews, CBZ, local library, pause/resume, duplicate guard, 429 and Retry-After.");
  }catch(Exception ex){File.WriteAllText(log,ex.ToString());Environment.ExitCode=1;}
 }
}
