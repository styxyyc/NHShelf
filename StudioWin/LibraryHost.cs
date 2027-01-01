using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    LocalLibrary library;
    readonly HashSet<Task> indexing=[];
    async void ReleaseLibrary(){
        var old=library;
        library=null;
        var pending=indexing.ToArray();
        indexing.Clear();
        try{await Task.WhenAll(pending);}
        catch(Exception){ /* The initiating operation reports its own errors. */ }
        finally{old?.Dispose();}
    }
    async Task<T> Track<T>(Task<T> operation){
        indexing.Add(operation);
        try{return await operation;}
        finally{indexing.Remove(operation);}
    }
    async void RegisterDownload(DownloadResult result){
        var token=session.Token;
        var source=manager;
        try{
            await Track(library.AddDownloadAsync(result.Path,result.Metadata,token));
            if(token.IsCancellationRequested)return;
            source.MarkIndexed(result.Path);
            RefreshLibrary();
        }catch(Exception e){
            if(!token.IsCancellationRequested)Tip("下载已完成，书库登记失败 · "+e.Message);
        }
    }
    List<Book> LocalBooks(string term){
        if(library==null)return [];
        var visited=history.Where(b=>b.LocalKey!=null).ToDictionary(b=>b.LocalKey);
        var groups=library.Editions();
        var matching=MatchingEditions(groups,term.Trim());
        var cards=new List<Book>();
        var heat=all.Where(b=>b.Id>0).ToLookup(b=>b.Id,b=>b.Likes);
        var downloads=manager?.Jobs.Where(j=>j.Metadata!=null).ToLookup(j=>j.Metadata.Id,j=>j.Metadata.NumFavorites);
        foreach(var editions in groups){
            var entry=editions.FirstOrDefault(e=>matching.Contains(e.LocalKey));
            if(entry==null)continue;
            visited.TryGetValue(entry.LocalKey,out var previous);
            cards.Add(new Book{Id=-1-cards.Count,Title=entry.Title,Author=entry.Author.Length==0?"本地漫画":entry.Author,
                Likes=editions.Select(e=>heat[e.SiteId].Concat(downloads?[e.SiteId]??[]).DefaultIfEmpty(-1).Max()).Max(),
                Versions=editions,LocalKey=entry.LocalKey,LocalPath=entry.Path,Tags=[],Language=entry.Language,Pages=entry.Pages,
                LastPage=previous?.LastPage??0,Furthest=previous?.Furthest??0});
        }
        return cards;
    }
    void RefreshLibrary(){
        if(page=="书库" && readingView==null && current==null)ShowList(Scroll.VerticalOffset);
    }
    void RemoveLocal(Book book){
        library.Remove(book.LocalPath);
        RefreshLibrary();
        Tip("已移出书库，源文件已保留");
    }
    async void ImportLocal(object sender,RoutedEventArgs args){
        var token=session.Token;
        try{
            string[] paths;
            if(ReferenceEquals(sender,ImportFolder) || sender is Microsoft.UI.Xaml.Controls.MenuFlyoutItem{Tag:"folder"}){
                var folder=await new FolderPicker(AppWindow.Id).PickSingleFolderAsync();
                if(folder==null)return;
                paths=[folder.Path];
            }else{
                var picker=new FileOpenPicker(AppWindow.Id);
                picker.FileTypeFilter.Add(".cbz");
                picker.FileTypeFilter.Add(".zip");
                var files=await picker.PickMultipleFilesAsync();
                paths=files.Select(f=>f.Path).ToArray();
            }
            if(token.IsCancellationRequested || paths.Length==0)return;
            var result=await Track(library.ImportAsync(paths,token));
            if(token.IsCancellationRequested)return;
            RefreshLibrary();
            Tip($"已收录 {result.Entries.Count} 本"+(result.Issues.Count==0?"":$"，未导入 {result.Issues.Count} 项"));
        }catch(Exception e){if(!token.IsCancellationRequested)Tip("无法导入 · "+e.Message);}
    }
}
