using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    void BackClick(object sender,RoutedEventArgs args)=>Back();
    void QuickDownload(object sender,RoutedEventArgs args)=>Enqueue([(Book)((Button)sender).DataContext]);
    void EnterCard(object sender,PointerRoutedEventArgs args)=>
        EnterCardForDevice((Grid)sender,args.Pointer.PointerDeviceType);
    void EnterCardForDevice(Grid tile,Microsoft.UI.Input.PointerDeviceType device){
        tile.Tag=true;
        Reveal(tile,true);
        if(current!=null || page!="发现" || selecting || tile.DataContext is not Book ||
           device!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
        if(hovering!=null && hovering!=tile)StopHover(hovering);
        hovering=tile;
        if(MotionEnabled){
            tile.TranslationTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(145)};
            tile.Translation=new(0,-3,0);
        }
    }

    Grid hovering;
    void StopHover(Grid tile=null,bool reset=false)
    {
        if(previewCover!=null && (tile==null || Inside(previewCover,tile)))
            DismissPreview();
        tile??=hovering;
        if(tile==null)return;
        if(tile==hovering)hovering=null;
        else if(!reset || tile.TranslationTransition==null)return;
        if(reset || !MotionEnabled)tile.TranslationTransition=null;
        tile.Translation=default;
    }
    void LeaveCard(object sender,PointerRoutedEventArgs args){ var tile=(Grid)sender; StopHover(tile); tile.Tag=null; Reveal(tile,HasFocus(tile)); }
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
    void Recycled(FrameworkElement sender,DataContextChangedEventArgs args){StopHover((Grid)sender,true);sender.Tag=null; Reveal((Grid)sender,false);}
    void PositionNotice(object sender=null,SizeChangedEventArgs args=null)=>
        Toast.Margin=selecting?new Thickness(24,24,24,Batch.ActualHeight+32):new Thickness(24);
    bool selecting;
    void BatchState(bool active)
    {
        if(selecting==active && Batch.Visibility==(active?Visibility.Visible:Visibility.Collapsed))return;
        if(active)StopHover();
        selecting=active;
        PositionNotice();
        ChooseBooks.Content=active?"退出选择":"选择";
        Batch.Visibility=active?Visibility.Visible:Visibility.Collapsed;
        if(active)Appear(Batch,.45f,105);
        foreach(var tile in realized.Keys)
            if(tile is Grid g)Reveal(g,g.Tag is true || HasFocus(g));
        if(Hot.ItemsSource is System.Collections.Generic.List<Book> hot)
            foreach(var b in hot)if(Tile(Hot,b) is Grid g)Reveal(g,g.Tag is true || HasFocus(g));
    }
    Button quickHeart,quickDownload;
    Button CardAction(string key)=>(Button)((DataTemplate)Root.Resources[key]).LoadContent();
    void ReleaseActions(Grid tile){
        if(quickHeart?.Parent!=tile)return;
        tile.Children.Remove(quickDownload);
        tile.Children.Remove(quickHeart);
    }
    void Reveal(Grid tile,bool show)
    {
        if(tile.DataContext is not Book book)return;
        // Ranked highlights keep their persistent favorite. Ordinary cards
        // share one pair, parented inside the active tile for focus and input.
        if(tile.Children.Count<3){
            if(!show || selecting || book.WebActions!=Visibility.Visible)return;
            if(tile.Name=="Ranked"){
                tile.Children.Insert(1,CardAction("CardFavorite"));
                tile.Children.Insert(2,CardAction("CardDownload"));
            }else{
                quickHeart??=CardAction("CardFavorite");
                quickDownload??=CardAction("CardDownload");
                if(quickHeart.Parent is Grid previous){
                    if(quickHeart.FocusState==FocusState.Keyboard || quickDownload.FocusState==FocusState.Keyboard ||
                       quickHeart.IsPressed || quickDownload.IsPressed)return;
                    ReleaseActions(previous);
                }
                tile.Children.Insert(1,quickHeart);
                tile.Children.Insert(2,quickDownload);
            }
        }
        for(int i=1;i<=2;i++){
            var action=(Button)tile.Children[i];
            var visible=!selecting && (show || (i==1 && book.Favorite && tile.Name=="Ranked"));
            if(action.IsHitTestVisible==visible && action.IsTabStop==visible && action.Opacity==(visible?1:0))continue;
            action.OpacityTransition=MotionEnabled && tile.IsLoaded?
                    new ScalarTransition{Duration=TimeSpan.FromMilliseconds(visible?90:65)}:null;
            action.Opacity=visible?1:0;
            action.IsHitTestVisible=action.IsTabStop=visible;
        }
    }

}
