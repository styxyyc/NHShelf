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
        if(current!=null || page!="发现" || selecting || tile.DataContext is not Book book ||
           device!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
        StopHover();
        hovering=tile;
        if(preferences.AnimationsEnabled){
            tile.TranslationTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(145)};
            tile.Translation=new(0,-3,0);
        }
        hoverJob=CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        _=HoverPreview(tile,book,hoverJob.Token);
    }

    Grid hovering;
    CancellationTokenSource hoverJob;
    void StopHover(Grid tile=null,bool reset=false)
    {
        tile??=hovering;
        if(tile==null)return;
        if(tile==hovering){
            hoverJob.Cancel();
            hoverJob.Dispose();
            hoverJob=null;
            hovering=null;
        }else if(!reset || tile.TranslationTransition==null && tile.FindName("HoverPage") is not Image{Source:not null})return;
        if(reset || !preferences.AnimationsEnabled)tile.TranslationTransition=null;
        tile.Translation=default;
        if(tile.FindName("HoverPage") is Image image){
            if(reset || !preferences.AnimationsEnabled)image.OpacityTransition=null;
            image.Opacity=0;
            if(reset)image.Source=null;
        }
    }

    async Task HoverPreview(Grid tile,Book book,CancellationToken token)
    {
        try{
            await Task.Delay(420,token);
            using var scope=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Hover,NativeShelf.Core.Urgency.Prefetch);
            var paths=await online.ApiClient.PreviewPaths(book.Id,false,token);
            token.ThrowIfCancellationRequested();
            var path=paths.Skip(1).FirstOrDefault(p=>!string.IsNullOrEmpty(p));
            if(path==null)return;
            var bytes=await online.Media(path,true,token);
            token.ThrowIfCancellationRequested();
            using var file=new MemoryStream(bytes);
            using var stream=file.AsRandomAccessStream();
            var bitmap=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=288};
            await bitmap.SetSourceAsync(stream);
            if(token.IsCancellationRequested || tile.DataContext!=book || !tile.IsLoaded || selecting ||
               tile.FindName("HoverPage") is not Image image)return;
            image.Source=bitmap;
            image.OpacityTransition=preferences.AnimationsEnabled?new ScalarTransition{Duration=TimeSpan.FromMilliseconds(150)}:null;
            image.Opacity=1;
        }catch(Exception ex) when(ex is OperationCanceledException or IOException or InvalidDataException or
            NativeShelf.Core.UserError or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or ArgumentException){}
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

}
