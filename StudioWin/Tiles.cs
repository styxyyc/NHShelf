using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    void BackClick(object sender,RoutedEventArgs args)=>Back();
    void QuickDownload(object sender,RoutedEventArgs args)=>Enqueue([(Book)((Button)sender).DataContext]);
    void EnterCard(object sender,PointerRoutedEventArgs args){ ((Grid)sender).Tag=true; Reveal((Grid)sender,true); }
    void LeaveCard(object sender,PointerRoutedEventArgs args){ var tile=(Grid)sender; tile.Tag=null; Reveal(tile,HasFocus(tile)); }
    void CardFocus(object sender,RoutedEventArgs args)
    {
        var tile=(Grid)sender;
        Reveal(tile,tile.Tag is true || HasFocus(tile));
    }
    static bool HasFocus(Grid tile)
    {
        foreach(Button b in tile.Children)
            if(b.FocusState==FocusState.Keyboard)return true;
        return false;
    }
    void TileLoaded(object sender,RoutedEventArgs args){ ((Grid)sender).Tag=null; Reveal((Grid)sender,false); }
    void Recycled(FrameworkElement sender,DataContextChangedEventArgs args)=>Reveal((Grid)sender,false);
    static void Reveal(Grid tile,bool show)
    {
        if(tile.Children.Count<3 || tile.DataContext is not Book book)return;
        for(int i=1;i<=2;i++){
            var action=(Button)tile.Children[i];
            var visible=show || (i==1 && book.Favorite && tile.Name=="Ranked");
            action.Opacity=visible?1:0;
            action.IsHitTestVisible=visible;
        }
    }

    void FadeCover(object sender,RoutedEventArgs args)
    {
        if(!preferences.AnimationsEnabled)return;
        var visual=ElementCompositionPreview.GetElementVisual((Image)sender);
        var fade=visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0,.55f);
        fade.InsertKeyFrame(1,1);
        fade.Duration=TimeSpan.FromMilliseconds(110);
        visual.StartAnimation("Opacity",fade);
    }
}
