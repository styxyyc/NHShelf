// Restricted to native clients. Adapted from App/Mobile/MobileHost.cs (5.8).
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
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

}
internal sealed partial class MobileHost(MobileBackend backend) : IAsyncDisposable
{
    const int MaxJson=48*1024;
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
    readonly SemaphoreSlim commands=new(10);
    static readonly JsonSerializerOptions json=new(JsonSerializerDefaults.Web)
    {
        MaxDepth=12,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        NumberHandling=JsonNumberHandling.Strict,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow
    };
    internal LanInterface Adapter { get; private set; }=null!;
    internal string Url {get;private set;}="";
    internal int Port {get;private set;}
    internal string CookieName=>"nhs_"+Port;
    internal bool Running=>app is {} instance&&!instance.Lifetime.ApplicationStopping.IsCancellationRequested&&!stop.IsCancellationRequested;
    WebApplication? app;

    internal async Task Start(LanInterface nic,int port,Pairing.ITrustedDevices? trusted=null)
    {
        if(app!=null||stop.IsCancellationRequested)throw new InvalidOperationException();
        if(!nic.Allows(nic.Address) || !LanInterface.Available().Contains(nic))
            throw new UserError("此局域网地址不可用，请重新选择。");
        if((port is <1024 or >65535) && !(port==0&&nic.Address.Equals(IPAddress.Loopback)))
            throw new UserError("端口范围为 1024 到 65535。");
        if(BlockedPort(port))throw new UserError("浏览器不允许使用此端口，请改用 8787 或其他可用端口。");
        Adapter=nic;Port=port;
        if(port!=0)Url=$"http://{nic.Address}:{port}/";
        if(trusted!=null)Pairing.Restore(trusted);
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
        // A non-simple header plus a same-origin check blocks form submits.
        // No OPTIONS or CORS policy is enabled for third-party pages.
        if(post && (req.Headers["X-NHShelf"]!="mobile" || !req.HasJsonContentType()))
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
        if(!post||path!="/api/action"){await Fail(ctx,404,"页面不存在。");return;}
        if(!commands.Wait(0)){await Fail(ctx,429,"操作较多，请稍后重试。");return;}
        try
        {
            var request=await req.ReadFromJsonAsync<MobileRequest>(json,ct)??throw new JsonException();
            request.Validate();
            if(request.Op is not ("state" or "shelfSync"))throw new UserError("仅支持书架同步。");
            var value=await backend.Action(catalog,request,ct);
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
