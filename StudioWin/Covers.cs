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
    const long PixelBudget=48*1024*1024;
    record Entry(BitmapImage Image,int Width,long Bytes,LinkedListNode<Book> Node);
    readonly Dictionary<Book,Entry> cache=[];
    readonly LinkedList<Book> lru=new();
    readonly HashSet<Book> decoding=[];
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
            foreach(var book in waitingFor)Want(book,Band(Book.CardHeight/1.39),null);
            if(current!=null)Want(current,Landscape.Visibility==Visibility.Visible?420:Band(Poster.Width),Poster);
            foreach(var img in mounted){
                if(img.DataContext is not Book b || img.Parent is not Grid box || box.ActualWidth<=0)continue;
                var view=current==null?Scroll:Detail;
                if((img.Tag is true)!=(current!=null))continue;
                var y=box.TransformToVisual(view).TransformPoint(default).Y;
                if(y+box.ActualHeight<=0 || y>=view.ViewportHeight)continue;
                Want(b,Band(box.ActualWidth),img);
            }
            if(current==null && plan.list==results)
                foreach(int i in ahead)Want(results[i],Band(Book.CardHeight/1.39),null);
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
        foreach(var (book,width) in demand){
            if(decoding.Count>=4 || (decoding.Count>=2 && !targets.ContainsKey(book) && !waitingFor.Contains(book)))break;
            if(cache.TryGetValue(book,out var entry)&&entry.Width>=width)continue;
            if(failedImages.Contains(book) || !decoding.Add(book))continue;
            Decode(book,width);
        }
    }
    async void Decode(Book b,int width)
    {
        // Online reads can fail synchronously before the first await. Leave Pump's enumeration first.
        if(!Demo)await System.Threading.Tasks.Task.Yield();
        try{
            bool full=b==current && b.Data!=null;
            var bytes=Demo?await File.ReadAllBytesAsync(Path.Combine(Book.Folder,b.FileName)):
                await online.Media(full?b.Data.Cover.Path:b.FileName,true,CancellationToken.None);
            if(!demand.TryGetValue(b,out var size)){discarded++;return;}
            width=full?420:Math.Max(width,size);
            using var file=new MemoryStream(bytes);
            using var stream=file.AsRandomAccessStream();
            var image=new BitmapImage{DecodePixelWidth=width};
            Book.Requests++;
            await image.SetSourceAsync(stream);
            Book.Opened++;
            if(!demand.ContainsKey(b)){discarded++;return;}
            if(cache.Remove(b,out var old)){resident-=old.Bytes;lru.Remove(old.Node);}
            long cost=(long)width*(int)Math.Ceiling(width*600d/420)*4;
            cache[b]=new(image,width,cost,lru.AddFirst(b));
            resident+=cost;
            while(resident>PixelBudget){
                var victim=lru.Last.Value;
                resident-=cache[victim].Bytes;
                cache.Remove(victim);
                lru.RemoveLast();
                evicted++;
            }
            if(demand[b]<=width)demand.Remove(b);
            peakBytes=Math.Max(peakBytes,resident);
            if(targets.TryGetValue(b,out var views))
                foreach(var target in views)
                    if(target==Poster?current==b:mounted.Contains(target)&&target.DataContext==b)
                        Assign(target,image);
            if(waitingFor.Remove(b) && waitingFor.Count==0){
                var resume=whenReady;
                whenReady=null;
                resume();
            }
        }catch(Exception ex) when(!Demo && ex is NativeShelf.Core.UserError or IOException or System.Runtime.InteropServices.COMException or ArgumentException){
            failedImages.Add(b);
        }finally{
            decoding.Remove(b);
            Pump();
        }
    }
}
