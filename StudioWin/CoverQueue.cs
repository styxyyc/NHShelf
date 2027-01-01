namespace Shelf;

// UI-thread scheduler. A viewport replaces pending work, but canceled decodes
// still occupy their slots until the decoder releases them.
internal sealed class CoverQueue
{
    readonly Dictionary<Book,int> demand=[];
    readonly Dictionary<Book,CancellationTokenSource> active=[];
    readonly HashSet<Book> failed=[],missed=[];
    int preloading;
    internal int Running=>active.Count;
    internal bool HasPending=>demand.Count!=0;
    internal bool Failed(Book book)=>failed.Contains(book);
    internal void Retry(Book book)=>failed.Remove(book);
    internal void RetryFailed()=>failed.Clear();
    internal void Reset(){
        demand.Clear();
        failed.Clear();
        missed.Clear();
    }
    internal void Begin()=>demand.Clear();
    internal void Want(Book book,int width)=>demand[book]=Math.Max(width,demand.GetValueOrDefault(book));
    internal int Width(Book book)=>demand.GetValueOrDefault(book);

    internal void Reconcile(CoverTargets targets){
        // A failure suppresses retries only while the request stays in the window.
        if(failed.Count>0)failed.RemoveWhere(b=>!demand.ContainsKey(b));
        if(missed.Count>0)missed.RemoveWhere(b=>!demand.ContainsKey(b) || targets.Contains(b));
        foreach(var (book,stop) in active.ToArray())
            if(!demand.ContainsKey(book))stop.Cancel();
    }

    internal void Dispatch(CoverTargets targets,bool stream,int ahead,NativeShelf.Core.RateGate rates,
        CancellationToken session,CancellationToken page,Action<Book,int,CancellationToken,bool> start){
        if(session.IsCancellationRequested)return;
        bool? throttled=null;
        foreach(var (book,width) in demand){
            if(Running>=4)break;
            if(active.ContainsKey(book) || failed.Contains(book))continue;
            bool speculative=!targets.Contains(book);
            if(speculative){
                if(preloading>=ahead || Running>=(stream?3:2) || missed.Contains(book))continue;
                if(book.LocalPath==null && (throttled??=rates.Remaining>TimeSpan.Zero))continue;
                preloading++;
            }
            var stop=speculative && stream
                ?CancellationTokenSource.CreateLinkedTokenSource(session,page)
                :CancellationTokenSource.CreateLinkedTokenSource(session);
            active.Add(book,stop);
            start(book,width,stop.Token,speculative);
        }
    }

    internal void Delivered(Book book,int width){
        if(width>=Width(book))demand.Remove(book);
    }
    internal void Fail(Book book,bool speculative){
        if(!demand.ContainsKey(book))return;
        if(speculative)missed.Add(book);
        else failed.Add(book);
    }
    internal void Finish(Book book,bool speculative,bool visible){
        if(speculative)preloading--;
        if(visible)missed.Remove(book);
        active.Remove(book,out var stop);
        stop.Dispose();
    }
}
