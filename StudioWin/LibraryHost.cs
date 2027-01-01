using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Shelf.Library;
using Microsoft.UI.Xaml.Controls;
using Api=NativeShelf.Core;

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
                Likes=editions.Select(e=>e.Likes>=0?e.Likes:heat[e.SiteId].Concat(downloads?[e.SiteId]??[]).DefaultIfEmpty(-1).Max()).Max(),
                Versions=editions,LocalKey=entry.LocalKey,LocalPath=entry.Path,Tags=[],Language=entry.Language,Pages=entry.Pages,
                Visited=previous?.Visited??default,LastPage=previous?.LastPage??0,Furthest=previous?.Furthest??0});
        }
        return cards;
    }
    CancellationTokenSource matchingBooks;
    bool scannedBooks,matchAgain;
    void ToggleMatch(object sender,RoutedEventArgs args){
        SavePreference(desktopPrefs with{AutoMatch=AutoLink.IsChecked});
        if(AutoLink.IsChecked)AutoMatchLibrary();
        else{matchAgain=false;matchingBooks?.Cancel();}
    }
    void AutoMatchLibrary(){
        if(!desktopPrefs.AutoMatch)return;
        scannedBooks=true;
        if(matchingBooks!=null){matchAgain=true;return;}
        _=MatchMissing(true);
    }
    void MatchLocal(object sender,RoutedEventArgs args){
        if(matchingBooks!=null){matchAgain=false;matchingBooks.Cancel();return;}
        _=MatchMissing(false);
    }
    async Task MatchMissing(bool automatic){
        var source=library;
        var button=MatchCommand;
        using var run=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        matchingBooks=run;
        button.Text="停止匹配";
        int matched=0,skipped=0;
        try{
            var entries=await Track(Task.Run(()=>source.Search(),run.Token));
            foreach(var entry in entries){
                run.Token.ThrowIfCancellationRequested();
                if(entry.Likes>=0)continue;

                var (info,present)=await Task.Run(()=>LocalLibrary.ReadUnmatched(entry),run.Token);
                run.Token.ThrowIfCancellationRequested();
                var ids=LocalLibrary.Candidates(entry.Path);
                if(info==null && !present && (entry.SiteId>0 || ids.Length==1)){
                    int id=entry.SiteId>0?entry.SiteId:ids[0];
                    if(ids.Any(n=>n!=id)){skipped++;continue;}
                    try{info=(await online.ApiClient.Details(id,false,run.Token)).Value;}
                    catch(Api.UserError ex) when(ex.Kind==Api.ErrorKind.Missing){skipped++;continue;}
                    run.Token.ThrowIfCancellationRequested();
                    if(info.Id!=id){skipped++;continue;}
                }
                if(info==null || info.NumPages!=entry.Pages || entry.SiteId>0 && info.Id!=entry.SiteId){skipped++;continue;}
                if(await Track(Task.Run(()=>source.TryAssociateMissing(entry,info),run.Token)))matched++;
                run.Token.ThrowIfCancellationRequested();
            }
            if(!automatic || matched>0)Tip($"已匹配 {matched} 本，跳过 {skipped} 本。可右键按编号复核。");
        }catch(Exception ex){if(!run.IsCancellationRequested)Tip(ex.Message);}
        finally{
            if(matchingBooks==run){
                matchingBooks=null;button.Text="按 NH 编号匹配缺失信息（联网）";
                if(source==library && !session.IsCancellationRequested){
                    if(matched>0)RefreshLibrary();
                    if(matchAgain){matchAgain=false;AutoMatchLibrary();}
                }
            }
        }
    }
    async void ReviewLocal(LibraryEntry entry,bool open=false){
        if(dialogOpen)return;
        var token=session.Token;
        var ids=LocalLibrary.Candidates(entry.Path);
        var input=new TextBox{Header="作品编号",Text=entry.SiteId>0?entry.SiteId.ToString():ids.Length==1?ids[0].ToString():""};
        var dialog=new ContentDialog{XamlRoot=Root.XamlRoot,Title=entry.Title,Content=input,PrimaryButtonText="查询网站",CloseButtonText="取消"};
        dialogOpen=true;
        try{
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
            if(!int.TryParse(input.Text,out var id) || id<=0){Tip("请输入有效编号");return;}
            var info=(await online.ApiClient.Details(id,true,token)).Value;
            token.ThrowIfCancellationRequested();
            if(info.Id!=id || info.NumPages!=entry.Pages || entry.SiteId>0 && entry.SiteId!=id){Tip("编号或页数不符，未关联");return;}
            dialog.Content=$"#{id} · {info.Summary.EnglishTitle}\n{info.NumPages} 页 · {info.NumFavorites} 人收藏\n请核对版本，仅更新书库索引。";
            dialog.PrimaryButtonText="确认关联";
            if(await dialog.ShowAsync()!=ContentDialogResult.Primary || token.IsCancellationRequested)return;
            library.Associate(entry,info);RefreshLibrary();
            if(open && page=="书库" && current==null && results.FirstOrDefault(x=>x.LocalKey==entry.LocalKey) is {} linked)
                LocalDetail(linked,null);
        }catch(Exception ex){if(!token.IsCancellationRequested)Tip(ex.Message);}
        finally{dialogOpen=false;}
    }
    void LocalDetail(Book b,Grid origin,bool review=false){
        var data=library.Cached(b.LocalKey);
        if(data==null){
            var entry=b.Versions.Single(v=>v.LocalKey==b.LocalKey);
            if(review)ReviewLocal(entry,open:true);
            else if(matchingBooks!=null){
                Tip("正在自动匹配，本次先打开本地文件");
                _=OpenArchive(b.LocalPath,local:b);
            }
            else if(entry.SiteId>0 || LocalLibrary.Candidates(entry.Path).Length>0)ReviewLocal(entry,open:true);
            else _=OpenArchive(b.LocalPath,local:b);
            return;
        }
        b.Data=data;b.Labels=data.Tags;b.Likes=data.NumFavorites;
        Open(b,origin:origin);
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
            if(result.Entries.Count>0)AutoMatchLibrary();
            RefreshLibrary();
            Tip($"已收录 {result.Entries.Count} 本"+(result.Issues.Count==0?"":$"，未导入 {result.Issues.Count} 项"));
        }catch(Exception e){if(!token.IsCancellationRequested)Tip("无法导入 · "+e.Message);}
    }
}
