using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
namespace Shelf;

public sealed partial class Main
{
    Book sweepStart;
    bool swept,sweepValue;
    readonly Dictionary<int,bool> crossed=[];
    readonly DispatcherTimer edgeScroll=new(){Interval=TimeSpan.FromMilliseconds(32)};
    Windows.Foundation.Point sweepPoint;
    List<Book> sweepList;
    void SweepAt(Windows.Foundation.Point point){
        var button=VisualTreeHelper.FindElementsInHostCoordinates(point,Scroll)
            .OfType<Button>().FirstOrDefault(b=>b.Tag as string=="Cover");
        if(button?.DataContext is Book next)Sweep(next);
    }
    void WireSweep(){
        edgeScroll.Tick+=(_,_)=>{
            if(sweepStart==null || !selecting || current!=null){edgeScroll.Stop();return;}
            double y=Scroll.TransformToVisual(null).TransformPoint(default).Y;
            double local=sweepPoint.Y-y;
            double step=local<35?-24:local>Scroll.ActualHeight-35?24:0;
            if(step==0){edgeScroll.Stop();return;}
            Scroll.ChangeView(null,Scroll.VerticalOffset+step,null,true);
            SweepAt(new(sweepPoint.X,y+Math.Clamp(local,16,Math.Max(16,Scroll.ActualHeight-16))));
        };
        Scroll.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            sweepStart=null;
            crossed.Clear();
            if(!selecting || current!=null || Down(VirtualKey.Shift) ||
               e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse ||
               !e.GetCurrentPoint(Scroll).Properties.IsLeftButtonPressed)return;
            for(var p=e.OriginalSource as DependencyObject;p!=null && p!=Scroll;p=VisualTreeHelper.GetParent(p)){
                if(p is Button {Tag:"Cover",DataContext:Book b}){
                    sweepStart=b;
                    sweepList=(((Button)p).Parent as Grid)?.Name=="Ranked"?Hot.ItemsSource as List<Book>:results;
                    sweepValue=!selection.Contains(b);
                    break;
                }
            }
        }),true);
        Scroll.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,e)=>{
            if(sweepStart==null || !selecting || e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
            if(!e.GetCurrentPoint(Scroll).Properties.IsLeftButtonPressed){sweepStart=null;return;}
            sweepPoint=e.GetCurrentPoint(null).Position;
            SweepAt(sweepPoint);
            double y=e.GetCurrentPoint(Scroll).Position.Y;
            if(y<35 || y>Scroll.ActualHeight-35)edgeScroll.Start();else edgeScroll.Stop();
        }),true);
        void Stop(object sender,PointerRoutedEventArgs e){
            sweepStart=null;
            edgeScroll.Stop();sweepList=null;crossed.Clear();
            DispatcherQueue.TryEnqueue(()=>swept=false);
        }
        Scroll.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler(Stop),true);
        Scroll.AddHandler(UIElement.PointerCaptureLostEvent,new PointerEventHandler(Stop),true);
        Scroll.AddHandler(UIElement.PointerCanceledEvent,new PointerEventHandler(Stop),true);
    }
    void Sweep(Book next){
        if(sweepStart==null || (!swept && next==sweepStart) || swept && anchor==next)return;
        var list=sweepList??results;
        int from=list.IndexOf(sweepStart),to=list.IndexOf(next);
        if(from<0 || to<0)return;
        swept=true;
        int first=Math.Min(from,to),last=Math.Max(from,to);
        foreach(var i in crossed.Keys.ToArray()){
            if(i>=first && i<=last)continue;
            Mark(list[i],crossed[i]);crossed.Remove(i);
        }
        for(int i=first;i<=last;i++){
            var b=list[i];
            if(crossed.TryAdd(i,selection.Contains(b)))Mark(b,sweepValue);
        }
        anchor=next;
        UpdateSelection();
    }
}
