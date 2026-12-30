using Api=NativeShelf.Core;

namespace Shelf;

// Scoped to one verified session. Keep this instance with the submitted jobs.
// API keys and temporary delivery URLs never cross the download boundary.
internal sealed class DownloadAccess(Api.Catalog api,int owner,CancellationToken session)
{
    internal int Owner=>owner;
    internal TimeSpan Wait=>api.Http.Rates.DownloadWait;
    internal async Task Transfer(int gallery,Stream destination,Action<long,long?> report,CancellationToken cancel)
    {
        if(owner==0 || !api.Authorized)throw new Api.UserError("请先登录网站账户。",Api.ErrorKind.Auth);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(session,cancel);
        linked.Token.ThrowIfCancellationRequested();
        var location=await api.Download(gallery,linked.Token);
        await api.Http.StreamFile(location,destination,report,linked.Token);
    }
}
