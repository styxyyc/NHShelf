using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Api=NativeShelf.Core;

namespace Shelf;

// The detail survives opening the reader. Its previews end on replacement or dismissal.
internal sealed class DetailSession(Book book,int start,CancellationToken account) : IDisposable
{
    readonly CancellationTokenSource lifetime=CancellationTokenSource.CreateLinkedTokenSource(account);
    readonly Dictionary<int,ImageSource> strip=[];
    internal const int StripSize=8;
    internal Book Book {get;}=book;
    internal bool Pending {get;}=book.Data==null;
    internal int Start {get;private set;}=start;
    internal CancellationToken Token=>lifetime.Token;
    internal void ToggleStart()=>Start=Start==1?Math.Clamp(Book.LastPage,1,Math.Max(1,Book.Pages-StripSize+1)):1;
    internal ImageSource Cached(int page)=>strip.GetValueOrDefault(page);

    internal async Task<ImageSource> LoadPreview(Api.PageImage page,OnlineCatalog catalog,bool thumbnailOnly,CancellationToken token)
    {
        using var priority=Api.NetworkScope.Enter(Api.Feature.Hover,Api.Urgency.Batch);
        byte[] bytes;
        if(Book.LocalPath is string path){
            using var archive=await Task.Run(()=>new Reading.Archive(path),token);
            bytes=await archive.PreviewAsync(page.Number,token);
        }else{
            bool thumb=Api.MediaAddress.ValidPath(page.Thumbnail);
            if(thumbnailOnly && !thumb)return null;
            bytes=await catalog.Media(thumb?page.Thumbnail:page.Path,thumb,token);
        }
        token.ThrowIfCancellationRequested();
        using var stream=new MemoryStream(bytes);
        using var random=stream.AsRandomAccessStream();
        var image=new BitmapImage{DecodePixelWidth=224};
        await image.SetSourceAsync(random);
        token.ThrowIfCancellationRequested();
        if(!thumbnailOnly && strip.Count<2*StripSize)strip[page.Number]=image;
        return image;
    }

    public void Dispose(){
        lifetime.Cancel();
        lifetime.Dispose();
        strip.Clear();
    }
}
