using System.IO.Compression;
using Microsoft.AspNetCore.Http;
using NativeShelf.Mobile;

namespace NativeShelf.Mobile
{
    internal record MobileMedia(Pictures Pictures,string Path,bool Full,int Width)
    {
        internal static (string Type,string Extension) Identify(ReadOnlySpan<byte> data)=>ImageFormat.Identify(data);
        internal async Task<(byte[] Bytes,string Type)> Encode(CancellationToken ct)
        {
            if(Full)
            {
                var bytes=await Pictures.MobilePage(Path,ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return (bytes,Identify(bytes).Type);
            }
            var image=await Pictures.Get(Path,true,Width,ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            using var buffer=new MemoryStream();
            var encoder=new JpegBitmapEncoder{QualityLevel=89};
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(buffer);
            return (buffer.ToArray(),"image/jpeg");
        }
    }
    internal sealed record IndexedBook(string File,int Pages,string Title);
    internal static class MobileFiles
    {
        // A user's original ZIP may contain unrelated files. Return a new
        // image-only CBZ, never the containing directory or extra attachments.
        internal static async Task Send(HttpContext ctx,IndexedBook book,CancellationToken ct)
        {
            using var zip=ZipFile.OpenRead(book.File);
            var pages=Packages.MobileEntries(zip,book.Pages);
            string name=new(book.Title.Where(c=>!Path.GetInvalidFileNameChars().Contains(c)&&!char.IsControl(c)).Take(100).ToArray());
            if(name.Length==0)name="NHShelf";
            ctx.Response.ContentType="application/vnd.comicbook+zip";
            // ZipArchiveEntry writes a small data descriptor synchronously
            // even when its stream was opened and disposed asynchronously.
            // Scope this exception to the download response only.
            if(ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpBodyControlFeature>() is {} io)
                io.AllowSynchronousIO=true;
            ctx.Response.Headers.ContentDisposition="attachment; filename=\"NHShelf.cbz\"; filename*=UTF-8''"+Uri.EscapeDataString(name)+".cbz";
            await using var writer=await ZipArchive.CreateAsync(ctx.Response.Body,ZipArchiveMode.Create,true,null,ct);
            int n=0;
            foreach(var member in pages)
            {
                ct.ThrowIfCancellationRequested();
                var bytes=Packages.MobileBytes(member,ct);
                var item=writer.CreateEntry((++n).ToString("D5")+MobileMedia.Identify(bytes).Extension,CompressionLevel.NoCompression);
                await using var output=await item.OpenAsync(ct);
                await output.WriteAsync(bytes,ct);
            }
        }
    }
}

namespace NativeShelf.Core
{
    internal static partial class Packages
    {
        internal static ZipArchiveEntry[] MobileEntries(ZipArchive zip,int expected)=>Entries(zip,expected);
        internal static byte[] MobileBytes(ZipArchiveEntry member,CancellationToken ct)=>Bytes(member,ct);
    }
    internal sealed partial class Pictures
    {
        // Use the same on-disk originals, archive checks and transfer limits as
        // WPF. Preserve full resolution and animated formats for the browser.
        internal async Task<byte[]> MobilePage(string path,CancellationToken ct)
        {
            if(Packages.IsPackage(path)&&library!=null)
                return await Task.Run(()=>Archives.Read(Packages.Locate(library,path),ct),ct).ConfigureAwait(false);
            if(!MediaAddress.ValidPath(path))throw new UserError("图片路径无效。");
            path=path.TrimStart('/');
            string file=FileFor(path);
            var mutex=LockFor(path);
            await mutex.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                int version=Volatile.Read(ref epoch);
                try
                {
                    if(File.Exists(file)&&new FileInfo(file).Length<=64*1024*1024)
                    {
                        var cached=await File.ReadAllBytesAsync(file,ct).ConfigureAwait(false);
                        MobileMedia.Identify(cached);
                        return cached;
                    }
                }
                catch(Exception e)when(e is UserError or IOException or UnauthorizedAccessException){ }
                var bytes=await GetRemote(path,false,ct).ConfigureAwait(false);
                MobileMedia.Identify(bytes);
                ct.ThrowIfCancellationRequested();
                await SaveFile(file,bytes,version,ct).ConfigureAwait(false);
                return bytes;
            }
            finally {mutex.Release();}
        }
    }
}

namespace NativeShelf.UI
{
    public partial class Shell
    {
        static string LocalIdentity(IndexedBook file)
        {
            var info=new FileInfo(file.File);
            return $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        }
        internal async Task<object> MobileDeviceBook(MobileCatalog catalog,MobileRequest r,CancellationToken ct)
        {
            r.Confirmed();
            var known=MobileKnown(catalog,r.Id);
            if(Store.Find(r.Id)?.File!=null&&r.Source!="online")
            {
                var file=MobileFile("/book/"+r.Id);
                string identity=LocalIdentity(file);
                var book=await Task.Run(()=>Artwork.Archives.Describe(known,file.File,ct),ct);
                ct.ThrowIfCancellationRequested();
                return catalog.PrepareDevice(book,true,identity);
            }
            DeviceTransfers.Require(Api);
            Api.Http.Rates.Network.Require(Feature.Detail);
            using var purpose=NetworkScope.Enter(Feature.Pages,Urgency.Batch);
            var result=await Api.Details(r.SiteId(),false,ct);
            ct.ThrowIfCancellationRequested();
            return catalog.PrepareDevice(result.Value,false);
        }
        internal Task<(byte[] Bytes,string Type)> MobileDevicePage(MobileCatalog catalog,MobileRequest r,CancellationToken ct)
        {
            var plan=catalog.DeviceTransfer(r);
            if(!plan.Local)return DeviceTransfers.Fetch(Api,plan.Book.Pages[r.Page-1].Path,ct);
            var file=MobileFile("/book/"+r.Id);
            if(LocalIdentity(file)!=plan.Identity)throw new UserError("主机上的文件已变动，请重新开始。");
            return new MobileMedia(Artwork,Packages.LocalPath(r.Id,r.Page),true,0).Encode(ct);
        }
        internal IndexedBook MobileFile(string path)
        {
            if(!int.TryParse(path.AsSpan(6),System.Globalization.NumberStyles.None,null,out int id)||id<1||
                Store.Find(id) is not {File:{} file} entry || !LocalBooks.IndexedFile(file)||
                File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new UserError("本地文件已移走，请在电脑上重新打开。",ErrorKind.Missing);
            return new(file,entry.Card.NumPages,entry.Card.Title);
        }

        internal Task<MobileMedia> MobileImage(MobileCatalog catalog,string request,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if(request.Split('/') is not ["","media",var key,var kind,var n] || !int.TryParse(key,out int id)
                ||id<=0||!int.TryParse(n,out int page)||page is <1 or >20000)
                throw new UserError("图片地址无效。");
            string path="";
            var entry=Store.Find(id);
            bool local=kind is "local" or "mini";
            if(local||kind=="cover"&&entry?.File!=null)
            {
                if(entry?.File==null || entry.Card.NumPages>0&&page>entry.Card.NumPages)
                    throw new UserError("请重新打开本机作品。",ErrorKind.Missing);
                path=Packages.LocalPath(id,page);
            }
            else
            {
                if(!LocalBooks.ValidSiteId(id))throw new UserError("没有官网作品编号。");
                var book=catalog.Book(id,false);
                if(kind=="cover")path=catalog.Card(id)?.Thumbnail??entry?.Card.Thumbnail??"";
                else if(kind=="poster")path=book?.Cover.Path??"";
                else if(book!=null&&page<=book.NumPages&&kind is "page" or "thumb")
                {
                    var source=book.Pages[page-1];
                    path=kind=="page"?source.Path:source.Thumbnail;
                }
                if(!MediaAddress.ValidPath(path))throw new UserError("请重新载入作品。",ErrorKind.Missing);
            }
            return Task.FromResult(new MobileMedia(Artwork,path,kind is "page" or "local",kind switch{"poster"=>880,"cover"=>480,_=>320}));
        }

        internal async Task<object> MobileImport(string name,Stream body,CancellationToken ct)
        {
            if(name.Length is <5 or >140 || name!=Path.GetFileName(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                name.StartsWith('.') || !LocalBooks.Supported(name))
                throw new UserError("请选择有效的 CBZ 或图片 ZIP 文件。");
            var folder=Path.Combine(Store.Root,"mobile-books",Guid.NewGuid().ToString("N"));
            string file=LocalBooks.Normalize(Path.Combine(folder,name),true);
            await fileOpens.WaitAsync(ct);
            bool keep=false,created=false;
            try
            {
                Directory.CreateDirectory(folder);
                await using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                {
                    created=true;
                    await body.CopyToAsync(output,131072,ct);
                }
                var archive=await Task.Run(()=>{
                    var value=Packages.Probe(file,ct);
                    using var zip=ZipFile.OpenRead(file);
                    var items=Packages.MobileEntries(zip,value.Pages);
                    foreach(var member in items)
                    {
                        ct.ThrowIfCancellationRequested();
                        MobileMedia.Identify(Packages.MobileBytes(member,ct));
                    }
                    return value;
                },ct);
                ct.ThrowIfCancellationRequested();
                int previous=Desk.Books.ReaderState.Opened.FirstOrDefault(p=>p.Value.Signature==archive.Signature&&p.Value.Current()).Key;
                if(previous>0&&Store.Find(previous)?.File!=null)return new {id=previous,duplicate=true};
                int id=Desk.IncludeBook(archive);
                keep=true;
                if(Desk.MayCheckFile(id,archive)&&checkedFileMetadata.Add(archive.Signature))
                    MetadataCheck=CheckFileMetadata(MetadataCheck,id,archive,closing.Token);
                return new {id,duplicate=false};
            }
            finally
            {
                fileOpens.Release();
                if(!keep)
                {
                    try{if(created)File.Delete(file);Directory.Delete(folder);}
                    catch(Exception e)when(e is IOException or UnauthorizedAccessException){ }
                }
            }
        }
    }
}
