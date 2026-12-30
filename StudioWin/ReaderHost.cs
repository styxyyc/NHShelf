using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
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
    async void LocalRead(object sender,RoutedEventArgs e)
    {
        if(dialogOpen)return;
        var picker=new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".cbz");
        picker.FileTypeFilter.Add(".zip");
        var file=await picker.PickSingleFileAsync();
        if(file!=null)await OpenArchive(file.Path);
    }
    async Task OpenArchive(string path)
    {
        var token=session.Token;
        try{
            var archive=await Task.Run(()=>new Archive(path));
            if(token.IsCancellationRequested){archive.Dispose();return;}
            var owner=history.FirstOrDefault(b=>b.LocalKey==archive.Key)??new Book{
                Id=-1-history.Count,LocalPath=path,LocalKey=archive.Key,Title=archive.Title,Pages=archive.Count,
                Author="本地漫画",Language="und",Tags=[]};
            AttachReader(archive,archive.Key,null,owner);
        }catch(Exception ex){Tip(ex.Message);}
    }
    void Reader(int start,bool reading)
    {
        if(current?.Data==null){Tip("请重新加载作品详情");return;}
        AttachReader(new WebPages(current.Data,online),current.Edition,reading && current.LastPage==0?null:start,current);
    }
    void AttachReader(IPageSource source,string key,int? start,Book owner)
    {
        if(readingView!=null){source.Dispose();return;}
        try{
            NextNavigation();
            var folder=Path.Combine(ProfileRoot,"progress");
            Directory.CreateDirectory(folder);
            var view=new ReaderView(AppWindow,source,Path.Combine(folder,key+".json"),desktopPrefs.Reader);
            readingView=view;
            view.ReturnRequested+=CloseReader;
            view.ProgressChanged+=p=>RecordVisit(owner,p);
            foreach(var k in Root.KeyboardAccelerators)k.IsEnabled=false;
            Bar.Visibility=Nav.Visibility=Visibility.Collapsed;
            SetTitleBar(null);
            ExtendsContentIntoTitleBar=false;
            Grid.SetRowSpan(view,2);
            if(start.HasValue)view.Loaded+=(_,_)=>view.Jump(start.Value);
            Root.Children.Add(view);
        }catch(Exception ex){source.Dispose();Tip(ex.Message);}
    }
    void CloseReader()
    {
        var view=readingView;
        if(view==null)return;
        view.Dispose();
        Root.Children.Remove(view);
        readingView=null;
        Bar.Visibility=Nav.Visibility=Visibility.Visible;
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        foreach(var k in Root.KeyboardAccelerators)k.IsEnabled=true;
        if(current!=null){Details();PrimaryRead.Focus(FocusState.Programmatic);}
        if(current==null && page is "历史" or "书库")ShowList(Scroll.VerticalOffset);
        PlanImages();
    }
}
