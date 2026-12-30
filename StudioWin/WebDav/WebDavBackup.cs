using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Shelf.Backup;

namespace Shelf.WebDav;

internal sealed record RemoteBackup(string Name, long? Bytes, DateTimeOffset? Modified);

// One short-lived instance per settings session. Never persist the endpoint or authentication header.
internal sealed class WebDavBackup : IDisposable
{
    const int MaxBackup = 32 * 1024 * 1024;
    static readonly XNamespace Dav = "DAV:";
    static readonly HttpMethod PropFind = new("PROPFIND");
    readonly Uri directory;
    readonly SocketsHttpHandler transport = new() {
        AllowAutoRedirect=false, UseCookies=false, ConnectTimeout=TimeSpan.FromSeconds(15)
    };
    readonly HttpClient client;

    internal WebDavBackup(Uri folder, string username, string password)
    {
        if (!folder.IsAbsoluteUri || folder.Scheme != Uri.UriSchemeHttps ||
            folder.UserInfo.Length != 0 || folder.Query.Length != 0 || folder.Fragment.Length != 0)
            throw new ArgumentException("请填写不含凭据、查询或片段的 HTTPS 目录地址。");
        if (string.IsNullOrWhiteSpace(username) || username.Contains(':') || string.IsNullOrEmpty(password))
            throw new ArgumentException("请填写用户名和应用密码。");
        directory = folder.AbsolutePath.EndsWith('/') ? folder : new Uri(folder.AbsoluteUri+"/");
        client = new HttpClient(transport);
        var raw = Encoding.UTF8.GetBytes(username+":"+password);
        try { client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",Convert.ToBase64String(raw)); }
        finally { CryptographicOperations.ZeroMemory(raw); }
    }

    public void Dispose() => client.Dispose();

    static bool ValidName(string name) => name is { Length: > 9 and <= 255 } &&
        !name.StartsWith('.') && name.EndsWith(".nhbackup",StringComparison.OrdinalIgnoreCase) &&
        name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')');

    Uri Child(string name)
    {
        if (!ValidName(name)) throw new ArgumentException("请选择当前目录中的备份文件。");
        return new Uri(directory,Uri.EscapeDataString(name));
    }

