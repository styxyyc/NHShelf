using Microsoft.AspNetCore.Http;
using NativeShelf.Bookshelf;
using NativeShelf.UI;
using System.Windows.Threading;

namespace NativeShelf.Mobile;

internal sealed partial class MobileHost
{
    internal MobileHost(Shell window):this(new DesktopBackend(window)){}
}

internal sealed partial class MobileCatalog
{
    readonly Dictionary<int,SeriesReport> reports=[];
    internal void Keep(SeriesReport report)=>Remember(reports,report.Source.Id,report,32);
    internal SeriesReport? Report(int id)=>reports.GetValueOrDefault(id);
}

internal sealed class DesktopBackend(Shell window):MobileBackend
{
    // Only the dispatcher may touch a live Windows shelf. Keep encoding,
    // file streaming and network transfers off the UI thread.
    Task<T> Dispatch<T>(Func<Task<T>> work,CancellationToken ct,DispatcherPriority priority=DispatcherPriority.Background)=>
        window.Dispatcher.InvokeAsync(()=>{
            ct.ThrowIfCancellationRequested();
            return work();
        },priority,ct).Task.Unwrap();

    internal override Task<object> Action(MobileCatalog catalog,MobileRequest request,CancellationToken ct)=>
        Dispatch(()=>window.MobileAction(catalog,request,ct),ct,request.Op is "favorite" or "read"?DispatcherPriority.Normal:DispatcherPriority.Background);
    internal override async Task<(byte[] Bytes,string Type)> Image(MobileCatalog catalog,string path,CancellationToken ct)
    {
        bool visible=(path.Contains("/page/")||path.Contains("/local/"))&&NetworkScope.Purpose(Feature.None)!=Feature.Preload;
        var media=await Dispatch(()=>window.MobileImage(catalog,path,ct),ct,visible?DispatcherPriority.Normal:DispatcherPriority.Background).ConfigureAwait(false);
        return await media.Encode(ct).ConfigureAwait(false);
    }
    internal override Task<object> Import(string name,Stream body,CancellationToken ct)=>
        Dispatch(()=>window.MobileImport(name,body,ct),ct);
    internal override async Task Export(HttpContext ctx,string path,CancellationToken ct)
    {
        var file=await Dispatch(()=>Task.FromResult(window.MobileFile(path)),ct).ConfigureAwait(false);
        await MobileFiles.Send(ctx,file,ct).ConfigureAwait(false);
    }
    internal override Task<(byte[] Bytes,string Type)> DevicePage(MobileCatalog catalog,MobileRequest request,CancellationToken ct)=>
        Dispatch(()=>window.MobileDevicePage(catalog,request,ct),ct);
}
