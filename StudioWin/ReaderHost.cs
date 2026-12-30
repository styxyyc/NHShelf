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
        public async Task<byte[]> ReadAsync(int page){
            using var scope=Api.NetworkScope.Enter(Api.Feature.Reader);
            return await catalog.Media(book.Pages[page-1].Path,false,lifetime.Token);
        }
        public void Dispose(){lifetime.Cancel();lifetime.Dispose();}
    }
    async void LocalRead(object sender,RoutedEventArgs e)
    {
        var picker=new FileOpenPicker(AppWindow.Id);
        picker.FileTypeFilter.Add(".cbz");
        picker.FileTypeFilter.Add(".zip");
        var file=await picker.PickSingleFileAsync();
        if(file!=null)await OpenArchive(file.Path);
    }
    async Task OpenArchive(string path)
    {
        try{
            var archive=await Task.Run(()=>new Archive(path));
            AttachReader(archive,archive.Key,null,null);
        }catch(Exception ex){Tip(ex.Message);}
    }
    void Reader(int start,bool reading)
    {
        if(current?.Data==null){LocalRead(null,null);return;}
        AttachReader(new WebPages(current.Data,online),"web-"+current.Id,reading && current.LastPage==0?null:start,current);
    }
    void AttachReader(IPageSource source,string key,int? start,Book owner)
    {
        if(readingView!=null){source.Dispose();return;}
        try{
            NextNavigation();
            var folder=Path.Combine(DataRoot,"progress");
            Directory.CreateDirectory(folder);
            var view=new ReaderView(AppWindow,source,Path.Combine(folder,key+".json"));
            readingView=view;
            view.ReturnRequested+=CloseReader;
            if(owner!=null)view.ProgressChanged+=p=>{
                owner.LastPage=p.Page;
                owner.Update(nameof(Book.Progress));
                owner.Update(nameof(Book.Reading));
                if(history.FirstOrDefault()!=owner){history.Remove(owner);history.Insert(0,owner);}
            };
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
        PlanImages();
    }
}