    async Task<HttpResponseMessage> Send(HttpRequestMessage request, HttpStatusCode expected, CancellationToken token)
    {
        var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token)
            .ConfigureAwait(false);
        if (response.StatusCode == expected) return response;
        var status = response.StatusCode;
        response.Dispose();
        if (status == HttpStatusCode.PreconditionFailed)
            throw new IOException("服务器已有同名文件，未重试或覆盖。");
        throw new HttpRequestException($"WebDAV 请求未完成，HTTP {(int)status}。",null,status);
    }

    static bool Ok(XElement properties)
    {
        var parts = ((string)properties.Element(Dav+"status"))?.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        return parts is { Length: >= 2 } && parts[1] == "200";
    }

    internal async Task CheckAsync(CancellationToken token = default) =>
        await Inspect(false,token).ConfigureAwait(false);

    internal Task<RemoteBackup[]> ListAsync(CancellationToken token = default) => Inspect(true,token);

    async Task<RemoteBackup[]> Inspect(bool list, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var request = new HttpRequestMessage(PropFind,directory);
        request.Headers.Add("Depth",list ? "1" : "0");
        request.Content = new StringContent("""
            <propfind xmlns="DAV:"><prop><resourcetype/><getcontentlength/><getlastmodified/></prop></propfind>
            """,Encoding.UTF8,"application/xml");
        using var response = await Send(request,HttpStatusCode.MultiStatus,timeout.Token).ConfigureAwait(false);
        const int limit = 2 * 1024 * 1024;
        await response.Content.LoadIntoBufferAsync(limit,timeout.Token).ConfigureAwait(false);
        using var body = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var reader = XmlReader.Create(body,new XmlReaderSettings {
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=limit
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != Dav+"multistatus") throw new InvalidDataException("无效的 WebDAV 目录响应。");
        var results = new Dictionary<string,RemoteBackup>(StringComparer.Ordinal);
        bool found = false;
        foreach (var item in root.Elements(Dav+"response"))
        {
            timeout.Token.ThrowIfCancellationRequested();
            string href = (string)item.Element(Dav+"href");
            if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(directory,href,out var uri) ||
                uri.Scheme != directory.Scheme || uri.IdnHost != directory.IdnHost || uri.Port != directory.Port ||
                uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0) continue;
            var props = item.Elements(Dav+"propstat").Where(Ok).Elements(Dav+"prop").ToArray();
            var type = props.Elements(Dav+"resourcetype").FirstOrDefault();
            if (type == null) continue;
            if (type.Element(Dav+"collection") != null)
            {
                if (uri.AbsolutePath.TrimEnd('/') == directory.AbsolutePath.TrimEnd('/')) found = true;
                continue;
            }
            if (!list || !uri.AbsolutePath.StartsWith(directory.AbsolutePath,StringComparison.Ordinal)) continue;
            string name = Uri.UnescapeDataString(uri.AbsolutePath[directory.AbsolutePath.Length..]);
            if (!ValidName(name)) continue;
            long? size = long.TryParse((string)props.Elements(Dav+"getcontentlength").FirstOrDefault(),out var n) ? n : null;
            if (size is < 65 or > MaxBackup) continue;
            DateTimeOffset? date = DateTimeOffset.TryParse((string)props.Elements(Dav+"getlastmodified").FirstOrDefault(),out var t) ? t : null;
            results[name] = new(name,size,date);
        }
        if (!found) throw new InvalidDataException("未确认 WebDAV 目录，请核对地址和权限。");
        return results.Values.OrderByDescending(b=>b.Modified).ThenByDescending(b=>b.Name,StringComparer.Ordinal).ToArray();
    }

    internal async Task<RemoteBackup> UploadAsync(AccountBackup backup, string recoveryCode,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        string name = $"NHShelf-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.nhbackup";
        using var staging = new Staging();
        await Task.Run(()=>backup.Export(staging.Path,recoveryCode),token).ConfigureAwait(false);
        using var input = File.OpenRead(staging.Path);
        return await CreateAsync(name,input,token).ConfigureAwait(false);
    }

    internal async Task<RemoteBackup> UploadSyncAsync(RestorePreview plan,string code,CancellationToken token=default)
    {
        var bytes=await Task.Run(()=>plan.Source.SealSync(plan,code),token).ConfigureAwait(false);
        using var input=new MemoryStream(bytes,false);
        return await CreateAsync($"NHShelf-Sync-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.nhbackup",input,token).ConfigureAwait(false);
    }

    async Task<RemoteBackup> CreateAsync(string name,Stream input,CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put,Child(name));
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        request.Content = new StreamContent(input);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await Send(request,HttpStatusCode.Created,token).ConfigureAwait(false);
        return new(name,input.Length,response.Headers.Date);
    }

    internal async Task<RestorePreview> DownloadPreviewAsync(string name, AccountBackup backup,
        string recoveryCode, CancellationToken token = default, bool sync=false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,Child(name));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        using var response = await Send(request,HttpStatusCode.OK,timeout.Token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is < 65 or > MaxBackup)
            throw new InvalidDataException("备份长度不正确。");
        using var staging = new Staging();
        using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        byte[] magic = new byte[5];
        await input.ReadExactlyAsync(magic,timeout.Token).ConfigureAwait(false);
        if (!magic.AsSpan().SequenceEqual("NHSF1"u8)) throw new InvalidDataException("服务器没有返回加密备份。");
        await using (var output = new FileStream(staging.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
        {
            await output.WriteAsync(magic,timeout.Token).ConfigureAwait(false);
            byte[] buffer = new byte[65536];
            int read;
            while ((read = await input.ReadAsync(buffer,timeout.Token).ConfigureAwait(false)) != 0)
            {
                if (output.Position+read > MaxBackup) throw new InvalidDataException("备份超过 32 MiB。");
                await output.WriteAsync(buffer.AsMemory(0,read),timeout.Token).ConfigureAwait(false);
            }
        }
        return await Task.Run(()=>backup.Preview(staging.Path,recoveryCode,sync),token).ConfigureAwait(false);
    }

    // The remote name is never used as a local path. Only this operation's temporary ciphertext is removed.
    sealed class Staging : IDisposable
    {
        readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("NHShelf-WebDav-");
        internal string Path => System.IO.Path.Combine(folder.FullName,"transfer.nhbackup");
        public void Dispose()
        {
            File.Delete(Path);
            folder.Delete();
        }
    }
}
