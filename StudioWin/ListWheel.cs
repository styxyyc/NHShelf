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
        if(Books.Visibility!=Visibility.Visible || current!=null || !MotionEnabled || e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse ||
           e.KeyModifiers!=VirtualKeyModifiers.None || p.IsHorizontalMouseWheel || p.IsLeftButtonPressed ||
           p.MouseWheelDelta==0 || p.MouseWheelDelta%120!=0 || !WheelLines(GetWheelScrollLines,0,out uint lines,0) || lines==0 || lines==uint.MaxValue){
            listWheel?.Stop();
            return;
        }
        int ticks=-p.MouseWheelDelta/120;
        e.Handled=StepList(Math.Sign(ticks)*40d*lines,Math.Abs(ticks));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    static extern bool WheelLines(uint action,uint param,out uint value,uint flags);
    bool StepList(double distance,int ticks=1){
        if(Math.Abs(distance)>Scroll.ViewportHeight/2){
            listWheel?.Stop();
            return false;
        }
        listWheel??=new(Scroll,ShelfContent);
        return listWheel.Step(distance*ticks);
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
    const double NormalMs=90;
    // Keep several overlapping ticks alive through a fast wheel burst.
    readonly string[] keys=["A","B","C","D","E","F"];
    readonly Impulse[] parts=new Impulse[6];
    int cursor;
    long lastInput;
    struct Impulse{
        public double Start,End,Duration;
        public long Time;
        public double At(long now){
            if(Start==End)return End;
            // Cubic Bézier with linear time and Y controls 1/3 and 1.
            double t=Math.Min(1,Stopwatch.GetElapsedTime(Time,now).TotalMilliseconds/Duration);
            return Start+(End-Start)*t*(1+t*(1-t));
        }
    }
    double target;
    int direction;
    bool landing;
    internal bool Active=>direction!=0;

    internal ListWheel(ScrollViewer view,UIElement host){
        this.view=view;
        this.host=host;
        visual=ElementCompositionPreview.GetElementVisual(host);
        var c=visual.Compositor;
        state=c.CreatePropertySet();
        curve=c.CreateScalarKeyFrameAnimation();
        ease=c.CreateCubicBezierEasingFunction(new(1f/3,1f/3),new(2f/3,1f));
        correction=c.CreateExpressionAnimation("Vector3(0, -scroll.Translation.Y - wheel.A - wheel.B - wheel.C - wheel.D - wheel.E - wheel.F, 0)");
        correction.SetReferenceParameter("scroll",ElementCompositionPreview.GetScrollViewerManipulationPropertySet(view));
        correction.SetReferenceParameter("wheel",state);
    }
    internal bool Step(double distance){
        int sign=Math.Sign(distance);
        double start=direction==sign?target:view.VerticalOffset;
        double next=Math.Clamp(start+distance,0,view.ScrollableHeight);
        if(next==start){
            if(direction!=sign)Stop();
            return Active;
        }
        long now=Stopwatch.GetTimestamp();
        // Shorten the tail for fast repeats without retiming earlier ticks.
        double interval=Stopwatch.GetElapsedTime(lastInput,now).TotalMilliseconds;
        double duration=direction==sign?Math.Clamp(interval*2,54,NormalMs):NormalMs;
        curve.Duration=TimeSpan.FromMilliseconds(duration);
        if(direction==0){
            ElementCompositionPreview.SetIsTranslationEnabled(host,true);
            Array.Clear(parts);
            parts[0]=new(){Start=start,End=start};
            for(int i=0;i<parts.Length;i++)state.InsertScalar(keys[i],(float)parts[i].End);
            cursor=0;
            CompositionTarget.Rendering+=Advance;
            visual.StartAnimation("Translation",correction);
        }
        if(direction!=0 && direction!=sign){
            // Reverse from the live visual values, not the native offset
            // which can already be ahead of the image on screen.
            double delta=(next-target)/parts.Length;
            for(int i=0;i<parts.Length;i++)Animate(keys[i],ref parts[i],now,delta);
        }else{
            Animate(keys[cursor],ref parts[cursor],now,next-start);
            cursor=(cursor+1)%parts.Length;
        }
        landing=false;
        lastInput=now;
        target=next;
        direction=sign;
        return true;
    }
    void Advance(object sender,object args){
        long now=Stopwatch.GetTimestamp();
        // Keep the compositor correction through the final ChangeView commit.
        if(landing){
            Stop();
            return;
        }
        double offset=0;
        foreach(var part in parts)offset+=part.At(now);
        bool done=Math.Abs(offset-target)<.001;
        view.ChangeView(null,done?target:offset,null,true);
        landing=done;
    }
    void Animate(string key,ref Impulse part,long now,double delta){
        part.Start=part.At(now);
        part.Duration=curve.Duration.TotalMilliseconds;
        part.Time=now;
        part.End+=delta;
        curve.InsertKeyFrame(1,(float)part.End,ease);
        state.StartAnimation(key,curve);
    }
    internal void Stop(){
        if(direction==0)return;
        landing=false;
        direction=0;
        CompositionTarget.Rendering-=Advance;
        visual.StopAnimation("Translation");
        ElementCompositionPreview.SetIsTranslationEnabled(host,false);
        foreach(var key in keys)state.StopAnimation(key);
    }
}
