using System.Security.Cryptography;
using System.Text;

namespace NativeShelf.Mobile;

// Only a validated gallery, opened in this pairing, can supply page URLs.
// No file paths, cookies, API keys, CDN grants or media URLs reach the client.
internal sealed partial class MobileCatalog
{
    internal sealed record Transfer(Book Book,bool Local,string Fingerprint,string Identity);
    readonly Dictionary<int,Transfer> transfers=[];
    internal object PrepareDevice(Book book,bool local,string identity="")
    {
        string input=string.Join('\n',book.Pages.Select(page=>page.Path));
        string fingerprint=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{book.Id}\n{book.NumPages}\n{book.UploadDate}\n{local}\n{identity}\n{input}")));
        lock(transfers)Remember(transfers,book.Id,new(book,local,fingerprint,identity),3);
        return new {book.Id,title=book.Summary.Title,pages=book.NumPages,local,fingerprint};
    }
    internal Transfer DeviceTransfer(MobileRequest r)
    {
        lock(transfers)
        {
            if(transfers.TryGetValue(r.Id,out var plan)&&r.Text==plan.Fingerprint&&r.Page<=plan.Book.NumPages)
                return plan;
        }
        throw new UserError("本次传输已失效，请点继续下载。",ErrorKind.Missing);
    }
    // Cache only small encoded previews, scoped to this grant. Always authorize
    // the incoming request first. Originals and local book pages are never here.
    sealed record Preview(byte[] Bytes,string Type,long Expires);
    readonly Dictionary<string,Preview> previews=new(StringComparer.Ordinal);
    long previewBytes;
    const long maxPreviewBytes=5*1024*1024;
    internal async Task<(byte[] Bytes,string Type)> Media(string path,Func<Task<(byte[] Bytes,string Type)>> load,CancellationToken ct)
    {
        // The owner may revoke a shared folder during an active pairing.
        if(path.Split('/') is [_,_,var key,_,_]&&int.TryParse(key,out var id)&&LocalBooks.Independent(id))
            return await load().ConfigureAwait(false);
        if(!path.Contains("/cover/",StringComparison.Ordinal)&&!path.Contains("/thumb/",StringComparison.Ordinal)
            &&!path.Contains("/poster/",StringComparison.Ordinal))return await load().ConfigureAwait(false);
        long now=Environment.TickCount64;
        lock(previews)
        {
            if(previews.TryGetValue(path,out var saved)&&saved.Expires>now)return (saved.Bytes,saved.Type);
        }
        var data=await load().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(data.Bytes.Length>512*1024)return data;
        lock(previews)
        {
            if(previews.Remove(path,out var old))previewBytes-=old.Bytes.Length;
            while(previews.Count>0&&(previewBytes+data.Bytes.Length>maxPreviewBytes||previews.Count>=160))
            {
                var earliest=previews.MinBy(p=>p.Value.Expires);
                previews.Remove(earliest.Key);previewBytes-=earliest.Value.Bytes.Length;
            }
            previews[path]=new(data.Bytes,data.Type,now+60000);previewBytes+=data.Bytes.Length;
        }
        return data;
    }
    internal void ClearPreviews(){lock(previews){previews.Clear();previewBytes=0;}}
}

internal static class DeviceTransfers
{
    internal static void Require(Catalog api)
    {
        if(api.Http.Offline)throw new UserError("离线时只能保存主机上已有的文件。",ErrorKind.Offline);
        api.Http.Rates.Network.Require(Feature.Pages);
        api.Http.Rates.Network.Require(Feature.Reader);
    }
    internal static async Task<(byte[] Bytes,string Type)> Fetch(Catalog api,string path,CancellationToken ct)
    {
        Require(api);
        using var use=NetworkScope.Enter(Feature.Pages,Urgency.Batch);
        return await ReadImage(api,path,false,ct).ConfigureAwait(false);
    }
    internal static async Task<(byte[] Bytes,string Type)> ReadImage(Catalog api,string path,bool thumb,CancellationToken ct)
    {
        if(!MediaAddress.ValidPath(path))throw new UserError("图片地址无效。");
        Servers? cdn=null;
        try{cdn=await api.Cdn(ct).ConfigureAwait(false);}
        catch(UserError e)when(e.Kind is ErrorKind.Format or ErrorKind.Network or ErrorKind.Missing){}
        var hosts=MediaAddress.Hosts(thumb?cdn?.ThumbServers:cdn?.ImageServers,thumb);
        byte[] bytes;
        Task<byte[]> Load(string host)=>api.Http.Media(new Uri(host+"/"+path.TrimStart('/')),ct);
        try{bytes=await Load(hosts[0]).ConfigureAwait(false);}
        catch(UserError e)when(hosts.Length>1&&e.Kind is ErrorKind.Network or ErrorKind.Missing)
        {bytes=await Load(hosts[1]).ConfigureAwait(false);}
        return (bytes,ImageFormat.Identify(bytes).Type);
    }
}

internal static class ImageFormat
{
    internal static (string Type,string Extension) Identify(ReadOnlySpan<byte> data)
    {
        if(data.Length>=16)
        {
            if(data is [0xFF,0xD8,0xFF,..])return ("image/jpeg",".jpg");
            if(data is [0x89,0x50,0x4E,0x47,0x0D,0x0A,0x1A,0x0A,..])return ("image/png",".png");
            if(data.StartsWith("RIFF"u8)&&data.Slice(8,4).SequenceEqual("WEBP"u8))return ("image/webp",".webp");
            if(data.StartsWith("GIF89a"u8)||data.StartsWith("GIF87a"u8))return ("image/gif",".gif");
            if(data.Slice(4,7).SequenceEqual("ftypavi"u8))return ("image/avif",".avif");
        }
        throw new UserError("此图片格式暂不支持。");
    }
}
