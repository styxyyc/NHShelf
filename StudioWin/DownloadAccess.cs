using Api=NativeShelf.Core;

namespace Shelf;

// Scoped to one verified session. Keep this instance with the submitted jobs.
// API keys and temporary delivery URLs never cross the download boundary.
internal sealed class DownloadAccess(Api.Catalog api,int owner,CancellationToken session)
{
    internal int Owner=>owner;
    internal TimeSpan Wait=>api.Http.Rates.DownloadWait;
    internal async Task<string> Transfer(Job job,Options options,OnlineCatalog catalog,CancellationToken cancel)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(session,cancel);
        var ct=linked.Token;
        ct.ThrowIfCancellationRequested();
        using var scope=Api.NetworkScope.Enter(Api.Feature.Download);
        bool authorized=owner!=0 && api.Authorized;
        if(options.Method==DownloadMode.Official && !authorized)
            throw new Api.UserError("官网整包需要登录并获得下载权限，请登录或改用逐页下载。");
        var data=(await api.Details(job.Request.Id,false,ct)).Value;
        async Task<Uri> Grant(CancellationToken token){
            var wait=Wait;
            if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
            return await api.Download(data.Id,token);
        }
        // Respect site-wide backoff. A local package-only allowance is independent of page access.
        bool offer=authorized && (options.Method!=DownloadMode.Automatic || Wait<=TimeSpan.Zero);
        return await new NativeShelf.Bookshelf.Engine().Fetch(job,options,data,
            (path,t)=>catalog.Media(path,false,t),offer?Grant:null,ct);
    }
}
