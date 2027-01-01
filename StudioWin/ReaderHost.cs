using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Shelf.Reading;
using Api=NativeShelf.Core;

namespace Shelf;

public sealed partial class Main
{
    ReaderView readingView;
    sealed class WebPages(Api.Book book,OnlineCatalog catalog):IPageSource
    {
        readonly CancellationTokenSource lifetime=new();
        public string Title=>book.Summary.Title;
        public int Count=>book.Pages.Length;
        public async Task<byte[]> ReadAsync(int page,CancellationToken token=default){
            using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,lifetime.Token);
            using var scope=Api.NetworkScope.Enter(Api.Feature.Reader);
            return await catalog.Media(book.Pages[page-1].Path,false,linked.Token);
        }
        public async Task<byte[]> PreviewAsync(int page,CancellationToken token){
            var image=book.Pages[page-1];
            if(!Api.MediaAddress.ValidPath(image.Thumbnail) || image.Thumbnail==image.Path)return null;
            using var scope=Api.NetworkScope.Enter(Api.Feature.Reader,Api.Urgency.Batch);
            return await catalog.Media(image.Thumbnail,true,token);
        }
        public void Dispose(){lifetime.Cancel();lifetime.Dispose();}
    }
    bool CanDropArchive=>store!=null && !authenticating && !dialogOpen && !openingArchive;
    void ArchiveDragOver(object sender,DragEventArgs args){
        if(!CanDropArchive || !args.DataView.Contains(StandardDataFormats.StorageItems))return;
        args.AcceptedOperation=DataPackageOperation.Copy;
        args.DragUIOverride.Caption="直接阅读一个 CBZ 或 ZIP 文件";
        args.Handled=true;
    }
    async void ArchiveDrop(object sender,DragEventArgs args){
        if(!CanDropArchive || !args.DataView.Contains(StandardDataFormats.StorageItems))return;
        args.Handled=true;
        var wait=args.GetDeferral();
        try{await OpenDroppedArchive(args.DataView);}
        catch(Exception){Tip("无法读取拖入的文件，请使用打开本地漫画。");}
        finally{wait.Complete();}
    }
    async Task OpenDroppedArchive(DataPackageView data){
        var token=session.Token;
        var items=await data.GetStorageItemsAsync();
        if(!CanDropArchive || token.IsCancellationRequested)return;
        if(items.Count!=1 || items[0] is not StorageFile file || !Api.LocalBooks.Supported(file.Path)){
            Tip("请一次拖入一个本机 CBZ 或 ZIP 文件。");
            return;
        }
        await OpenArchive(file.Path);
    }
    bool openingArchive;
    async void LocalRead(object sender,RoutedEventArgs e)
    {
        if(dialogOpen)return;
        var picker=new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".cbz");
        picker.FileTypeFilter.Add(".zip");
        var file=await picker.PickSingleFileAsync();
        if(file!=null)await OpenArchive(file.Path);
    }
    async Task OpenArchive(string path,int? start=null,Book local=null,Image preview=null)
    {
        if(openingArchive)return;
        openingArchive=true;
        Archive archive=null;
        var token=session.Token;
        int version=navigation;
        try{
            path=Api.LocalBooks.Normalize(path);
            archive=await Task.Run(()=>new Archive(path));
            if(token.IsCancellationRequested || version!=navigation)return;
            if(readingView!=null)CloseReader();
            if(local!=null && archive.Key!=local.LocalKey){Tip("文件已变化，请重新导入");return;}
            var previous=history.FirstOrDefault(b=>b.LocalKey==archive.Key);
            // Only an indexed download may borrow the site's history. Independent archives keep their own key.
            if(previous==null && manager?.Jobs.FirstOrDefault(j=>string.Equals(j.File,path,StringComparison.OrdinalIgnoreCase)) is {IndexedEdition:{} key,Metadata:{} data} &&
                archive.Count==data.NumPages && library.MatchesDownload(archive.Key,data.Id,data.NumPages)){
                var web=history.FirstOrDefault(b=>b.LocalPath==null && b.Id==data.Id && b.Edition==key);
                if(web==null){
                    var mapped=online.Map(data.Summary);
                    if(mapped.Edition==key)web=mapped;
                }
                if(web!=null){
                    AttachReader(archive,key,start??web.ReadingStart,web,local,preview);
                    archive=null;
                    return;
                }
            }
            var owner=previous??local??new Book{
                Id=-1-history.Count,LocalPath=path,LocalKey=archive.Key,Title=archive.Title,Pages=archive.Count,
                Author="本地漫画",Language="und",Tags=[]};
            AttachReader(archive,archive.Key,start,owner,preview:preview);
            archive=null;
        }catch(Exception ex){if(!token.IsCancellationRequested)Tip(ex.Message);}
        finally{archive?.Dispose();openingArchive=false;}
    }
    Job MatchingDownload()=>DetailJob is {State:Phase.Completed,Indexed:true,Metadata:{} data} job &&
        current.Data!=null && data.Id==current.Id && data.NumPages==current.Pages &&
        data.Cover?.Path==current.Data.Cover.Path && File.Exists(job.File)?job:null;
    void Reader(int? target,Button tile=null)
    {
        if(current?.Data==null){Tip("请重新加载作品详情");return;}
        var preview=tile==null?null:(Image)((Grid)tile.Content).Children[0];
        if(current.LocalPath!=null){_=OpenArchive(current.LocalPath,target,current,preview);return;}
        if(MatchingDownload() is {} job){
            _=ReadDownloaded(job.File,current,target,preview:preview);
            return;
        }
        AttachReader(new WebPages(current.Data,online),current.Edition,target,current,preview:preview);
    }
    async Task ReadDownloaded(string path,Book book,int? target,bool localOnly=false,Image preview=null){
        var token=request.Token;
        Archive archive=null;
        try{
            archive=await Task.Run(()=>new Archive(path),token);
            if(token.IsCancellationRequested || current!=book || readingView!=null)return;
            if(archive.Count==book.Pages && library.MatchesDownload(archive.Key,book.Id,book.Pages)){
                // The archive supplies pixels. The detail edition still owns progress and preferences.
                AttachReader(archive,book.Edition,target,book,preview:preview);
                archive=null;
                return;
            }
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException){}
        finally{archive?.Dispose();}
        if(!token.IsCancellationRequested && current==book && readingView==null){
            if(localOnly)Tip("本地文件无法读取或与当前版本不符");
            else AttachReader(new WebPages(book.Data,online),book.Edition,target,book,preview:preview);
        }
    }
    void AttachReader(IPageSource source,string key,int? start,Book owner,Book linked=null,Image preview=null)
    {
        if(readingView!=null){source.Dispose();return;}
        try{
            NextNavigation();
            var folder=Path.Combine(ProfileRoot,"progress");
            Directory.CreateDirectory(folder);
            var view=new ReaderView(AppWindow,source,Path.Combine(folder,key+".json"),desktopPrefs.Reader,start);
            readingView=view;
            if(view.SaveError!=null)Tip(view.SaveError);
            view.ReturnRequested+=ReturnPage;
            view.ProgressChanged+=p=>{
                RecordVisit(owner,p);
                if(current!=null && current!=owner && (current==linked || owner.LocalKey!=null && current.LocalKey==owner.LocalKey)){
                    current.LastPage=p.Page;current.Furthest=p.Furthest;current.Visited=owner.Visited;
                }
            };
            foreach(var k in Root.KeyboardAccelerators)k.IsEnabled=false;
            SetTitleBar(null);
            ExtendsContentIntoTitleBar=false;
            Grid.SetRowSpan(view,2);
            Root.Children.Add(view);
            if(MotionEnabled && start is int pageNumber && preview!=null && PreviewAt(pageNumber)==preview)
                EnterPage(view,preview,pageNumber);
            else Bar.Visibility=Nav.Visibility=Visibility.Collapsed;
        }catch(Exception ex){
            if(readingView!=null)CloseReader();
            else source.Dispose();
            Tip(ex.Message);
        }
    }
    void CloseReader()
    {
        var view=readingView;
        if(view==null)return;
        bool restoreOffset=openedPage!=0;
        EndPageFlight();
        view.Dispose();
        if(view.SaveError!=null)Tip(view.SaveError);
        Root.Children.Remove(view);
        readingView=null;
        Bar.Visibility=Nav.Visibility=Visibility.Visible;
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        foreach(var k in Root.KeyboardAccelerators)k.IsEnabled=true;
        if(current!=null){Details();MarkPages();if(Mini.Visibility!=Visibility.Visible)PrimaryRead.Focus(FocusState.Programmatic);}
        if(restoreOffset){
            // Title bar and progress visibility both change the detail extent on return.
            Root.UpdateLayout();
            Detail.ChangeView(null,pageOffset,null,true);
        }
        if(current==null && page is "历史" or "书库")ShowList(Scroll.VerticalOffset);
        PlanImages();
    }
}
