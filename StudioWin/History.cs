using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Shelf.Reading;

namespace Shelf;

public sealed partial class Main
{
    string ProgressPath(string key)=>Path.Combine(ProfileRoot,"progress",key+".json");
    void RestoreHistory()
    {
        foreach(var entry in store.Read<SavedBook>(Owner,"history")){
            Book b;
            if(entry.LocalPath!=null)b=new Book{Id=entry.Card.Id,Title=entry.Card.Title,Pages=entry.Card.NumPages,Tags=[],Author="本地漫画",
                Language="und",LocalPath=entry.LocalPath,LocalKey=entry.Edition};
            else{
                if(history.Any(item=>item.Id==entry.Card.Id))continue;
                b=online.Restore(entry);
                if(b.Edition!=entry.Edition)continue;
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
        store?.Put(Owner,"history",book.Edition,SavedBook.From(book));
    }
    static void NotifyProgress(Book b)
    {
        b.Update(nameof(Book.Progress));
        b.Update(nameof(Book.Reading));
        b.Update(nameof(Book.Caption));
    }
    void DeleteVisit(Book book)
    {
        if(File.Exists(ProgressPath(book.Edition)))File.Delete(ProgressPath(book.Edition));
        store.Remove(Owner,"history",book.Edition);
        history.Remove(book);
        book.LastPage=book.Furthest=0;
        NotifyProgress(book);
    }
    async void ClearHistory(object sender,RoutedEventArgs args)
    {
        var confirm=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,Title="清除阅读历史？",
            Content="清除此身份的阅读记录和进度，保留本地漫画文件。",PrimaryButtonText="清除",CloseButtonText="取消"};
        bool yes=false;
        confirm.PrimaryButtonClick+=(_,_)=>yes=true;
        await Present(confirm);
        if(!yes || store==null)return;
        foreach(var record in store.Read<SavedBook>(Owner,"history")){
            if(File.Exists(ProgressPath(record.Edition)))File.Delete(ProgressPath(record.Edition));
            store.Remove(Owner,"history",record.Edition);
        }
        foreach(var book in history){book.LastPage=book.Furthest=0;NotifyProgress(book);}
        history.Clear();
        ShowList();
    }
    async void ContinueReading(object sender,RoutedEventArgs args)
    {
        if(history.FirstOrDefault() is not Book book)return;
        if(book.LocalPath!=null){await OpenArchive(book.LocalPath);return;}
        if(book.Data==null)await OpenOnline(book.Id);
        else Open(book);
        if(current==book)Reader(Math.Max(1,book.LastPage),true);
    }
}
