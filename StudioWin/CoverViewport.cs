using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Shelf;

// Keep layout references only between Loaded and Unloaded. Recycled tiles get their
// current book from DataContext, never from the book they were created for.
internal sealed class CoverViewport
{
    readonly ItemsRepeater books;
    readonly ScrollViewer list,detail;
    readonly Dictionary<UIElement,int> indices=[];
    internal IReadOnlyDictionary<UIElement,int> Tiles=>indices;
    internal CoverViewport(ItemsRepeater books,ScrollViewer list,ScrollViewer detail)
    {
        this.books=books;
        this.list=list;
        this.detail=detail;
        books.ElementPrepared+=(_,e)=>indices[e.Element]=e.Index;
        books.ElementIndexChanged+=(_,e)=>indices[e.Element]=e.NewIndex;
        books.ElementClearing+=(_,e)=>indices.Remove(e.Element);
    }

    internal (int first,int last) Range(){
#if SHELF_CHECKS
        Ranges++;
#endif
        int first=int.MaxValue,last=-1;
        if(indices.Count==0)return(first,last);
        double origin=Origin(books,list).Y,height=list.ViewportHeight;
        foreach(var (element,index) in indices){
            var y=origin+element.ActualOffset.Y;
            if(y<height && y+element.ActualSize.Y>0){
                first=Math.Min(first,index);
                last=Math.Max(last,index);
            }
        }
        return(first,last);
    }

    readonly Dictionary<Image,(Grid Box,UIElement Tile,bool Detail)> entries=[];
    internal IEnumerable<Image> Images=>entries.Keys;
    internal bool Contains(Image image)=>entries.ContainsKey(image);
    internal bool Buffered(Image image,CoverWindow window,List<Book> items)=>
        entries.TryGetValue(image,out var entry) && entry.Tile is {} tile &&
        (!indices.TryGetValue(tile,out var index) || window.Outside(items,index));
    internal void Remove(Image image)=>entries.Remove(image);

    internal void Add(Image image)
    {
        var box=(Grid)image.Parent;
        DependencyObject child=box;
        while(VisualTreeHelper.GetParent(child) is {} parent){
            if(parent==books){entries[image]=(box,(UIElement)child,false);return;}
            if(parent==detail){entries[image]=(box,null,true);return;}
            child=parent;
        }
        entries[image]=(box,null,false);
    }

    internal readonly record struct Target(Book Book,Image Image,double Width,Point Position,ImageSource Source);
#if SHELF_CHECKS
    internal int Ranges,Transforms;
#endif
    Point Origin(UIElement item,ScrollViewer view){
#if SHELF_CHECKS
        Transforms++;
#endif
        return item.TransformToVisual(view).TransformPoint(default);
    }
    internal void Collect(List<Target> visible,bool inDetail,bool forward)
    {
        var view=inDetail?detail:list;
        visible.Clear();
        double height=view.ViewportHeight;
        var origin=inDetail?default:Origin(books,view);
        foreach(var (image,entry) in entries){
            if(entry.Detail!=inDetail)continue;
            var box=entry.Box;
            Point point;
            if(entry.Tile is {} tile){
                // Interior rows only need row/column order. For partial rows the
                // cover can already be outside even though its caption is visible.
                var offset=tile.ActualOffset;
                point=new(origin.X+offset.X,origin.Y+offset.Y);
                double bottom=point.Y+tile.ActualSize.Y;
                if(bottom<=0 || point.Y>=height)continue;
                if(point.Y<0 || bottom>height){
                    var cover=Origin(box,view);
                    if(cover.Y+box.ActualHeight<=0 || cover.Y>=height)continue;
                }
            }else{
                point=Origin(box,view);
                if(point.Y+box.ActualHeight<=0 || point.Y>=height)continue;
            }
            double width=box.ActualWidth;
            if(width>0 && image.DataContext is Book book)
                visible.Add(new(book,image,width,point,image.Source));
        }
        visible.Sort((a,b)=>{
            int order=(a.Source!=null).CompareTo(b.Source!=null);
            if(order!=0)return order;
            order=a.Position.Y.CompareTo(b.Position.Y);
            if(order!=0)return forward?-order:order;
            return a.Position.X.CompareTo(b.Position.X);
        });
    }
}
