global using static Shelf.TransitionVisuals;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

internal static class TransitionVisuals
{
    internal static Visual Layer(UIElement e)=>ElementCompositionPreview.GetElementVisual(e);
    internal static void FadePart(UIElement part,float start,float end,int delay,int duration)
    {
        var v=Layer(part);
        var a=v.Compositor.CreateScalarKeyFrameAnimation();
        a.InsertKeyFrame(0,start);
        a.InsertKeyFrame(1,end);
        a.DelayTime=TimeSpan.FromMilliseconds(delay);
        a.DelayBehavior=AnimationDelayBehavior.SetInitialValueBeforeDelay;
        a.Duration=TimeSpan.FromMilliseconds(duration);
        v.StartAnimation("Opacity",a);
    }
}

public sealed partial class Main
{
    Image flightSource;
    Windows.Foundation.Point? relatedStart;
    int flightId;
    bool flyingBack;
    Image OriginImage(Grid tile)=>tile==Offer?CentralImage:Picture(tile);

    void EndFlight()
    {
        if(flightSource==null)return;
        flightId++;
        flyingBack=false;
        if(relatedStart==null)flightSource.Opacity=1;
        relatedStart=null;
        Poster.Opacity=1;
        flightSource=null;
        FlightLayer.Visibility=Visibility.Collapsed;
        FlyingImage.Source=null;
        foreach(var e in new UIElement[]{Meta,PageHeading,PreviewScroll,Veil,Detail,DetailContent}){
            var v=Layer(e);
            v.StopAnimation("Opacity");
            v.Opacity=1;
        }
        Layer(Detail).Clip=null;
        var card=Layer(FlyingCard);
        card.StopAnimation("Scale");
        card.StopAnimation("Translation");
        FlyingCard.Translation=default;
        card.Scale=Vector3.One;
    }
    bool Lift(Grid origin)
    {
        if(!MotionEnabled || origin==null || (current!=null && !Inside(origin,Related)))return false;
        var image=OriginImage(origin);
        if(image?.Source==null || !image.IsLoaded || image.ActualWidth<1)return false;
        EndFlight();
        flightSource=image;
        FlyingImage.Source=image.Source;
        FlyingCard.Width=((Grid)image.Parent).ActualWidth;
        FlyingCard.Height=((Grid)image.Parent).ActualHeight;
        FlyingCard.Shadow??=new ThemeShadow();
        FlightLayer.Visibility=Visibility.Visible;
        ElementCompositionPreview.SetIsTranslationEnabled(FlyingCard,true);
        var p=((Grid)image.Parent).TransformToVisual(Surface).TransformPoint(default);
        FlyingCard.Translation=new((float)p.X,(float)p.Y,20);
        // The related repeater can recycle this thumbnail as soon as its source changes.
        if(current!=null)relatedStart=p;
        else image.Opacity=0;
        FadePart(Veil,0,1,0,145);
        var v=Layer(FlyingCard);
        v.CenterPoint=new(((Grid)image.Parent).ActualSize/2,0);
        var lift=v.Compositor.CreateVector3KeyFrameAnimation();
        lift.InsertKeyFrame(0,new(.975f,.975f,1));
        lift.InsertKeyFrame(1,new(1.08f,1.08f,1));
        lift.Duration=TimeSpan.FromMilliseconds(145);
        v.StartAnimation("Scale",lift);
        return true;
    }
    void ExpandCover(bool reverse,Action done=null)
    {
        var id=flightId;
        var image=flightSource;
        if(image==null || (relatedStart==null && (!image.IsLoaded || image.DataContext!=current)) || !MotionEnabled){
            EndFlight();done?.Invoke();return;
        }
        var from=relatedStart??((Grid)image.Parent).TransformToVisual(Surface).TransformPoint(default);
        var to=Poster.TransformToVisual(Surface).TransformPoint(default);
        var w=(float)FlyingCard.Width;
        var h=(float)FlyingCard.Height;
        var target=new Vector2((float)Poster.Width,(float)Poster.Height);
        if(target.X<1 || to.Y+target.Y<=0 || from.Y+h<=0 || from.Y>=Surface.ActualHeight){
            EndFlight();done?.Invoke();return;
        }
        var source=new Vector3((float)from.X,(float)from.Y,0);
        var end=new Vector3((float)to.X+(target.X-w)/2,(float)to.Y+(target.Y-h)/2,0);
        var center=new Vector3((Surface.ActualSize-new Vector2(w,h))/2,32);
        var middle=Vector3.Lerp((source+end)/2,center,.32f);
        var scale=new Vector3(target.X/w,target.Y/h,1);
        var duration=reverse?295:395;
        var card=Layer(FlyingCard);
        var c=card.Compositor;
        FlyingCard.Translation=Vector3.Zero;
        var batch=c.CreateScopedBatch(CompositionBatchTypes.Animation);
        var ease=c.CreateCubicBezierEasingFunction(new(.17f,.69f),new(.27f,1));
        var rise=c.CreateCubicBezierEasingFunction(new(.33f,0),new(.66f,.61f));
        void MovePart(string prop,Vector3 a,Vector3 peak,Vector3 b){
            var motion=c.CreateVector3KeyFrameAnimation();
            if(reverse || prop=="Translation")motion.InsertKeyFrame(0,reverse?b:a);
            motion.InsertKeyFrame(reverse?.52f:.39f,peak,rise);
            motion.InsertKeyFrame(1,reverse?a:b,ease);
            motion.Duration=TimeSpan.FromMilliseconds(duration);
            card.StartAnimation(prop,motion);
        }
        MovePart("Translation",source,middle,end);
        var zoom=Math.Max(1.1f,Math.Max(scale.X,scale.Y)*1.04f);
        MovePart("Scale",Vector3.One,new(zoom,zoom,1),scale);
        if(relatedStart!=null){
            FadePart(DetailContent,0,1,55,135);
        }else{
            var mask=c.CreateInsetClip();
            Layer(Detail).Clip=mask;
            void Edge(string side,float inset){
                var a=c.CreateScalarKeyFrameAnimation();
                a.InsertKeyFrame(0,reverse?0:inset);
                a.InsertKeyFrame(1,reverse?inset:0,ease);
                a.Duration=TimeSpan.FromMilliseconds(reverse?240:296);
                a.DelayTime=TimeSpan.FromMilliseconds(reverse?30:58);
                a.DelayBehavior=AnimationDelayBehavior.SetInitialValueBeforeDelay;
                mask.StartAnimation(side,a);
            }
            Edge("LeftInset",Math.Max(0,source.X));
            Edge("TopInset",Math.Max(0,source.Y));
            Edge("RightInset",Math.Max(0,Surface.ActualSize.X-source.X-w));
            Edge("BottomInset",Math.Max(0,Surface.ActualSize.Y-source.Y-h));
            FadePart(Detail,reverse?1:0,reverse?0:1,reverse?155:55,reverse?120:135);
        }
        FadePart(Veil,reverse?0:1,0,0,220);
        FadePart(Meta,reverse?1:0,reverse?0:1,reverse?0:175,reverse?95:180);
        foreach(var e in new UIElement[]{PreviewScroll,PageHeading})
            FadePart(e,reverse?1:0,reverse?0:1,reverse?0:245,reverse?90:150);
        batch.Completed+=(_,_)=>{
            if(id!=flightId)return;
            EndFlight();
            done?.Invoke();
        };
        batch.End();
    }
    bool ReturnCover(State state)
    {
        if(flyingBack)return true;
        // Interrupt an unfinished entrance without jumping to the fully open pose.
        if(flightSource!=null){EndFlight();return false;}
        if(current==null || state.Detail!=null || state.Feed!=feed || !MotionEnabled)return false;
        var tile=page=="探索"?Offer:Tile(state.Hot?Hot:Books,current);
        if(tile==null || tile.DataContext!=current || Poster.Source==null)return false;
        var source=OriginImage(tile);
        if(source?.Source==null || !source.IsLoaded || source.ActualWidth<1)return false;
        var book=current;
        EndFlight();
        flightSource=source;
        FlyingCard.Width=((Grid)source.Parent).ActualWidth;
        FlyingCard.Height=((Grid)source.Parent).ActualHeight;
        FlyingImage.Source=Poster.Source;
        FlightLayer.Visibility=Visibility.Visible;
        ElementCompositionPreview.SetIsTranslationEnabled(FlyingCard,true);
        Layer(FlyingCard).CenterPoint=new(((Grid)source.Parent).ActualSize/2,0);
        source.Opacity=Poster.Opacity=0;
        flyingBack=true;
        ExpandCover(true,()=>{
            if(current!=book)return;
            NextNavigation();
            CommitBack(state);
        });
        return true;
    }
}
