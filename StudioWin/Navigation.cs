using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Shelf;

public sealed partial class Main
{
    int closing, navigation, connections, completed;
    ConnectedAnimation flight;
    record State(string Page,string Query,int Filter,double Offset,Book Detail,double DetailOffset,
        Book Anchor,double Y,int Columns,double Height,bool Hot,bool Keyboard,Book RelatedOrigin);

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
            tile?.DataContext as Book,tile==null?0:Top(tile,Scroll),columns,Book.CardHeight,hot,keyboard,current==null?null:clicked);
    }

    void NextNavigation()
    {
        navigation++;
        flight?.Cancel();
        flight=null;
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
    void Connect(Image source,ScrollViewer viewport)
    {
        if(!preferences.AnimationsEnabled || source?.Source==null || source.ActualWidth<=0)return;
        double y=Top(source,viewport);
        if(y<0 || y+source.ActualHeight>viewport.ViewportHeight)return;
        var service=ConnectedAnimationService.GetForCurrentView();
        service.DefaultDuration=TimeSpan.FromMilliseconds(190);
        var animation=service.PrepareToAnimate("cover",source);
        animation.Configuration=new DirectConnectedAnimationConfiguration();
        flight=animation;
    }
    void Land(Image target)
    {
        if(flight==null)return;
        var animation=ConnectedAnimationService.GetForCurrentView().GetAnimation("cover");
        if(animation!=null && target?.Source!=null && target.ActualWidth>0 &&
            (target==Poster || (Top(target,Scroll)>=0 && Top(target,Scroll)+target.ActualHeight<=Scroll.ViewportHeight))){
            animation.Completed+=(_,_)=>{completed++;if(flight==animation)flight=null;};
            if(animation.TryStart(target)){connections++;return;}
        }
        flight.Cancel();
        flight=null;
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
            if(tile!=null && state.Keyboard)((Button)tile.Children[0]).Focus(FocusState.Keyboard);
            Land(Picture(tile));
            PlanImages();
        });
    }

    async void CloseDetail()
    {
        if(current==null)return;
        int version=++closing;
        current=null;
        Detail.IsHitTestVisible=false;
        Detail.IsEnabled=false;
        Tools.IsHitTestVisible=true;
        Language.IsEnabled=ViewButton.IsEnabled=RefreshButton.IsEnabled=true;
        foreach(Button shortcut in Shortcuts.Children)shortcut.IsEnabled=true;
        Scroll.IsEnabled=true;
        PlanImages();
        if(preferences.AnimationsEnabled){
            var visual=ElementCompositionPreview.GetElementVisual(Detail);
            var fade=visual.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1,0);
            fade.Duration=TimeSpan.FromMilliseconds(115);
            visual.StartAnimation("Opacity",fade);
            await Task.Delay(125);
            if(current!=null || version!=closing)return;
        }
        Detail.Visibility=Visibility.Collapsed;
        Related.ItemsSource=null;
        foreach(Button tile in Pages.Children)tile.Content=null;
        Pages.Tag=null;
        Poster.Source=Art.ImageSource=null;
    }
}
