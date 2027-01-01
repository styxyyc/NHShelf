using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Shelf;

// Owned by one profile. No control references or async operations are held here.
internal sealed class CoverCache
{
    internal sealed record Entry(BitmapImage Image,int Width,long Bytes,LinkedListNode<Book> Node);
    readonly Dictionary<Book,Entry> entries=[];
    readonly LinkedList<Book> lru=new();
    internal long Bytes {get;private set;}
    internal BitmapImage ImageFor(Book book)=>entries.GetValueOrDefault(book)?.Image;
    internal bool TryGetValue(Book book,out Entry entry){
        if(!entries.TryGetValue(book,out entry))return false;
        lru.Remove(entry.Node);
        lru.AddFirst(entry.Node);
        return true;
    }
    internal void Store(Book book,BitmapImage image,int width,long budget,Func<Book,bool> visible){
        if(entries.Remove(book,out var old)){Bytes-=old.Bytes;lru.Remove(old.Node);}
        long cost=(long)image.PixelWidth*image.PixelHeight*4;
        entries[book]=new(image,width,cost,lru.AddFirst(book));
        Bytes+=cost;
        Trim(budget,visible);
    }
    internal void Trim(long budget,Func<Book,bool> visible){
        while(Bytes>budget){
            var node=lru.Last;
            while(node.Previous!=null && visible(node.Value))node=node.Previous;
            Bytes-=entries[node.Value].Bytes;
            entries.Remove(node.Value);
            lru.Remove(node);
        }
    }
}

public sealed partial class Main
{
    // One UI-thread owner. A larger decode replaces the previous size for the same book.
    long PixelBudget=>desktopPrefs.MemoryLimit*1024L*1024;
    CoverCache cache=new();
    readonly Dictionary<Book,CancellationTokenSource> decoding=[];
    int canceledImages;
    readonly HashSet<Book> preloading=[];
    readonly HashSet<Book> missedAhead=[];
    readonly HashSet<Image> mounted=[];
    readonly Dictionary<Book,int> demand=[];
    readonly Dictionary<Book,List<Image>> targets=[];
    int discarded,merged;
    bool planQueued;
    (List<Book> list,int first,int last,bool reverse) plan;
    int[] ahead=[];
    double Scale=>Root.XamlRoot?.RasterizationScale??1;
    int Band(double dip)=>(dip*Scale) switch {<=160=>160,<=224=>224,<=288=>288,<=352=>352,_=>420};

