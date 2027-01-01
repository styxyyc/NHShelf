using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Reading;
using Shelf.Library;

namespace Shelf;

public sealed partial class Main
{
    string ProgressPath(string key)=>Path.Combine(ProfileRoot,"progress",key+".json");
    // Online cards are shared by site ID. Count saved editions before the list collapses them.
    readonly Dictionary<string,EditionReading> readingStates=new(StringComparer.Ordinal);
    void TrackReading(string edition,int page,int high,int total){
        if(string.IsNullOrEmpty(edition) || page<=0 && high<=0)return;
        readingStates[edition]=new(page,high,total);
    }
    void ShowReadingSummary(){
        Heading.Text="历史";
        int finished=readingStates.Values.Count(state=>state.Finished);
        HistorySummary.Text=$"全部版本   ·   有阅读记录 {readingStates.Count}     已读 {finished}     在读 {readingStates.Count-finished}";
        HistoryActions.Visibility=readingStates.Count>0?Visibility.Visible:Visibility.Collapsed;
        ResumeHistory.IsEnabled=history.Any(b=>b.LastPage>0);
    }
    void RestoreHistory()
    {
        try{store.RecoverVisits(Owner,Path.Combine(ProfileRoot,"progress"));}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){Tip("部分阅读记录无法恢复或清理，请检查文件权限");}
        readingStates.Clear();
        var restored=new HashSet<int>();
        foreach(var entry in store.Read<SavedBook>(Owner,"history")){
            if(entry.LocalPath==null && entry.Edition!=$"web-{entry.Card.Id}-{Backup.Envelope.SiteEdition(entry.Card.Thumbnail,entry.Card.NumPages)}")continue;
            TrackReading(entry.Edition,entry.Page,entry.Furthest,entry.Card.NumPages);
            if(entry.Page<=0)continue;
            Book b;
            if(entry.LocalPath!=null)b=new Book{Id=entry.Card.Id,Title=entry.Card.Title,Pages=entry.Card.NumPages,Tags=[],Author="本地漫画",
                Language="und",LocalPath=entry.LocalPath,LocalKey=entry.Edition};
            else{
                if(restored.Contains(entry.Card.Id))continue;
                b=online.Restore(entry);
                if(b.Edition!=entry.Edition)continue;
                restored.Add(b.Id);
            }
            b.Visited=entry.At;
            b.LastPage=entry.Page;
            b.Furthest=entry.Furthest;
            history.Add(b);
        }
        history.Sort((a,b)=>b.Visited.CompareTo(a.Visited));
    }
    void RecordVisit(Book book,Position p)
    {
        // ReaderView already validated and merged the furthest page with nh_progress.
        book.LastPage=p.Page;
        book.Furthest=p.Furthest;
        book.Visited=DateTimeOffset.UtcNow;
        NotifyProgress(book);
        history.Remove(book);
        history.Insert(0,book);
        store?.Visits.Queue(Owner,SavedBook.From(book));
        TrackReading(book.Edition,p.Page,p.Furthest,book.Pages);
    }
    static void NotifyProgress(Book b)
    {
        b.Update(nameof(Book.Progress));
        b.Update(nameof(Book.Reading));
        b.Update(nameof(Book.Caption));
    }
    Task historyChange=Task.CompletedTask;
    async Task<bool> RemoveVisits(string edition){
        var token=session.Token;
        var owner=Owner;
        string folder=Path.Combine(ProfileRoot,"progress");
        Root.IsHitTestVisible=false;
        try{
            historyChange=store.RemoveVisitsAsync(owner,edition,folder);
            await historyChange;
            return !token.IsCancellationRequested;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){
            if(!token.IsCancellationRequested)Tip("清除失败，请检查文件权限或数据库占用");
            return false;
        }finally{Root.IsHitTestVisible=true;historyChange=Task.CompletedTask;}
    }
    async Task DeleteVisit(Book book)
    {
        if(!await RemoveVisits(book.Edition))return;
        readingStates.Remove(book.Edition);
        history.Remove(book);
        book.LastPage=book.Furthest=0;
        NotifyProgress(book);
    }
    async void ClearHistory(object sender,RoutedEventArgs args)
    {
        var confirm=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title="清除阅读历史？",
            Content="将清除当前身份下所有历史作品的阅读记录、续读位置和单本阅读设置。漫画文件和收藏会保留。",PrimaryButtonText="清除",CloseButtonText="取消",DefaultButton=ContentDialogButton.Close};
        bool yes=false;
        confirm.PrimaryButtonClick+=(_,_)=>yes=true;
#if SHELF_CHECKS
        historyDialog=confirm;
#endif
        await Present(confirm);
        if(!yes || store==null)return;
        if(!await RemoveVisits(null))return;
        foreach(var book in history){book.LastPage=book.Furthest=0;NotifyProgress(book);}
        history.Clear();
        readingStates.Clear();
        ShowList();
    }
    async void ContinueReading(object sender,RoutedEventArgs args)
    {
        if(history.FirstOrDefault(b=>b.LastPage>0) is not Book book)return;
        if(book.LocalPath!=null){await OpenArchive(book.LocalPath,book.ReadingStart,book);return;}
        if(book.Data==null)await OpenOnline(book.Id);
        else Open(book);
        if(current==book)Reader(book.ReadingStart);
    }
}
