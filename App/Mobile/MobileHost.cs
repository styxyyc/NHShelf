using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json.Serialization;

namespace NativeShelf.Mobile;

// Shared contract between the local HTTP service and the desktop library.
internal abstract class MobileBackend
{
    internal abstract Task<object> Action(MobileCatalog catalog,MobileRequest request,CancellationToken ct);
    internal abstract Task<(byte[] Bytes,string Type)> Image(MobileCatalog catalog,string path,CancellationToken ct);
    internal abstract Task<(byte[] Bytes,string Type)> DevicePage(MobileCatalog catalog,MobileRequest request,CancellationToken ct);
    internal virtual Task<object> Import(string name,Stream body,CancellationToken ct)=>throw new UserError("请从本机文件打开。");
    internal virtual Task Export(HttpContext ctx,string path,CancellationToken ct)=>throw new UserError("主机没有此文件。",ErrorKind.Missing);
}
internal sealed partial class MobileHost(MobileBackend backend) : IAsyncDisposable
{
    const int MaxJson=48*1024;
    internal const int MaxUpload=512*1024*1024;
    internal const int DefaultPort=8787;
    // Browsers reject these HTTP ports even on a healthy loopback server.
    // https://fetch.spec.whatwg.org/#port-blocking
    internal static bool BlockedPort(int port)=>port is 1719 or 1720 or 1723 or 2049 or 3659 or 4045 or 4190 or 5060 or 5061 or
        6000 or 6566 or >=6665 and <=6669 or 6679 or 6697 or 10080;
    internal static void UseBrowserPorts(IServiceCollection services)
    {
        services.Configure<SocketTransportOptions>(options=>options.CreateBoundListenSocket=endpoint=>{
            for(int attempt=0;attempt<32;attempt++)
            {
                var socket=SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
                if(endpoint is not IPEndPoint {Port:0}||socket.LocalEndPoint is not IPEndPoint bound||!BlockedPort(bound.Port))
                    return socket;
                socket.Dispose();
            }
            throw new IOException("No browser-compatible port");
        });
    }
    internal readonly Pairing Pairing=new();
    internal Action<Exception>? OnError {get;set;}
    readonly CancellationTokenSource stop=new();
    readonly SemaphoreSlim images=new(4), readerImages=new(2),readerPreloads=new(2),commands=new(10), imports=new(1),exports=new(2);
    static readonly JsonSerializerOptions json=new(JsonSerializerDefaults.Web)
    {
        MaxDepth=12,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        NumberHandling=JsonNumberHandling.Strict,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    static readonly WebAssets web=new(Assets());
    internal LanInterface Adapter { get; private set; }=null!;
    internal string Url {get;private set;}="";
    internal int Port {get;private set;}
    internal string CookieName=>"nhs_"+Port;
    internal static string WebVersion=>web.Build;
    internal string ScanUrl=>Url+(Pairing.CanRemember?"#trust=":"#")+Pairing.Current.Scan;
    internal bool Running=>app is {} instance&&!instance.Lifetime.ApplicationStopping.IsCancellationRequested&&!stop.IsCancellationRequested;
    WebApplication? app;

    static Dictionary<string,(byte[],string)> Assets()
    {
        var assembly=typeof(MobileHost).Assembly;
        const string prefix="NHShelf.Web.";
        Dictionary<string,(byte[],string)> result=new(StringComparer.Ordinal);
        foreach(string file in assembly.GetManifestResourceNames().Where(s=>s.StartsWith(prefix,StringComparison.Ordinal)))
        {
            string type=Path.GetExtension(file) switch
            {
                ".html"=>"text/html; charset=utf-8",".css"=>"text/css; charset=utf-8",
                ".js"=>"text/javascript; charset=utf-8",".svg"=>"image/svg+xml",
                ".webmanifest"=>"application/manifest+json; charset=utf-8",_=>""
            };
            if(type=="")continue;
            using var source=assembly.GetManifestResourceStream(file)!;
            using var buffer=new MemoryStream();
            source.CopyTo(buffer);
            result["/"+file[prefix.Length..]]=(buffer.ToArray(),type);
        }
        result["/"]=result["/index.html"];
        // Serve the original 256 px PNG from the app icon for Home Screen links.
        using var icon=assembly.GetManifestResourceStream("NHShelf.Tray.ico");
        if(icon!=null)
        {
            using var reader=new BinaryReader(icon);
            reader.ReadUInt32();
            int count=reader.ReadUInt16();
            for(int i=0;i<count;i++)
            {
                int width=reader.ReadByte();
                _=reader.ReadBytes(7);
                int length=reader.ReadInt32(),offset=reader.ReadInt32();
                if(width!=0||length<=0||offset<0||offset+length>icon.Length)continue;
                icon.Position=offset;
                result["/apple-touch-icon.png"]=(reader.ReadBytes(length),"image/png");
                break;
            }
        }
        return result;
    }
    internal async Task Start(LanInterface nic,int port,Pairing.ITrustedDevices? trusted=null)
    {
        if(app!=null||stop.IsCancellationRequested)throw new InvalidOperationException();
        if(!nic.Allows(nic.Address) || !LanInterface.Available().Contains(nic))
            throw new UserError("此局域网地址不可用，请重新选择。");
        if((port is <1024 or >65535) && !(port==0&&nic.Address.Equals(IPAddress.Loopback)))
            throw new UserError("端口范围为 1024 到 65535。");
        if(BlockedPort(port))throw new UserError("浏览器不允许使用此端口，请改用 8787 或其他可用端口。");
        Adapter=nic;Port=port;
        if(trusted!=null)Pairing.Restore(trusted);
        if(port!=0)Url=$"http://{nic.Address}:{port}/";
        var builder=WebApplication.CreateEmptyBuilder(new WebApplicationOptions{Args=[],ApplicationName=typeof(MobileHost).Assembly.GetName().Name});
        builder.Logging.ClearProviders();
        if(port==0)UseBrowserPorts(builder.Services);
        builder.WebHost.UseKestrel(options=>{
            options.AddServerHeader=false;
            options.Limits.MaxConcurrentConnections=64;
            options.Limits.MaxRequestBodySize=MaxJson;
            options.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(8);
            options.Limits.KeepAliveTimeout=TimeSpan.FromSeconds(45);
            options.Listen(nic.Address,port,item=>item.Protocols=HttpProtocols.Http1);
        });
        var host=app=builder.Build();
        host.Run(Serve);
        await host.StartAsync(stop.Token).ConfigureAwait(false);
        if(port==0)
        {
            var address=host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            Port=new Uri(address).Port;
            Url=$"http://{nic.Address}:{Port}/";
        }

    }

    static void Headers(HttpResponse response)
    {
        var h=response.Headers;
        h["X-NHShelf-Web"]=web.Build;
        h.CacheControl="no-store, private";
        h["X-Content-Type-Options"]="nosniff";
        h["Referrer-Policy"]="no-referrer";
        h["X-Frame-Options"]="DENY";
        h["Cross-Origin-Resource-Policy"]="same-origin";
        h["Permissions-Policy"]="camera=(), microphone=(), geolocation=()";
        h["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'; object-src 'none'";
    }
    static Task Reply(HttpContext ctx,object payload,int status=200)
    {
        ctx.Response.StatusCode=status;
        return ctx.Response.WriteAsJsonAsync(payload,json,ctx.RequestAborted);
    }
    static Task Fail(HttpContext ctx,int status,string message)=>Reply(ctx,new {error=message},status);
    static async Task Bytes(HttpContext ctx,byte[] bytes,string type,CancellationToken ct)
    {
        ctx.Response.ContentLength=bytes.Length;ctx.Response.ContentType=type;
        await ctx.Response.Body.WriteAsync(bytes,ct);
    }

    async Task Serve(HttpContext ctx)
    {
        Headers(ctx.Response);
        try{await ProcessRequest(ctx).ConfigureAwait(false);}
        catch(Exception e) when(e is not OutOfMemoryException)
        {
            if(ctx.RequestAborted.IsCancellationRequested || ctx.Response.HasStarted || stop.IsCancellationRequested)
            {ctx.Abort();return;}
            if(ctx.Items.TryGetValue(typeof(Pairing),out var authorization)&&authorization is CancellationToken {IsCancellationRequested:true})
            {await Fail(ctx,401,"配对已断开。");return;}
            OnError?.Invoke(e);
            var (code,message)=e switch
            {
                Microsoft.AspNetCore.Http.BadHttpRequestException bad=>(bad.StatusCode,"请求过大或格式有误。"),
                JsonException=>(400,"请求内容无法识别。"),
                UserError err=>(err.Kind==ErrorKind.Missing?404:422,SafeMessage(err.Message)),
                Bookshelf.Halt hold=>(422,SafeMessage(hold.Message)),
                InvalidDataException=>(422,"文件已损坏或不是可用的图片压缩包。"),
                IOException or UnauthorizedAccessException=>(422,"文件读写失败，请在电脑端检查空间和目录权限。"),
                OperationCanceledException=>(408,"请求已取消或超时。"),
                _=>(500,"电脑端未完成此操作，请稍后重试。")
            };
            await Fail(ctx,code,message);
        }
    }
    internal static string SafeMessage(string? s)
    {
        if(string.IsNullOrEmpty(s))return "";
        if(s.Length>400 || s.Contains('\\') || s.Contains("://") || s.Contains("Authorization",StringComparison.OrdinalIgnoreCase))
            return "请在电脑端查看详细信息。";
        return s;
    }
    async Task ProcessRequest(HttpContext ctx)
    {
        var req=ctx.Request;
        var peer=ctx.Connection.RemoteIpAddress;
        string path=req.Path.Value??"";
        bool post=HttpMethods.IsPost(req.Method);
        if(!Adapter.Allows(peer)||req.Host.Value!=$"{Adapter.Address}:{Port}"||
            req.Headers.Origin.Count>0&&req.Headers.Origin.ToString()!=Url.TrimEnd('/')||
            req.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site"||
            req.Headers.ContainsKey("Forwarded")||req.Headers.Keys.Any(k=>k.StartsWith("X-Forwarded-",StringComparison.OrdinalIgnoreCase)))
        { await Fail(ctx,403,"仅供同一局域网内的设备直接访问。");return; }
        if(!post&&!HttpMethods.IsGet(req.Method))
        { await Fail(ctx,405,"请求方式无效。");return; }
        if(!post&&web.TryGet(path,out var asset))
        {
            ctx.Response.Headers.CacheControl=asset.Immutable?"public,max-age=31536000,immutable":"no-cache, must-revalidate";
            var data=asset.Bytes;
            string tag=asset.Tag;
            if(asset.Gzip!=null||asset.Brotli!=null)
            {
                ctx.Response.Headers.Vary="Accept-Encoding";
                var formats=req.GetTypedHeaders().AcceptEncoding;
                double Quality(string coding)=>formats?.Where(i=>i.Value.Equals(coding,StringComparison.OrdinalIgnoreCase))
                    .Select(i=>i.Quality??1).DefaultIfEmpty(0).Max()??0;
                double br=Quality("br"),gz=Quality("gzip");
                if(asset.Brotli!=null&&br>0&&(asset.Gzip==null||br>=gz))
                {
                    data=asset.Brotli;tag=tag[..^1]+"-br\"";
                    ctx.Response.Headers.ContentEncoding="br";
                }
                else if(asset.Gzip!=null&&gz>0)
                {
                    data=asset.Gzip;tag=tag[..^1]+"-gz\"";
                    ctx.Response.Headers.ContentEncoding="gzip";
                }
            }
            ctx.Response.Headers.ETag=tag;
            if(req.Headers.IfNoneMatch.ToString()==tag){ctx.Response.StatusCode=304;return;}
            await Bytes(ctx,data,asset.Type,ctx.RequestAborted);return;
        }
        // A non-simple header plus a same-origin check blocks form submits.
        // No OPTIONS or CORS policy is enabled for third-party pages.
        if(post && (req.Headers["X-NHShelf"]!="mobile" || path!="/api/import"&&!req.HasJsonContentType()))
        { await Fail(ctx,403,"请使用本机提供的手机页面。");return; }
        string? login=Pairing.CanRemember?Url:null;
        if(!post&&path=="/api/pair-options")
        {
            await Reply(ctx,PairOptions());return;
        }
        if(post && path=="/api/pair")
        {
            var request=await req.ReadFromJsonAsync<PairRequest>(json,ctx.RequestAborted);
            bool remember=request?.Remember==true;
            int days=request?.TrustDays??Pairing.TrustDays;
            if(request?.TrustDays!=null&&(!remember||!Pairing.TrustPeriods.Contains(days)))
            {await Fail(ctx,422,"请选择有效的信任时长。");return;}
            if(remember&&!Pairing.CanRemember)
            {await Fail(ctx,422,"主机尚未允许信任此设备。请关闭此选项或在主机上启用。");return;}
            var agent=req.Headers.UserAgent.ToString();
            var kind=new[]{"iPhone","iPad","Android","Windows","Macintosh"}.FirstOrDefault(s=>agent.Contains(s,StringComparison.OrdinalIgnoreCase));
            var (newKey,limited)=Pairing.TryPair(request?.Code??"",peer!,login,remember,kind=="Macintosh"?"Mac":kind,days);
            if(newKey==null)
            {
                await Fail(ctx,limited?429:401,limited?"尝试次数过多，请稍等一分钟。":"配对码已失效或输入有误，请查看电脑上的新码。");return;
            }
            IssueCookie(ctx,newKey,remember,days);
            if(request?.IncludeState==true&&Pairing.Authorize(newKey,peer!,out var active,out var initial,login))
            {
                // Pairing already succeeded. A transient state error should
                // cause a normal state request instead of consuming a new code.
                using var paired=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,stop.Token,active);
                object? state=null;
                try{state=await backend.Action(initial,new MobileRequest{Op="state"},paired.Token);}
                catch(Exception ex)when(ex is not (OperationCanceledException or OutOfMemoryException)){OnError?.Invoke(ex);}
                paired.Token.ThrowIfCancellationRequested();
                await Reply(ctx,new {ok=true,state});return;
            }
            await Reply(ctx,new {ok=true});return;
        }
        string? key=req.Cookies[CookieName];
        if(!Pairing.Authorize(key,peer!,out var grant,out var catalog,login))
        {await Reply(ctx,new{error="请先与电脑配对。",pair=PairOptions()},401);return;}
        ctx.Items[typeof(Pairing)]=grant;
        if(post && path=="/api/logout")
        {
            Pairing.Logout(key!,login);
            ctx.Response.Cookies.Delete(CookieName,new CookieOptions{Path="/",SameSite=SameSiteMode.Strict});
            await Reply(ctx,new {ok=true,pair=PairOptions()});return;
        }
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted,stop.Token,grant);
        var ct=linked.Token;
        if(post && path=="/api/import")
        {
            if(req.ContentLength is not (>0 and <=MaxUpload) || req.ContentType!="application/octet-stream")
            {await Fail(ctx,413,"请上传 512 MB 以内的 CBZ 或图片 ZIP。");return;}
            var limit=ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if(limit is {IsReadOnly:false})limit.MaxRequestBodySize=MaxUpload;
            if(!imports.Wait(0)){await Fail(ctx,409,"另一份文件正在导入，请稍后再试。");return;}
            try
            {
                var name=Uri.UnescapeDataString(req.Headers["X-Book-Name"].ToString());
                var result=await backend.Import(name,req.Body,ct);
                await Reply(ctx,result);
            }
            finally {imports.Release();}
            return;
        }
        if(!post && path.StartsWith("/media/",StringComparison.Ordinal))
        {
            bool full=path.Contains("/page/",StringComparison.Ordinal)||path.Contains("/local/",StringComparison.Ordinal);
            bool preload=full&&req.Query["preload"]=="1";
            var slots=preload?readerPreloads:full?readerImages:images;
            await slots.WaitAsync(ct);
            try
            {
                async Task<(byte[] Bytes,string Type)> Load()
                {
                    using var scope=preload?NetworkScope.Enter(Feature.Preload):null;
                    var image=await backend.Image(catalog,path,ct).ConfigureAwait(false);
                    if(!full)return image;
                    return await DisplayImages.ForScreen(image,req.Query["display"],!full,ct).ConfigureAwait(false);
                }
                var data=await catalog.Media(path,Load,ct);
                grant.ThrowIfCancellationRequested();
                await Bytes(ctx,data.Bytes,data.Type,ct);
            }
            finally {slots.Release();}
            return;
        }
        if(!post && path.StartsWith("/book/",StringComparison.Ordinal))
        {
            await exports.WaitAsync(ct);
            try
            {
                await backend.Export(ctx,path,ct);
            }
            finally {exports.Release();}
            return;
        }
        if(post&&path=="/api/device-page")
        {
            if(!exports.Wait(0)){await Fail(ctx,429,"正在传送其他文件，请稍后继续。");return;}
            try
            {
                var request=await req.ReadFromJsonAsync<MobileRequest>(json,ct)??throw new JsonException();
                request.Validate();
                if(request.Op!="devicePage")throw new UserError("下载请求无效。");
                var data=await backend.DevicePage(catalog,request,ct);
                ct.ThrowIfCancellationRequested();
                await Bytes(ctx,data.Bytes,data.Type,ct);
            }
            finally {exports.Release();}
            return;
        }
        if(!post||path!="/api/action"){await Fail(ctx,404,"页面不存在。");return;}
        if(!commands.Wait(0)){await Fail(ctx,429,"操作较多，请稍后重试。");return;}
        try
        {
            var request=await req.ReadFromJsonAsync<MobileRequest>(json,ct)??throw new JsonException();
            request.Validate();
            var value=await backend.Action(catalog,request,ct);
            if(request.Op=="setting"&&request.View=="clear")Pairing.ClearPreviews();
            ct.ThrowIfCancellationRequested();
            grant.ThrowIfCancellationRequested();
            // Browsers cap cookie lifetime. Refresh only an authorized
            // non-expiring grant, never a fixed term or a temporary one.
            if(request.Op=="state"&&catalog.Permanent)IssueCookie(ctx,key!,true,0);
            await Reply(ctx,value);
        }
        finally {commands.Release();}
    }
    object PairOptions()=>new{days=Pairing.CanRemember?Pairing.TrustDays:0,
        periods=Pairing.CanRemember?Pairing.TrustPeriods:[]};
    void IssueCookie(HttpContext ctx,string key,bool remember,int days)=>ctx.Response.Cookies.Append(CookieName,key,
        new CookieOptions{HttpOnly=true,SameSite=SameSiteMode.Strict,
            Path="/",MaxAge=Pairing.Lifetime(remember,days)});
    sealed record PairRequest(string Code,bool Remember=false,int? TrustDays=null,bool IncludeState=false);
    internal void DisconnectAll()=>Pairing.Revoke();
    internal void Cancel()
    {
        if(stop.IsCancellationRequested)return;
        Pairing.Revoke(close:true);
        stop.Cancel();
    }
    public async ValueTask DisposeAsync()
    {
        Cancel();
        var old=Interlocked.Exchange(ref app,null);
        if(old==null)return;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try{await old.StopAsync(timeout.Token).ConfigureAwait(false);}
        catch(OperationCanceledException){ }
        finally{await old.DisposeAsync().ConfigureAwait(false);}
    }
}