    void CoverSized(object sender,SizeChangedEventArgs args)=>PlanImages();
    void DetailMoved(object sender,ScrollViewerViewChangedEventArgs args){UpdateMini();PlanImages();}
    void Mount(object sender,RoutedEventArgs args)
    {
        var img=(Image)sender;
        img.Tag=Inside(img,Detail);
        mounted.Add(img);
        img.Source=img.DataContext is Book b?cache.ImageFor(b):null;
        PlanImages();
    }
    void Unmount(object sender,RoutedEventArgs args)
    {
        var img=(Image)sender;
        // A recycled template can already be attached again when Unloaded arrives.
        if(img.IsLoaded)return;
        mounted.Remove(img);
        img.Source=null;
        PlanImages();
    }
    void ClearTile(ItemsRepeater sender,ItemsRepeaterElementClearingEventArgs args)
    {
        if(args.Element is not Grid tile)return;
        StopHover(tile,true);
        tile.Tag=null;
        Reveal(tile,false);
        if(Picture(tile) is Image cover)cover.Source=null;
        PlanImages();
    }
    void Rebind(FrameworkElement sender,DataContextChangedEventArgs args)
    {
        var image=(Image)sender;
        image.Source=args.NewValue is Book b?cache.ImageFor(b):null;
        if(sender.IsLoaded)PlanImages();
    }
    static bool Inside(DependencyObject child,DependencyObject parent)
    {
        for(var p=child;p!=null;p=Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(p))
            if(p==parent)return true;
        return false;
    }
    void PlanImages()
    {
#if SHELF_CHECKS
        if(layerOnly)return;
#endif
        if(planQueued)return;
        planQueued=true;
        DispatcherQueue.TryEnqueue(()=>{
            planQueued=false;
#if SHELF_CHECKS
            plansMeasured++;
#endif
            // Replace unstarted work, including stale Rust suggestions, on every change of viewport.
            demand.Clear();
            targets.Clear();
            if(current!=null)Want(current,Landscape.Visibility==Visibility.Visible?420:Band(Poster.Width),Poster);
            var visible=new List<(Book Book,Image Target,double Width,Windows.Foundation.Point Point)>();
            foreach(var img in mounted){
                if(img.DataContext is not Book b || img.Parent is not Grid box || box.ActualWidth<=0)continue;
                var view=current==null?Scroll:Detail;
                if((img.Tag is true)!=(current!=null))continue;
#if SHELF_CHECKS
                transformsMeasured++;
#endif
                var pt=box.TransformToVisual(view).TransformPoint(default);
                if(pt.Y+box.ActualHeight<=0 || pt.Y>=view.ViewportHeight)continue;
                visible.Add((b,img,box.ActualWidth,pt));
            }
            if(hoverBuffer!=null && page=="发现" && current==null)
                hoverBuffer.Restrict(visible.Select(v=>v.Book.Id));
            // Empty views outrank upgrades. Within a row follow the leading edge.
            bool forward=current==null && StreamPage && !plan.reverse;
            foreach(var item in visible.OrderBy(v=>v.Target.Source!=null)
                .ThenBy(v=>forward && plan.first>0?-v.Point.Y:v.Point.Y).ThenBy(v=>v.Point.X))
                Want(item.Book,Band(item.Width),item.Target);
            if(current==null && page=="探索" && Offered!=null){
                foreach(var upcoming in results.Skip(Math.Max(0,feed.Deck.Position-3)).Take(7).Where(b=>b!=Offered))
                    Want(upcoming,Band(316),null);
            }
            if(current==null && page!="探索" && plan.list==results)
                PlanNeighbors();
            missedAhead.RemoveWhere(b=>!demand.ContainsKey(b) || targets.ContainsKey(b));
            foreach(var (book,job) in decoding.ToArray())
                if(!demand.ContainsKey(book) || (current!=null && book!=current && !targets.ContainsKey(book)))job.Cancel();
            Pump();
        });
    }
    int previousFirst=-1;
    long previousMove;
    bool fastScroll;
    void PlanNeighbors()
    {
        if(plan.last<0 || plan.first<0 || plan.last>=results.Count)return;
        int row=Math.Max(1,columns);
        long now=Environment.TickCount64;
        if(now-previousMove>=125)fastScroll=false;
        if(previousFirst!=plan.first){
            fastScroll=previousFirst>=0 && now-previousMove<125 && Math.Abs(previousFirst-plan.first)>=row;
            previousMove=now;
            previousFirst=plan.first;
        }
        int width=Band(Book.CardHeight/1.39);
        void QueueIndex(int i){
            if((uint)i<(uint)results.Count && !targets.ContainsKey(results[i]))Want(results[i],width,null);
        }
        if(!StreamPage){
            foreach(int i in ahead.Take(6))QueueIndex(i);
            return;
        }
        // Rust owns the pagination threshold. Extend its window by at most a few
        // rows after append, including the first row across the page boundary.
        int depth=Math.Clamp(Math.Max(ahead.Length,row*(fastScroll?4:2)),1,fastScroll?32:24);
        // Finish a partial row without extending the 32-image ceiling.
        depth=Math.Min(32,((depth+row-1)/row)*row);
        if(desktopPrefs.Policy==1)depth=Math.Min(row,depth);
        if(desktopPrefs.Policy==2)depth=Math.Min(32,depth+row);
        int step=plan.reverse?-1:1;
        int edge=plan.reverse?plan.first:plan.last;
        for(int n=1;n<=depth;n++)QueueIndex(edge+step*n);
        // Keep the trailing row eligible so a quick reversal can reuse in-flight work.
        int tail=plan.reverse?plan.last:plan.first;
        for(int n=1;n<=Math.Min(row,10);n++)QueueIndex(tail-step*n);
    }
    void Want(Book b,int width,Image target)
    {
        if(target!=null){
            if(!targets.TryGetValue(b,out var views))targets[b]=views=[];
            views.Add(target);
        }
        if(cache.TryGetValue(b,out var entry)){
            if(target!=null && target.Source!=entry.Image){
                Assign(target,entry.Image);
                if(entry.Width>=width)Book.Hits++;
            }
            if(entry.Width>=width)return;
        }
        if(demand.TryGetValue(b,out int existing)){merged++;width=Math.Max(width,existing);}
        demand[b]=width;
    }
    void Assign(Image target,BitmapImage image)
    {
        target.Source=image;
        if(target==Poster && current!=null)Frame(()=>{if(current!=null)PosterReady(null,null);});
    }
    readonly HashSet<Book> failedImages=[];
    void Pump()
    {
        if(session.IsCancellationRequested)return;
        foreach(var (book,width) in demand){
            if(decoding.Count>=4)break;
            if(cache.TryGetValue(book,out var entry)&&entry.Width>=width)continue;
            if(failedImages.Contains(book) || decoding.ContainsKey(book))continue;
            bool speculative=!targets.ContainsKey(book);
            if(speculative){
                bool discovery=current==null && StreamPage;
                if(discovery && Loading.Visibility==Visibility.Visible)continue;
                if(book.LocalPath==null && http.Rates.Remaining>TimeSpan.Zero)continue;
                if(missedAhead.Contains(book) || preloading.Count>=(discovery && !reduceAhead?2:1) || decoding.Count>=(discovery?3:2))continue;
                preloading.Add(book);
            }
            var job=speculative && current==null && StreamPage
                ?CancellationTokenSource.CreateLinkedTokenSource(session.Token,request.Token)
                :CancellationTokenSource.CreateLinkedTokenSource(session.Token);
            decoding[book]=job;
            Decode(book,width,job,speculative);
        }
    }
    async void Decode(Book b,int width,CancellationTokenSource job,bool speculative)
    {
        var token=job.Token;
        bool full=b==current && b.Data!=null;
        string path=full?b.Data.Cover.Path:b.FileName;
        var source=online;
        var local=b.LocalPath;
        bool StillCurrent()=>ReferenceEquals(source,online) && local==b.LocalPath &&
            (local!=null || path==(full?b.Data?.Cover.Path:b.FileName));
        var priority=speculative?NativeShelf.Core.Urgency.Prefetch:
            decoding.Count==1 || full?NativeShelf.Core.Urgency.Immediate:NativeShelf.Core.Urgency.Interactive;
        await Task.Yield();
        try{
            token.ThrowIfCancellationRequested();
            using var use=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Pictures,priority);
            byte[] bytes;
            if(local!=null){
                using var archive=await Task.Run(()=>new Reading.Archive(local),token);
                bytes=await archive.ReadAsync(1);
            }else bytes=await source.Media(path,true,token);
            token.ThrowIfCancellationRequested();
            if(!StillCurrent() || !demand.TryGetValue(b,out var size)){discarded++;return;}
            width=full?420:Math.Max(width,size);
            if(page=="探索")_=SampleHalo(b,bytes);
            using var file=new MemoryStream(bytes);
            using var stream=file.AsRandomAccessStream();
            var image=new BitmapImage{DecodePixelWidth=width};
            Book.Requests++;
            await image.SetSourceAsync(stream);
            Book.Opened++;
            token.ThrowIfCancellationRequested();
            if(!StillCurrent() || !demand.ContainsKey(b)){discarded++;return;}
            cache.Store(b,image,width,PixelBudget,targets.ContainsKey);
            if(demand[b]<=width)demand.Remove(b);
            if(targets.TryGetValue(b,out var views))
                foreach(var target in views)
                    if(target==Poster?current==b:mounted.Contains(target)&&target.DataContext==b)
                        Assign(target,image);
        }catch(OperationCanceledException){canceledImages++;}
        catch(Exception ex) when(ex is NativeShelf.Core.UserError or IOException or InvalidDataException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException){
            if(ex is System.Runtime.InteropServices.COMException && !string.IsNullOrEmpty(path))source.Thumbnails?.Invalidate(path);
            if(!token.IsCancellationRequested && StillCurrent()){
                if(speculative)missedAhead.Add(b);
                else failedImages.Add(b);
            }
        }finally{
            decoding.Remove(b);
            preloading.Remove(b);
            if(targets.ContainsKey(b))missedAhead.Remove(b);
            job.Dispose();
            Pump();
        }
    }
}
