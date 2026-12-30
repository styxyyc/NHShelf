using Shelf;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using System.IO.Compression;
using System.Net.Sockets;
using System.Text;

static void Check(bool ok,string step){
    if(!ok)throw new Exception(step);
    Console.WriteLine("PASS "+step);
}
static async Task Until(Func<bool> ok){
    for(int i=0;i<500;i++){if(ok())return;await Task.Delay(20);}
    throw new TimeoutException();
}
Check(RustCore.Available,"Rust DLL");
var root=Directory.CreateTempSubdirectory("NHShelfDownloadCheck").FullName;
Console.WriteLine(root);
using var server=new TcpListener(IPAddress.Loopback,0);
server.Start();
var url=new Uri($"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/");
using var http=new HttpClient(new HttpClientHandler{UseProxy=false});
var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
using var memory=new MemoryStream();
using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true)){
    for(int i=1;i<=3;i++){using var page=zip.CreateEntry(i+".png").Open();page.Write(png);}
    using var pad=zip.CreateEntry("extra.txt",CompressionLevel.NoCompression).Open();pad.Write(new byte[512000]);
}
var cbz=memory.ToArray();
int ranges=0,first=0;
async Task Serve(TcpClient client){
    using var socket=client;
    using var stream=socket.GetStream();
    using var reader=new StreamReader(stream);
    var line=await reader.ReadLineAsync();
    bool package=line.Contains("/archive");
    if(line.Contains("/1/1.png"))Interlocked.Increment(ref first);
    string range="",tag="";
    while(await reader.ReadLineAsync() is {Length:>0} header){
        if(header.StartsWith("Range:"))range=header;
        if(header.StartsWith("If-Range:"))tag=header;
    }
    var body=package?cbz:png;
    int start=0;
    string status="200 OK";
    if(range!=""){
        start=int.Parse(range.Split('=')[1].TrimEnd('-'));
        if(start>0&&tag.Contains("sample"))Interlocked.Increment(ref ranges);
        status=$"206 Partial Content\r\nContent-Range: bytes {start}-{body.Length-1}/{body.Length}";
    }
    await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nETag: \"sample\"\r\nAccept-Ranges: bytes\r\nContent-Length: {body.Length-start}\r\nConnection: close\r\n\r\n"));
    await stream.WriteAsync(body.AsMemory(start,package&&start==0?262144:body.Length-start));
}
_=Task.Run(async ()=>{while(true) _=Serve(await server.AcceptTcpClientAsync());});
bool fail=true;
async Task<string> Run(Job j,Options opt,CancellationToken ct){
    int id=j.Request.Id;
    if(id==4&&fail)throw new IOException("synthetic");
    var pages=Enumerable.Range(1,3).Select(i=>new PageImage(i,$"galleries/{id}/{i}.png",1,1,"")).ToArray();
    var data=new Book(id,new("Test","","Test"),new(""),new(""),[],3,0,pages);
    return await new Engine().Fetch(j,opt,data,async (path,t)=>{
        await Task.Delay(150,t);
        return await http.GetByteArrayAsync(new Uri(url,path),t);
    },t=>Task.FromResult(new Uri(url,"archive")),ct);
}
DownloadRequest Req(int id)=>new(id,"Test","",3,true);
var q=new DownloadQueue(root,Run);
q.Configure(q.Settings with{Tasks=1,Images=1});
q.Submit([Req(1),Req(2),Req(1)]);
await Until(()=>q.Jobs[0].Done==1);
Check(q.Jobs.Length==2&&q.Jobs[1].State==Phase.Waiting,"auto + waiting + dedupe");
q.Change(Phase.Paused);
await Until(()=>q.Jobs.All(j=>j.Stop==null));
q.Dispose();
q=new(root,Run);
Check(q.Jobs.All(j=>j.State==Phase.Paused),"pause all survives reload");
q.Change(Phase.Waiting);
await Until(()=>q.Jobs[0].Done==2);
q.Dispose();
await Until(()=>q.Jobs.All(j=>j.Stop==null));
q=new(root,Run);
DownloadResult result=null;
q.Completed+=r=>result=r;
q.Pump();
await Until(()=>result?.Metadata.Id==2);
Check(first==1&&q.Jobs.All(j=>j.State==Phase.Completed)&&result.Path==q.Jobs[1].File,"start all + active restart + cached pages + completion");
using(var z=ZipFile.OpenRead(result.Path)){
    Check(z.GetEntry("metadata.json")!=null&&z.Entries.Count==4,"metadata");
    foreach(var e in z.Entries.Where(e=>e.Name.EndsWith(".png"))){
        using var input=e.Open();var bytes=new byte[png.Length];input.ReadExactly(bytes);
        Check(bytes.SequenceEqual(png),"CBZ "+e.Name);
    }
}
q.Submit([Req(4)]);
await Until(()=>q.Jobs.Last().State==Phase.Failed);
fail=false;q.Change(Phase.Waiting,null,true);
await Until(()=>result.Metadata.Id==4);
Check(File.Exists(result.Path),"retry");
q.Configure(q.Settings with{Package=true});
q.Submit([Req(5)]);
await Until(()=>q.Jobs.Last().State!=Phase.Running);
Check(ranges==1&&File.ReadAllBytes(q.Jobs.Last().File).SequenceEqual(cbz),"dropped HTTP body + If-Range + exact bytes");
var original=result.Path;
q.Change(Phase.Removing,q.Jobs);
Check(File.Exists(result.Path),"clear preserves archive");

q.Configure(q.Settings with{Package=false,KeepBoth=true});
q.Submit([Req(5)]);
await Until(()=>q.Jobs[0].State==Phase.Completed);
Check(q.Jobs[0].File!=original&&File.ReadAllBytes(original).SequenceEqual(cbz),"collision never overwrites");
q.Submit([Req(6)]);
await Until(()=>q.Jobs.Last().Done==1);
q.Change(Phase.Removing,[q.Jobs.Last()]);
await Until(()=>q.Jobs.Length==1);
Check(!File.Exists(Path.Combine(q.Settings.Folder,"6 - Test.cbz")),"cancel");
var bad=Path.Combine(root,"broken.cbz");
using(var source=ZipFile.OpenRead(q.Jobs[0].File)){
    var raw=File.ReadAllBytes(q.Jobs[0].File);
    int pos=raw.AsSpan().IndexOf(png);
    raw[pos+20]^=1;
    File.WriteAllBytes(bad,raw);
}
try{ArchiveCheck.Verify(bad,3,default,_=>true);throw new Exception("corruption accepted");}
catch(Exception e) when(e is UserError or InvalidDataException){Check(true,"corrupt CBZ rejected");}
q.Dispose();
