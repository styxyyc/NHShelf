using System.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Shelf.Reading;

internal sealed partial class ReaderView
{
    readonly Windows.UI.ViewManagement.UISettings ui=new();
    bool moving;
    double goal,position,wheelRemainder;
    long lastFrame,lastWheel;
    CompositionPropertySet motion;
    ScalarKeyFrameAnimation glide;
    ExpressionAnimation compensate;
    const double DecayMs=34;
    double animatedGoal;
    CubicBezierEasingFunction ease;
    // ScrollViewer owns layout, hit testing and progress. Only interpolate the
    // difference between its translation and the eased page offset on screen.
    void StartGlide(){
        if(motion==null){
            ElementCompositionPreview.SetIsTranslationEnabled(sheet,true);
            var compositor=ElementCompositionPreview.GetElementVisual(sheet).Compositor;
            motion=compositor.CreatePropertySet();
            glide=compositor.CreateScalarKeyFrameAnimation();
            glide.Duration=TimeSpan.FromMilliseconds(6*DecayMs);
            ease=compositor.CreateCubicBezierEasingFunction(new(.16f,.96f),new(.4f,1));
            compensate=compositor.CreateExpressionAnimation("Vector3(0, -scroll.Translation.Y - motion.Y, 0)");
            compensate.SetReferenceParameter("motion",motion);
            compensate.SetReferenceParameter("scroll",ElementCompositionPreview.GetScrollViewerManipulationPropertySet(view));
        }
        motion.InsertScalar("Y",(float)position);
        animatedGoal=double.NaN;
        ElementCompositionPreview.GetElementVisual(sheet).StartAnimation("Translation",compensate);
    }
    void StopMotion(){
        if(!moving)return;
        moving=false;
        var visual=ElementCompositionPreview.GetElementVisual(sheet);
        visual.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation",default);
        motion.StopAnimation("Y");
        CompositionTarget.Rendering-=Advance;
    }
    void ScrollBy(double distance){
        bool continuing=moving && Math.Sign(distance)==Math.Sign(goal-position);
        if(!continuing)goal=position=view.VerticalOffset;
        goal=Math.Clamp(goal+distance,0,view.ScrollableHeight);
        if(!ui.AnimationsEnabled){
            StopMotion();
            view.ChangeView(null,goal,null,true);
            return;
        }
        // Coalesce same-direction deltas until the next render. Restarting the
        // clock on every input starves the easing step on high-rate wheels.
        if(continuing)return;
        if(!moving){
            moving=true;
            CompositionTarget.Rendering+=Advance;
        }
        StartGlide();
        lastFrame=Stopwatch.GetTimestamp();
        MoveTo(position+distance*.32);
    }
    void Advance(object sender,object args){
        long now=Stopwatch.GetTimestamp();
        double elapsed=Stopwatch.GetElapsedTime(lastFrame,now).TotalMilliseconds;
        lastFrame=now;
        MoveTo(goal+(position-goal)*Math.Exp(-elapsed/DecayMs));
    }
    void MoveTo(double y){
        position=Math.Clamp(y,Math.Min(position,goal),Math.Max(position,goal));
        if(Math.Abs(goal-position)<.6){
            position=goal;
            StopMotion();
        }
        if(moving && animatedGoal!=goal){
            animatedGoal=goal;
            // Rebase on the logical offset. Restarting at the previous visual
            // value would hold a frame on every new wheel target.
            glide.InsertKeyFrame(0,(float)position);
            glide.InsertKeyFrame(1,(float)goal,ease);
            motion.StartAnimation("Y",glide);
        }
        view.ChangeView(null,position,null,true);
    }
    internal void ScrollWheel(int delta,bool control=false,Point? at=null){
        if(delta==0 || disposed || overview!=null)return;
        if(control){
            wheelRemainder=0;
            ZoomAt(Math.Pow(1.1,Math.Clamp(delta/120d,-4,4)),at??new Point(view.ActualWidth/2,view.ActualHeight/2));
            return;
        }
        if(Strip || (delta<0?view.VerticalOffset+1<view.ScrollableHeight:view.VerticalOffset>1)){
            wheelRemainder=0;
            ScrollBy(-delta*1.2);
            return;
        }
        long now=Environment.TickCount64;
        if(now-lastWheel>240 || Math.Sign(delta)!=Math.Sign(wheelRemainder))wheelRemainder=0;
        lastWheel=now;
        wheelRemainder+=delta;
        int turns=(int)(wheelRemainder/120);
        wheelRemainder-=turns*120;
        if(turns!=0)Turn(-turns);
    }

    readonly record struct Pin(int Page,Point Pointer,double X,double Y);
    void ZoomAt(double factor,Point at){
        StopMotion();
        Pin? pin=null;
        foreach(var (page,image) in visible){
            double x=(view.HorizontalOffset+at.X-Canvas.GetLeft(image))/image.Width;
            double y=(view.VerticalOffset+at.Y-Canvas.GetTop(image))/image.Height;
            if(x>=0 && x<=1 && y>=0 && y<=1){pin=new(page,at,x,y);break;}
        }
        zoom=factor==0?1:Math.Clamp(zoom*factor,.4,5);
        if(zoom!=state.Zoom){
            state=state with{Zoom=zoom,FollowAccount=false};
            ReflectSettings();
        }
        _=Render(target,true,false,pin);
    }
    void PositionView(double x,double y,Pin? pin){
        if(pin is {} a && visible.TryGetValue(a.Page,out var image)){
            x=Canvas.GetLeft(image)+a.X*image.Width-a.Pointer.X;
            y=Canvas.GetTop(image)+a.Y*image.Height-a.Pointer.Y;
        }
        view.ChangeView(Math.Clamp(x,0,view.ScrollableWidth),Math.Clamp(y,0,view.ScrollableHeight),null,true);
    }
}
