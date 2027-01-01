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

public sealed partial class Main
{
    // One UI-thread owner. A larger decode replaces the previous size for the same book.
    long PixelBudget=>desktopPrefs.Memory*1024L*1024;
    void TrimImages(){
        while(resident>PixelBudget){
            var victim=lru.Last.Value;
            resident-=cache[victim].Bytes;
            cache.Remove(victim);
            lru.RemoveLast();
            evicted++;
        }
    }
    record Entry(BitmapImage Image,int Width,long Bytes,LinkedListNode<Book> Node);
    readonly Dictionary<Book,Entry> cache=[];
    readonly LinkedList<Book> lru=new();
    readonly Dictionary<Book,CancellationTokenSource> decoding=[];
    int canceledImages;
    readonly HashSet<Book> preloading=[];
    readonly HashSet<Book> missedAhead=[];
    readonly HashSet<Image> mounted=[];
    readonly Dictionary<Book,int> demand=[];
    readonly Dictionary<Book,List<Image>> targets=[];
    long resident,peakBytes;
    int evicted,discarded,merged;
    bool planQueued;
    (List<Book> list,int first,int last,bool reverse) plan;
    int[] ahead=[];
    double Scale=>Root.XamlRoot?.RasterizationScale??1;
    int Band(double dip)=>(dip*Scale) switch {<=160=>160,<=224=>224,<=288=>288,<=352=>352,_=>420};

    void CoverSized(object sender,SizeChangedEventArgs args)=>PlanImages();
    void DetailMoved(object sender,ScrollViewerViewChangedEventArgs args)=>PlanImages();
    void Mount(object sender,RoutedEventArgs args)
    {
        var img=(Image)sender;
        img.Tag=Inside(img,Detail);
        mounted.Add(img);
        if(img.DataContext is Book b && cache.TryGetValue(b,out var entry))img.Source=entry.Image;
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
        image.Source=args.NewValue is Book b?cache.GetValueOrDefault(b)?.Image:null;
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
        if(planQueued)return;
        planQueued=true;
        DispatcherQueue.TryEnqueue(()=>{
            planQueued=false;
            // Replace unstarted work, including stale Rust suggestions, on every change of viewport.
            demand.Clear();
            targets.Clear();
            if(current!=null)Want(current,Landscape.Visibility==Visibility.Visible?420:Band(Poster.Width),Poster);
            var visible=new List<(Book Book,Image Target,double Width,Windows.Foundation.Point Point)>();
            foreach(var img in mounted){
                if(img.DataContext is not Book b || img.Parent is not Grid box || box.ActualWidth<=0)continue;
                var view=current==null?Scroll:Detail;
                if((img.Tag is true)!=(current!=null))continue;
                var pt=box.TransformToVisual(view).TransformPoint(default);
                if(pt.Y+box.ActualHeight<=0 || pt.Y>=view.ViewportHeight)continue;
                visible.Add((b,img,box.ActualWidth,pt));
            }
            if(hoverBuffer!=null && page=="发现" && current==null)
                hoverBuffer.Restrict(visible.Select(v=>v.Book.Id));
            foreach(var item in visible.OrderBy(v=>v.Point.Y).ThenBy(v=>v.Point.X))
                Want(item.Book,Band(item.Width),item.Target);
            if(current==null && page=="探索" && Offered!=null){
                foreach(var upcoming in results.Skip(Math.Max(0,feed.Deck.Position-3)).Take(7).Where(b=>b!=Offered))
                    Want(upcoming,Band(316),null);
            }
            if(current==null && StreamPage)Prefetch(plan.reverse);
            if(current==null && page!="探索" && plan.list==results)
                foreach(int i in ahead.Take(StreamPage?24:6))
                    if(i<results.Count && !targets.ContainsKey(results[i]))
                        Want(results[i],Band(Book.CardHeight/1.39),null);
            missedAhead.RemoveWhere(b=>!demand.ContainsKey(b) || targets.ContainsKey(b));
            foreach(var (book,job) in decoding.ToArray())
                if(!demand.ContainsKey(book) || (current!=null && book!=current && !targets.ContainsKey(book)))job.Cancel();
            Pump();
        });
    }
    void Want(Book b,int width,Image target)
    {
        if(target!=null){
            if(!targets.TryGetValue(b,out var views))targets[b]=views=[];
            views.Add(target);
        }
        if(cache.TryGetValue(b,out var entry)){
            lru.Remove(entry.Node);
            lru.AddFirst(entry.Node);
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
        if(target==Poster)Art.ImageSource=image;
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
                if(missedAhead.Contains(book) || preloading.Count>=(discovery?2:1) || decoding.Count>=(discovery?3:2))continue;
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
        var priority=speculative?NativeShelf.Core.Urgency.Prefetch:
            decoding.Count==1 || full?NativeShelf.Core.Urgency.Immediate:NativeShelf.Core.Urgency.Interactive;
        await Task.Yield();
        try{
            token.ThrowIfCancellationRequested();
            using var use=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Pictures,priority);
            byte[] bytes;
            if(b.LocalPath!=null){
                using var archive=await Task.Run(()=>new Reading.Archive(b.LocalPath),token);
                bytes=await archive.ReadAsync(1);
            }else bytes=await source.Media(path,true,token);
            token.ThrowIfCancellationRequested();
            if(!demand.TryGetValue(b,out var size)){discarded++;return;}
            width=full?420:Math.Max(width,size);
            if(page=="探索")_=SampleHalo(b,bytes);
            using var file=new MemoryStream(bytes);
            using var stream=file.AsRandomAccessStream();
            var image=new BitmapImage{DecodePixelWidth=width};
            Book.Requests++;
            await image.SetSourceAsync(stream);
            Book.Opened++;
            token.ThrowIfCancellationRequested();
            if(!demand.ContainsKey(b)){discarded++;return;}
            if(cache.Remove(b,out var old)){resident-=old.Bytes;lru.Remove(old.Node);}
            long cost=(long)image.PixelWidth*image.PixelHeight*4;
            cache[b]=new(image,width,cost,lru.AddFirst(b));
            resident+=cost;
            TrimImages();
            if(demand[b]<=width)demand.Remove(b);
            peakBytes=Math.Max(peakBytes,resident);
            if(targets.TryGetValue(b,out var views))
                foreach(var target in views)
                    if(target==Poster?current==b:mounted.Contains(target)&&target.DataContext==b)
                        Assign(target,image);
        }catch(OperationCanceledException){canceledImages++;}
        catch(Exception ex) when(ex is NativeShelf.Core.UserError or IOException or InvalidDataException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException){
            if(ex is System.Runtime.InteropServices.COMException && !string.IsNullOrEmpty(path))source.Thumbnails?.Invalidate(path);
            if(!token.IsCancellationRequested){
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
