using Microsoft.UI.Windowing;

namespace Shelf.Reading;

// One session per open. The view owns the page source once constructed.
internal sealed class ReaderSession : IDisposable
{
    internal ReaderView View {get; private set;}
    Book owner,linked;
    Action<Book,Position> record;
    Func<Book> detail;
    Action onReturn;

    internal ReaderSession(AppWindow window,IPageSource source,string file,Position defaults,int? start,
        Book owner,Book linked,Action<Book,Position> record,Func<Book> detail,Action onReturn)
    {
        this.owner=owner;
        this.linked=linked;
        this.record=record;
        this.detail=detail;
        this.onReturn=onReturn;
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        View=new ReaderView(window,source,file,defaults,start);
        View.ProgressChanged+=Progress;
        View.ReturnRequested+=onReturn;
        View.Closed+=Detach;
    }

    void Progress(Position p)
    {
        record(owner,p);
        var current=detail();
        if(current==null || current==owner)return;
        if(current!=linked && (owner.LocalKey==null || current.LocalKey!=owner.LocalKey))return;
        current.LastPage=p.Page;
        current.Furthest=p.Furthest;
        current.Visited=owner.Visited;
    }

    // Window shutdown can also dispose the view directly.
    void Detach()
    {
        View.ProgressChanged-=Progress;
        View.ReturnRequested-=onReturn;
        View.Closed-=Detach;
        View=null;
        owner=linked=null;
        record=null;
        detail=null;
        onReturn=null;
    }

    public void Dispose()=>View?.Dispose();
}
