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
    void Recycled(FrameworkElement sender,DataContextChangedEventArgs args){sender.Tag=null; Reveal((Grid)sender,false);}
    bool selecting;
    void BatchState(bool active)
    {
        if(selecting==active && Batch.Visibility==(active?Visibility.Visible:Visibility.Collapsed))return;
        selecting=active;
        Batch.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        if(active)Appear(Batch,.45f,105);
        foreach(var tile in realized.Keys)
            if(tile is Grid g)Reveal(g,g.Tag is true || HasFocus(g));
        if(Hot.ItemsSource is System.Collections.Generic.List<Book> hot)
            foreach(var b in hot)if(Tile(Hot,b) is Grid g)Reveal(g,g.Tag is true || HasFocus(g));
    }
    void Reveal(Grid tile,bool show)
    {
        if(tile.Children.Count<3 || tile.DataContext is not Book book)return;
        for(int i=1;i<=2;i++){
            var action=(Button)tile.Children[i];
            var visible=!selecting && (show || (i==1 && book.Favorite && tile.Name=="Ranked"));
            if(action.Opacity!=(visible?1:0))
                action.OpacityTransition=preferences.AnimationsEnabled && tile.IsLoaded?
                    new ScalarTransition{Duration=TimeSpan.FromMilliseconds(visible?90:65)}:null;
            action.Opacity=visible?1:0;
            action.IsHitTestVisible=action.IsTabStop=visible;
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
