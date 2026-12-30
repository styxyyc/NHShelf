using System;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    int navigation;
    bool returning=>current==null && Detail.Visibility==Visibility.Visible;
    readonly HashSet<Book> waitingFor=[];
    Action whenReady;
    record State(string Page,string Query,int Filter,double Offset,Book Detail,double DetailOffset,
        Book Anchor,double Y,int Columns,double Height,bool Hot,bool Keyboard,Book RelatedOrigin,Feed Feed);

    Grid Tile(ItemsRepeater repeater,Book book)
    {
        if(book==null || repeater.ItemsSource is not List<Book> items)return null;
        int i=items.IndexOf(book);
        return i>=0 && repeater.TryGetElement(i) is Grid tile && tile.DataContext==book ? tile:null;
    }
    static double Top(UIElement element,UIElement view)=>element.TransformToVisual(view).TransformPoint(default).Y;
    static Image Picture(Grid tile)=>tile?.FindName("CoverArt") as Image;
    State Snapshot(Book clicked=null,bool hot=false,bool keyboard=false)
    {
        var tile=Tile(hot?Hot:Books,clicked);
        if(tile==null && Scroll.VerticalOffset>0){
            var first=VisibleRange().first;
            if(first<results.Count)tile=Tile(Books,results[first]);
        }
        return new(page,query,Language.SelectedIndex,Scroll.VerticalOffset,current,Detail.VerticalOffset,
            tile?.DataContext as Book,tile==null?0:Top(tile,Scroll),columns,Book.CardHeight,hot,keyboard,current==null?null:clicked,feed);
    }

    void NextNavigation()
    {
        navigation++;
        request.Cancel();
        request=new();
        Loading.Visibility=Visibility.Collapsed;
        if(Still.Source!=null)DropStill();
        waitingFor.Clear();
        whenReady=null;
    }
    void Slide(UIElement element,float x,float y,int ms=150)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element,true);
        var visual=ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Translation");
        element.Translation=Vector3.Zero;
        if(!preferences.AnimationsEnabled)return;
        var compositor=visual.Compositor;
        var slide=compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0,new Vector3(x,y,0));
        slide.InsertKeyFrame(1,Vector3.Zero,compositor.CreateCubicBezierEasingFunction(new(.16f,.76f),new(.32f,1)));
        slide.Duration=TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Translation",slide);
    }

    // A recycled Image can have a Source before its pixels reach the compositor.
    // Hold just the outgoing viewport for the list's layout and first render.
    async void SwitchList(Action commit,float x,float y)
    {
        int version=navigation;
        if(Detail.Visibility==Visibility.Visible){
            commit();
            return;
        }
        if(Still.Source==null){
            var bitmap=new RenderTargetBitmap();
            await bitmap.RenderAsync(Surface);
            if(version!=navigation)return;
            Still.Source=bitmap;
            PreviousList.Visibility=Visibility.Visible;
        }
        commit();
        Frame(()=>Frame(()=>{
            DropStill();
            Slide(ShelfContent,x,y);
            Slide(Heading,x,y);
        }));
    }
    void DropStill()
    {
        PreviousList.Visibility=Visibility.Collapsed;
        Still.Source=null;
    }

    void Frame(Action action)
    {
        int version=navigation;
        void Render(object sender,object args){
            CompositionTarget.Rendering-=Render;
            if(version==navigation)action();
        }
        CompositionTarget.Rendering+=Render;
    }
    // Keep the current view intact for a cold cover. Decode completion resumes only the latest request.
    bool StageCovers(IEnumerable<Book> books, Action action)
    {
        if(!Demo)return false;
        foreach(var book in books)
            if(!cache.ContainsKey(book))waitingFor.Add(book);
        if(waitingFor.Count==0)return false;
        whenReady=action;
        PlanImages();
        return true;
    }

    void Appear(UIElement element,float from,int milliseconds)
    {
        var visual=ElementCompositionPreview.GetElementVisual(element);
        if(!preferences.AnimationsEnabled){visual.Opacity=1;return;}
        var animation=visual.Compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(0,from);
        animation.InsertKeyFrame(1,1);
        animation.Duration=TimeSpan.FromMilliseconds(milliseconds);
        visual.StartAnimation("Opacity",animation);
    }

    void Restore(State state,Book clicked)
    {
        bool changed=state.Columns!=columns || state.Height!=Book.CardHeight;
        double offset=state.Offset;
        int index=results.IndexOf(state.Anchor);
        if(changed && !state.Hot && index>=0 && realized.Count>0){
            var row=realized.FirstOrDefault(p=>p.Key is Grid g && g.ActualHeight>0);
            if(row.Key is Grid sample){
                double stride=sample.ActualHeight+sample.Margin.Top+sample.Margin.Bottom;
                offset=Scroll.VerticalOffset+Top(sample,Scroll)+(index/columns-row.Value/columns)*stride-state.Y;
            }
        }
        if(Math.Abs(Scroll.VerticalOffset-offset)>.5)Scroll.ChangeView(null,Math.Max(0,offset),null,true);
        Frame(()=>{
            var anchorTile=Tile(Books,state.Anchor);
            if(changed && !state.Hot && anchorTile!=null){
                var correction=Top(anchorTile,Scroll)-state.Y;
                if(Math.Abs(correction)>.5)Scroll.ChangeView(null,Math.Max(0,Scroll.VerticalOffset+correction),null,true);
            }
            var tile=Tile(state.Hot?Hot:Books,clicked);
            RevealList(tile,state.Keyboard);
            PlanImages();
        });
    }

    // Restore the list under the opaque detail first. Neither surface changes opacity.
    void PrepareList()
    {
        if(current==null)return;
        current=null;
        Detail.IsHitTestVisible=false;
        Tools.IsHitTestVisible=true;
        Language.IsEnabled=ViewButton.IsEnabled=RefreshButton.IsEnabled=true;
        foreach(Button shortcut in Shortcuts.Children)shortcut.IsEnabled=true;
        Scroll.IsEnabled=true;
        PlanImages();
    }

    void RevealList(Grid tile=null,bool keyboard=false,float direction=-1)
    {
        if(current!=null)return;
        if(Detail.Visibility==Visibility.Visible){
            if(Demo && Picture(tile) is Image image && image.Source==null && tile.DataContext is Book b){
                if(!cache.TryGetValue(b,out var entry)){
                    StageCovers([b],()=>RevealList(Tile(Books,b)??Tile(Hot,b),keyboard));
                    return;
                }
                image.Source=entry.Image;
            }
            Detail.Visibility=Visibility.Collapsed;
            Slide(ShelfContent,direction*14,0);
            Slide(Heading,direction*14,0);
            Detail.DataContext=null;
            Poster.Source=Art.ImageSource=null;
            Related.ItemsSource=null;
            foreach(Button page in Pages.Children)page.Content=null;
            Pages.Tag=null;
        }
        if(tile!=null && keyboard)((Button)tile.Children[0]).Focus(FocusState.Keyboard);
    }
}
