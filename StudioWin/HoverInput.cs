using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Shelf;

public sealed partial class Main
{
    HoverBuffer hoverBuffer;
    HoverBuffer.Clip previewClip;
    HoverSurface previewSurface;
    HoverPlayback playback;
    Grid previewCover,dismissedCover;
    CancellationTokenSource previewJob;
    double enteredAt;
    bool hoverActive;

    void CoverEnter(object sender,PointerRoutedEventArgs args)
    {
        dismissedCover=null;
        CoverMove(sender,args);
    }
    void CoverMove(object sender,PointerRoutedEventArgs args)
    {
        if(scrollMoving || listWheel?.Active==true || !desktopPrefs.Hover || !hoverActive || page!="发现" || current!=null || selecting || ReferenceEquals(sender,dismissedCover) ||
           args.Pointer.PointerDeviceType!=PointerDeviceType.Mouse)return;
        var cover=(Grid)sender;
        var point=args.GetCurrentPoint(cover);
        if(point.Properties.IsLeftButtonPressed || point.Properties.IsRightButtonPressed)return;
        TrackPreview(cover,point.Position.X);
    }
    void TrackPreview(Grid cover,double x)
    {
        if(cover==dismissedCover)return;
        if(cover!=previewCover){
            if(cover.DataContext is not Book book || book.Id<=0 || book.LocalPath!=null || !cover.IsLoaded)return;
            DismissPreview();
            enteredAt=x;
            previewCover=cover;
            hoverBuffer??=new(online);
            previewClip=hoverBuffer.Acquire(book);
            previewJob=CancellationTokenSource.CreateLinkedTokenSource(request.Token);
            previewSurface=new(this,cover);
            playback=new(this,hoverBuffer,previewSurface);
            HoverLayer.LayoutUpdated+=PositionPreview;
            _=playback.Start(previewClip,previewJob.Token);
            return;
        }
        if(!previewSurface.HasPage){enteredAt=x;return;}
        if(cover.ActualWidth<1 || Math.Abs(x-enteredAt)<Math.Max(10,cover.ActualWidth*.08))return;
        enteredAt=x;
        playback.Scrub(x/cover.ActualWidth);
    }
    void PositionPreview(object sender,object args)=>previewSurface?.Position();
    void CoverExit(object sender,RoutedEventArgs args)
    {
        if(ReferenceEquals(sender,dismissedCover))dismissedCover=null;
        if(ReferenceEquals(sender,previewCover))DismissPreview();
    }
    bool DismissPreview(bool suppress=false)
    {
        if(previewCover==null)return false;
        if(suppress)dismissedCover=previewCover;
        previewCover=null;
        HoverLayer.LayoutUpdated-=PositionPreview;
        previewJob.Cancel();
        previewJob.Dispose();
        hoverBuffer.Park(previewClip);
        HoverLayer.Children.Clear();
        previewJob=null;
        playback=null;
        previewSurface=null;
        previewClip=null;
        return true;
    }
    void ResetPreviews()
    {
        StopHover();
        hoverBuffer?.Restrict([]);
        hoverBuffer=null;
        dismissedCover=null;
    }
}
