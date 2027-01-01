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
    record State(string Page,string Query,int Filter,double Offset,Book Detail,double DetailOffset,
        Book Anchor,double Y,int Columns,double Height,bool Hot,bool Keyboard,Book RelatedOrigin,Feed Feed,Feed Prior,bool Reviewing,bool Expanded=false,int StartPage=1);

    Grid Tile(ItemsRepeater repeater,Book book)
    {
        if(book==null || repeater.ItemsSource is not IList<Book> items)return null;
        int i=items.IndexOf(book);
        return i>=0 && repeater.TryGetElement(i) is Grid tile && tile.DataContext==book ? tile:null;
    }
    static double Top(UIElement element,UIElement view)=>element.TransformToVisual(view).TransformPoint(default).Y;
    static Image Picture(Grid tile)=>tile?.FindName("CoverArt") as Image;
    State Snapshot(Book clicked=null,bool hot=false,bool keyboard=false)
    {
        var tile=Tile(hot?Hot:Books,clicked);
        if(tile==null && Scroll.VerticalOffset>0){
            var first=viewport.Range().first;
            if(first<results.Count)tile=Tile(Books,results[first]);
        }
        bool exploring=feed?.Deck!=null;
        return new(page,query,Language.SelectedIndex,Scroll.VerticalOffset,current,Detail.VerticalOffset,
            tile?.DataContext as Book,tile==null?0:Top(tile,Scroll),columns,Book.CardHeight,hot,keyboard,current==null?null:clicked,feed,
            exploring?priorExplore:null,exploring && reviewExplore,current!=null && AllPages.ItemsSource!=null,stripStart);
    }

    void NextNavigation()
    {
        EndFlight();
        listWheel?.Stop();
        navigation++;
        rangePending=scrollMoving=false;
        coverWindow.Reset();
        Failure.IsOpen=false;
        retryRequest=null;
        pendingExplore=default;
        ResetPreviews();
        request.Cancel();
        appending=null;
        More.IsEnabled=true;
        request=new();
        Loading.Visibility=Visibility.Collapsed;
        if(Still.Source!=null)DropStill();
    }
    void Slide(UIElement element,float x,float y,int ms=150)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(element,true);
        var visual=ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Translation");
        element.Translation=Vector3.Zero;
        if(!MotionEnabled)return;
        var compositor=visual.Compositor;
        var slide=compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0,new Vector3(x,y,0));
        slide.InsertKeyFrame(1,Vector3.Zero,compositor.CreateCubicBezierEasingFunction(new(.16f,.76f),new(.32f,1)));
        slide.Duration=TimeSpan.FromMilliseconds(ms);
        visual.StartAnimation("Translation",slide);
    }

    static int SidebarIndex(string name)=>name switch{
        "发现"=>0,"探索"=>1,"收藏"=>2,"历史"=>3,"书库"=>4,"下载"=>5,"设置"=>6,"账户"=>7,_=>-1
    };

    async void SwitchList(Action commit,float x,float y)
    {
        int version=navigation;
        if(Detail.Visibility==Visibility.Visible || !MotionEnabled){
            commit();
            return;
        }
        var before=page;
        // A 4K snapshot stalls navigation before the new page can even be laid out.
        // Animate the incoming layer directly above a full-HD pixel budget.
        if(Surface.ActualWidth*Surface.ActualHeight*Scale*Scale>1920*1080){
            commit();
            if(version!=navigation)return;
            int step=Math.Sign(SidebarIndex(page)-SidebarIndex(before));
            float travel=step==0?y*.55f:step*10;
            Slide(Tools,x*.45f,travel,155);
            Slide(Scroll,x*.45f,travel,155);
            return;
        }
        var bitmap=new RenderTargetBitmap();
        try{await bitmap.RenderAsync(Surface);}
        catch(Exception ex) when(ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException){
            if(version==navigation)commit();
            return;
        }
        if(version!=navigation)return;
        ElementCompositionPreview.SetIsTranslationEnabled(Still,true);
        Still.Source=bitmap;
        PreviousList.IsHitTestVisible=false;
        PreviousList.Visibility=Visibility.Visible;
        commit();
        if(version!=navigation)return;
        int from=SidebarIndex(before),to=SidebarIndex(page);
        int direction=from>=0 && to>=0?Math.Sign(to-from):0;
        float enter=direction==0?y*.55f:direction*14;
        float exit=direction==0?0:-direction*7;
        int duration=225,fade=105;
        if(direction!=0)x=0;
#if SHELF_CHECKS
        if(navVariant=='A'){enter=direction*4;exit=0;duration=145;fade=75;}
        if(navVariant=='C'){enter=exit=0;duration=fade=0;}
        TraceNav(before,page,direction,"commit");
#endif
        // Keep one viewport until the destination has been arranged. Only the
        // outgoing animations own its lifetime, never the longer incoming slide.
        Frame(()=>{
            if(version!=navigation || Still.Source!=bitmap)return;
            if(!MotionEnabled || duration==0){DropStill();return;}
            var batch=Layer(Still).Compositor.CreateScopedBatch(Microsoft.UI.Composition.CompositionBatchTypes.Animation);
            FadePart(Still,1,0,0,fade);
            if(exit!=0)Slide(Still,0,exit,fade);
            batch.Completed+=(_,_)=>{if(version==navigation)DropStill();};
            batch.End();
            Slide(Tools,x*.45f,enter,duration);
            Slide(Scroll,x*.45f,enter,duration);
        });
    }
    void DropStill()
    {
#if SHELF_CHECKS
        TraceNav(page,page,0,"release");
#endif
        PreviousList.Visibility=Visibility.Collapsed;
        var visual=Layer(Still);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Translation");
        visual.Opacity=1;
        Still.Translation=Vector3.Zero;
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
    void Appear(UIElement element,float from,int milliseconds)
    {
        var visual=ElementCompositionPreview.GetElementVisual(element);
        if(!MotionEnabled){visual.Opacity=1;return;}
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
        detailSession.Dispose();
        detailSession=null;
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
            Detail.Visibility=Visibility.Collapsed;

            Detail.DataContext=null;Poster.DataContext=null;
            Poster.Source=Art.ImageSource=null;
            Mini.Visibility=Visibility.Collapsed;Mini.DataContext=null;
            if(page!="下载")downloadClock.Stop();
            Related.ItemsSource=null;
            foreach(Button page in Pages.Children)page.Content=null;
            AllPages.ItemsSource=null;
            Pages.Tag=null;
        }
        if(tile!=null && keyboard)((Button)tile.Children[0]).Focus(FocusState.Keyboard);
    }
}
