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
    readonly HashSet<Book> crossed=[];
    void WireSweep(){
        Scroll.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,e)=>{
            sweepStart=null;
            crossed.Clear();
            if(!selecting || current!=null || Down(VirtualKey.Shift) ||
               e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse ||
               !e.GetCurrentPoint(Scroll).Properties.IsLeftButtonPressed)return;
            for(var p=e.OriginalSource as DependencyObject;p!=null && p!=Scroll;p=VisualTreeHelper.GetParent(p)){
                if(p is Button {Tag:"Cover",DataContext:Book b}){
                    sweepStart=b;
                    sweepValue=!selection.Contains(b);
                    break;
                }
            }
        }),true);
        Scroll.AddHandler(UIElement.PointerMovedEvent,new PointerEventHandler((_,e)=>{
            if(sweepStart==null || !selecting || e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
            if(!e.GetCurrentPoint(Scroll).Properties.IsLeftButtonPressed){sweepStart=null;return;}
            foreach(var point in e.GetIntermediatePoints(null).Reverse()){
                var button=VisualTreeHelper.FindElementsInHostCoordinates(point.Position,Scroll)
                    .OfType<Button>().FirstOrDefault(b=>b.Tag as string=="Cover");
                if(button?.DataContext is Book next)Sweep(next);
            }
        }),true);
        void Stop(object sender,PointerRoutedEventArgs e){
            sweepStart=null;
            DispatcherQueue.TryEnqueue(()=>swept=false);
        }
        Scroll.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler(Stop),true);
        Scroll.AddHandler(UIElement.PointerCaptureLostEvent,new PointerEventHandler(Stop),true);
        Scroll.AddHandler(UIElement.PointerCanceledEvent,new PointerEventHandler(Stop),true);
    }
    void Sweep(Book next){
        if(sweepStart==null || next==sweepStart || !crossed.Add(next))return;
        if(!swept){swept=true;Mark(sweepStart,sweepValue);}
        Mark(next,sweepValue);
        anchor=next;
        UpdateSelection();
    }
}
