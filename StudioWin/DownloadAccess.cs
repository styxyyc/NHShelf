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
        var data=(await api.Details(job.Request.Id,false,ct)).Value;
        async Task<Uri> Grant(CancellationToken token){
            var wait=Wait;
            if(wait>TimeSpan.Zero)await Task.Delay(wait,token);
            return await api.Download(data.Id,token);
        }
        return await new NativeShelf.Bookshelf.Engine().Fetch(job,options,data,
            (path,t)=>catalog.Media(path,false,t),owner!=0 && api.Authorized?Grant:null,ct);
    }
}
