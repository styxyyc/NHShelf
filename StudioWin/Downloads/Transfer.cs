global using System.Net;
global using RustCore = NativeShelf.Core.RustCore;
using System.IO.Compression;
using Api=NativeShelf.Core;
using Shelf;
namespace NativeShelf.Bookshelf;

class PackageUnavailable(string reason):Exception(reason);
partial class Engine
{
    static readonly HttpClient http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
    static long hold;
    static Task Delay429(CancellationToken ct)=>Task.Delay((int)Math.Clamp(Interlocked.Read(ref hold)-Environment.TickCount64,0,300000),ct);
    static void PackageStatus(HttpResponseMessage response)
    {
        if((int)response.StatusCode==429)Interlocked.Exchange(ref hold,Environment.TickCount64+300000);
        if(response.StatusCode!=HttpStatusCode.OK)throw new PackageUnavailable("整包 HTTP "+(int)response.StatusCode);
    }
    // From App/Bookshelf/Engine.Book and QueueFiles.Available.
 static string Format(byte[] b){
  if(b.Length<16)return null;
  if(b[0]==255&&b[1]==216&&b[^2]==255&&b[^1]==217)return "jpg";
  if(b.AsSpan().StartsWith(new byte[]{137,80,78,71,13,10,26,10})&&b.AsSpan(^8).StartsWith("IEND"u8))return "png";
  if(b.AsSpan().StartsWith("GIF8"u8)&&b[^1]==59)return "gif";
  if(b.AsSpan().StartsWith("RIFF"u8)&&b.AsSpan(8).StartsWith("WEBP"u8)&&BitConverter.ToUInt32(b,4)+8==b.Length)return "webp";
  if(b.AsSpan(4).StartsWith("ftypavi"u8))return "avif";
  return null;
 }
    internal static string Available(string path, int id)
    {
        string tail = $" [NH-{id}].cbz";
        if (!path.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) tail = ".cbz";
        string candidate = path;
        for (int n = 2; Path.Exists(candidate); n++) candidate = path[..^tail.Length] + $" ({n})" + tail;
        return candidate;
    }

    internal async Task<string> Fetch(Job job, Options opt, Api.Book data,
        Func<string,CancellationToken,Task<byte[]>> media, Func<CancellationToken,Task<Uri>> grant, CancellationToken ct)
    {
        int id=job.Request.Id;
        var pages=data.Pages.OrderBy(p=>p.Number).ToArray();
        if(data.Id!=id || pages.Length!=data.NumPages || pages.Length is <1 or >20000 ||
            pages.Where((p,i)=>p.Number!=i+1).Any())throw new InvalidDataException("作品编号或页数不匹配");
        job.Metadata=data;
        var author=string.Join("、",data.Tags.Where(t=>t.Type=="artist").Select(t=>t.Name));
        if(author.Length>0)job.Author=author;
        string name=opt.ByArtist?$"[{job.Author}] {job.Request.Title}":job.Request.Title;
        name=string.Concat(name.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c).Take(130)).TrimEnd(' ','.');
        if(name.Length>0&&char.IsHighSurrogate(name[^1]))name=name[..^1];
        string target=Path.Combine(opt.Folder,opt.ByArtist?$"{name} [NH-{id}].cbz":$"{id} - {name}.cbz");
        Directory.CreateDirectory(opt.Folder);
        if(File.Exists(target)&&!opt.KeepBoth){
            ArchiveCheck.Verify(target,pages.Length,ct,b=>Format(b)!=null);
            return target;
        }
        var folder=Path.Combine(opt.Folder,".nh-cache",job.Key);
        Directory.CreateDirectory(folder);
        string tmp=Path.Combine(folder,Guid.NewGuid()+".tmp");
        var files=new (string file,string name)[pages.Length];
        try{
            if(grant!=null && opt.Package){
                var meter=new PackageMeter();
                await ReceivePackage(await grant(ct),null,tmp,meter,s=>{
                    job.Note=s;Interlocked.Exchange(ref job.Bytes,meter.Saved);
                },ct);
            }else{
                await Parallel.ForEachAsync(pages,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=opt.Images},async (page,token)=>{
                    var path=page.Path.TrimStart('/');
                    if(!Api.MediaAddress.ValidPath(path))throw new InvalidDataException("图片路径异常");
                    string stem=page.Number.ToString("D5");
                    string file=Path.Combine(folder,stem+"-"+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..16]+".page");
                    var ext=File.Exists(file)?Format(await File.ReadAllBytesAsync(file,token)):null;
                    if(ext==null){
                        byte[] bytes;
                        try{bytes=await media(path,token);}
                        catch(Api.UserError e) when(opt.Retry && e.Kind==Api.ErrorKind.Network){
                            await Task.Delay(1000,token);
                            bytes=await media(path,token);
                        }
                        ext=Format(bytes)??throw new InvalidDataException($"第 {page.Number} 页图片不完整");
                        Interlocked.Add(ref job.Bytes,bytes.Length);
                        await File.WriteAllBytesAsync(file+".tmp",bytes,token);
                        File.Move(file+".tmp",file,true);
                    }
                    files[page.Number-1]=(file,stem+"."+ext);
                    Interlocked.Increment(ref job.Done);
                });
                job.Note="正在打包 CBZ";
                using var fs=new FileStream(tmp,FileMode.CreateNew);
                using var z=new ZipArchive(fs,ZipArchiveMode.Create);
                foreach(var f in files){
                    ct.ThrowIfCancellationRequested();
                    z.CreateEntryFromFile(f.file,f.name,CompressionLevel.NoCompression);
                }
                if(opt.Metadata){
                    using var stream=z.CreateEntry("metadata.json").Open();
                    JsonSerializer.Serialize(stream,data);
                }
            }
            job.Note="正在校验";
            ArchiveCheck.Verify(tmp,pages.Length,ct,b=>Format(b)!=null);
            ct.ThrowIfCancellationRequested();
            target=Available(target,id);
            File.Move(tmp,target);
            foreach(var f in files)if(f.file!=null)Cleanup(f.file);
            return target;
        }finally{Cleanup(tmp);}
    }
    static void Cleanup(string file){
        try{File.Delete(file);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
}
