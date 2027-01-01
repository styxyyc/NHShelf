using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

// Most books have one target. Only repeated appearances need extra storage.
internal sealed class CoverTargets
{
    readonly Dictionary<Book,Image> primary=[];
    readonly List<(Book Book,Image View)> extra=[];
    internal bool Contains(Book book)=>primary.ContainsKey(book);
    internal void Clear(){primary.Clear();extra.Clear();}
    internal void Add(Book book,Image view){
        if(!primary.TryAdd(book,view))extra.Add((book,view));
    }
    internal void Apply(Book book,BitmapImage image,Action<Book,Image,BitmapImage> assign){
        if(!primary.TryGetValue(book,out var first))return;
        assign(book,first,image);
        foreach(var other in extra)
            if(other.Book==book)assign(book,other.View,image);
    }
}

public sealed partial class Main
{
    // One UI-thread owner. A larger decode replaces the previous size for the same book.
    long PixelBudget=>desktopPrefs.MemoryLimit*1024L*1024;
    CoverCache cache=new();
    readonly CoverQueue coverQueue=new();
    readonly CoverTargets targets=new();
    readonly List<CoverViewport.Target> visible=[];
    bool planQueued;
    double Scale=>Root.XamlRoot?.RasterizationScale??1;

    // Recycled buffer rows still bind cached images. Prefetch schedules the
    // next plan when their indices enter the visible range.
    void CoverChanged(Image image){
        if(viewport.Buffered(image,coverWindow,results))return;
        PlanImages();
    }
    void CoverSized(object sender,SizeChangedEventArgs args)=>CoverChanged((Image)sender);
    void DetailMoved(object sender,ScrollViewerViewChangedEventArgs args){UpdateMini();PlanImages();}
    void Mount(object sender,RoutedEventArgs args)
    {
        var img=(Image)sender;
        viewport.Add(img);
        BindCover(img,img.DataContext as Book);
        PlanImages();
    }
    void Unmount(object sender,RoutedEventArgs args)
    {
        var img=(Image)sender;
        // A recycled template can already be attached again when Unloaded arrives.
        if(img.IsLoaded)return;
        viewport.Remove(img);
        img.Source=null;
        PlanImages();
    }
    void ClearTile(ItemsRepeater sender,ItemsRepeaterElementClearingEventArgs args)
    {
        if(args.Element is not Grid tile)return;
        StopHover(tile,true);
        tile.Tag=null;
        Reveal(tile,false);
        ReleaseActions(tile);
        if(Picture(tile) is Image cover)cover.Source=null;
        if(sender!=Books)PlanImages();
    }
    void BindCover(Image image,Book book){
        var next=book==null?null:cache.ImageFor(book);
        if(image.Source!=next)image.Source=next;
    }
    void Rebind(FrameworkElement sender,DataContextChangedEventArgs args)
    {
        var image=(Image)sender;
        BindCover(image,args.NewValue as Book);
        if(sender.IsLoaded)CoverChanged(image);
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
            var scale=Scale;
            int Band(double dip)=>(dip*scale) switch {<=160=>160,<=224=>224,<=288=>288,<=352=>352,_=>420};
            coverQueue.Begin();
            targets.Clear();
            if(current!=null)Want(current,Landscape.Visibility==Visibility.Visible?420:Band(Poster.Width),Poster,Poster.Source);
            bool forward=current==null && StreamPage && coverWindow.LeadingEdge;
            viewport.Collect(visible,current!=null,forward);
            if(hoverBuffer!=null && page=="发现" && current==null)
                hoverBuffer.Restrict(visible.Select(v=>v.Book.Id));
            foreach(var item in visible)Want(item.Book,Band(item.Width),item.Image,item.Source);
            visible.Clear();
            if(current==null && page=="探索" && Offered!=null){
                foreach(var upcoming in results.Skip(Math.Max(0,feed.Deck.Position-3)).Take(7).Where(b=>b!=Offered))
                    Want(upcoming,Band(316),null);
            }
            if(current==null && page!="探索" && coverWindow.Matches(results)){
                int width=Band(Book.CardHeight/1.39);
                foreach(int i in coverWindow.Neighbors(StreamPage,columns,desktopPrefs.Policy))
                    if(!targets.Contains(results[i]))Want(results[i],width,null);
            }
            coverQueue.Reconcile(targets);
            Pump();
        });
    }
    void Want(Book b,int width,Image target,ImageSource displayed=null)
    {
        if(target!=null)targets.Add(b,target);
        if(cache.TryGetValue(b,out var entry)){
            if(target!=null && displayed!=entry.Image){
                Assign(target,entry.Image);
                if(entry.Width>=width)Book.Hits++;
            }
            if(entry.Width>=width)return;
        }
        coverQueue.Want(b,width);
    }
    void AssignCurrent(Book book,Image target,BitmapImage image){
        if(target==Poster?current==book:viewport.Contains(target)&&target.DataContext==book)
            Assign(target,image);
    }
    void Assign(Image target,BitmapImage image)
    {
        target.Source=image;
        if(target==Poster && current!=null)Frame(()=>{if(current!=null)PosterReady(null,null);});
    }
    void Pump()
    {
        if(planQueued || !coverQueue.HasPending)return;
        bool stream=current==null && StreamPage;
        int ahead=stream && Loading.Visibility==Visibility.Visible?0:stream && !coverWindow.Limited?2:1;
        coverQueue.Dispatch(targets,stream,ahead,http.Rates,session.Token,request.Token,Decode);
    }
    async void Decode(Book b,int width,CancellationToken token,bool speculative)
    {
        bool full=b==current && b.Data!=null;
        string path=full?b.Data.Cover.Path:b.FileName;
        var source=online;
        var local=b.LocalPath;
        bool StillCurrent()=>ReferenceEquals(source,online) && local==b.LocalPath &&
            (local!=null || path==(full?b.Data?.Cover.Path:b.FileName));
        var priority=speculative?NativeShelf.Core.Urgency.Prefetch:
            coverQueue.Running==1 || full?NativeShelf.Core.Urgency.Immediate:NativeShelf.Core.Urgency.Interactive;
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
            int size=coverQueue.Width(b);
            if(!StillCurrent() || size==0)return;
            width=full?420:Math.Max(width,size);
            if(page=="探索")_=SampleHalo(b,bytes);
            using var file=new MemoryStream(bytes);
            using var stream=file.AsRandomAccessStream();
            var image=new BitmapImage{DecodePixelWidth=width};
            Book.Requests++;
            await image.SetSourceAsync(stream);
            Book.Opened++;
            token.ThrowIfCancellationRequested();
            if(!StillCurrent() || coverQueue.Width(b)==0)return;
            cache.Store(b,image,width,PixelBudget,targets.Contains);
            coverQueue.Delivered(b,width);
            targets.Apply(b,image,AssignCurrent);
            // A prefetched row may already be bound outside the visible
            // targets. Fill it now, before it crosses the viewport edge.
            if(!targets.Contains(b)){
                foreach(var tile in viewport.Images)
                    if(tile.DataContext==b && tile.Source==null)tile.Source=image;
            }
        }catch(OperationCanceledException) when(token.IsCancellationRequested){return;}
        catch(Exception ex) when(ex is OperationCanceledException or NativeShelf.Core.UserError or IOException or InvalidDataException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException){
            if(token.IsCancellationRequested || !StillCurrent())return;
            if(ex is System.Runtime.InteropServices.COMException && !string.IsNullOrEmpty(path))source.Thumbnails?.Invalidate(path);
            coverQueue.Fail(b,speculative);
        }finally{
            coverQueue.Finish(b,speculative,targets.Contains(b));
            Pump();
        }
    }
}
