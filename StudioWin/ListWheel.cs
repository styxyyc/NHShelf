using System.Diagnostics;
using Microsoft.UI.Composition;
using CompositionTarget=Microsoft.UI.Xaml.Media.CompositionTarget;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.System;
namespace Shelf;

public sealed partial class Main
{
    ListWheel listWheel;
    const uint GetWheelScrollLines=0x0068;
    void WheelCards(object sender,PointerRoutedEventArgs e){
        var p=e.GetCurrentPoint(Scroll).Properties;
        if(current!=null || !MotionEnabled || e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse ||
           e.KeyModifiers!=VirtualKeyModifiers.None || p.IsHorizontalMouseWheel || p.IsLeftButtonPressed ||
           Math.Abs(p.MouseWheelDelta)!=120 || !WheelLines(GetWheelScrollLines,0,out uint lines,0) || lines==0 || lines==uint.MaxValue){
            listWheel?.Stop();
            return;
        }
        e.Handled=StepList(-p.MouseWheelDelta/120*40d*lines);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    static extern bool WheelLines(uint action,uint param,out uint value,uint flags);
    bool StepList(double distance){
        if(Math.Abs(distance)>Scroll.ViewportHeight/2){
            listWheel?.Stop();
            return false;
        }
        listWheel??=new(Scroll,ShelfContent);
        return listWheel.Step(distance);
    }
}

// Leave virtualization, scrollbar and final offsets with ScrollViewer. Smooth
// only wheel notches. The compositor interpolates between layout updates.
internal sealed class ListWheel
{
    readonly ScrollViewer view;
    readonly UIElement host;
    readonly Visual visual;
    readonly CompositionPropertySet state;
    readonly ScalarKeyFrameAnimation curve;
    readonly CompositionEasingFunction ease;
    readonly ExpressionAnimation correction;
    const double Duration=120;
    struct Impulse{
        public double Start,End;
        public long Time;
        public double At(long now){
            // Cubic Bézier with linear time and Y controls .08 and .92.
            double t=Math.Min(1,Stopwatch.GetElapsedTime(Time,now).TotalMilliseconds/Duration);
            return Start+(End-Start)*t*(.24+t*(2.28-1.52*t));
        }
    }
    Impulse even,odd;
    double target=>even.End+odd.End;
    bool alternate;
    int direction;
    internal bool Active=>direction!=0;

    internal ListWheel(ScrollViewer view,UIElement host){
        this.view=view;
        this.host=host;
        visual=ElementCompositionPreview.GetElementVisual(host);
        var c=visual.Compositor;
        state=c.CreatePropertySet();
        curve=c.CreateScalarKeyFrameAnimation();
        curve.Duration=TimeSpan.FromMilliseconds(Duration);
        ease=c.CreateCubicBezierEasingFunction(new(1f/3,.08f),new(2f/3,.92f));
        correction=c.CreateExpressionAnimation("Vector3(0, -scroll.Translation.Y - wheel.Even - wheel.Odd, 0)");
        correction.SetReferenceParameter("scroll",ElementCompositionPreview.GetScrollViewerManipulationPropertySet(view));
        correction.SetReferenceParameter("wheel",state);
    }
    internal bool Step(double distance){
        int sign=Math.Sign(distance);
        double start=direction==sign?target:view.VerticalOffset;
        double next=Math.Clamp(start+distance,0,view.ScrollableHeight);
        if(next==start)return direction!=0;
        long now=Stopwatch.GetTimestamp();
        if(direction==0){
            ElementCompositionPreview.SetIsTranslationEnabled(host,true);
            even=new(){Start=start,End=start};
            odd=default;
            CompositionTarget.Rendering+=Advance;
            state.InsertScalar("Even",(float)start);
            state.InsertScalar("Odd",0);
            visual.StartAnimation("Translation",correction);
        }
        if(direction!=0 && direction!=sign){
            // Reverse from both live visual values, not the native offset
            // which can already be ahead of the image on screen.
            double correction=(next-target)/2;
            Animate("Even",ref even,now,correction);
            Animate("Odd",ref odd,now,correction);
        }else{
            // Overlapping impulses avoid holding a frame on each retarget.
            alternate=!alternate;
            if(alternate)Animate("Even",ref even,now,next-start);
            else Animate("Odd",ref odd,now,next-start);
        }
        direction=sign;
        return true;
    }
    void Advance(object sender,object args){
        long now=Stopwatch.GetTimestamp();
        bool done=Stopwatch.GetElapsedTime(Math.Max(even.Time,odd.Time),now).TotalMilliseconds>=Duration;
        view.ChangeView(null,done?target:even.At(now)+odd.At(now),null,true);
        if(done)Stop();
    }
    void Animate(string key,ref Impulse part,long now,double delta){
        part.Start=part.At(now);
        part.Time=now;
        part.End+=delta;
        curve.InsertKeyFrame(1,(float)part.End,ease);
        state.StartAnimation(key,curve);
    }
    internal void Stop(){
        if(direction==0)return;
        direction=0;
        CompositionTarget.Rendering-=Advance;
        visual.StopAnimation("Translation");
        ElementCompositionPreview.SetIsTranslationEnabled(host,false);
        state.StopAnimation("Even");
        state.StopAnimation("Odd");
    }
}
