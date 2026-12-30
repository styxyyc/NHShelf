using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    const int PreviewCount=8;
    void RenderPages()
    {
        PreviewHint.Text=$"前 {Math.Min(PreviewCount,current.Pages)} 页";
        double width=Math.Clamp((Scroll.ActualWidth-52-70)/PreviewCount,98,152);
        if(Pages.Children.Count==0){
            for(int i=1;i<=PreviewCount;i++){
                int n=i;
                var tile=new Button{Padding=new Thickness(1),CornerRadius=new CornerRadius(6)};
                tile.Loaded+=PressReady;
                tile.Click+=(_,_)=>Reader(n,false);
                ToolTipService.SetToolTip(tile,$"预览第 {i} 页");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile,$"预览第 {i} 页");
                Pages.Children.Add(tile);
            }
        }
        for(int i=0;i<Pages.Children.Count;i++){
            var tile=(Button)Pages.Children[i];
            tile.Width=width;
            tile.Height=width*1.4;
            tile.Visibility=i<current.Pages?Visibility.Visible:Visibility.Collapsed;
            if(Pages.Tag==current || i>=current.Pages)continue;
            var image=new Image{Stretch=Stretch.UniformToFill};
            tile.Content=image;
            _=Thumbnail(current.Data.Pages[i],tile,image,request.Token);
        }
        Pages.Tag=current;
    }

    async Task Thumbnail(NativeShelf.Core.PageImage page,Button tile,Image image,CancellationToken token)
    {
        try{
            using var priority=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Hover,NativeShelf.Core.Urgency.Batch);
            bool thumb=NativeShelf.Core.MediaAddress.ValidPath(page.Thumbnail);
            var bytes=await online.Media(thumb?page.Thumbnail:page.Path,thumb,token);
            using var stream=new MemoryStream(bytes);
            using var random=stream.AsRandomAccessStream();
            var source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=224};
            await source.SetSourceAsync(random);
            if(!token.IsCancellationRequested)image.Source=source;
        }catch(Exception ex) when(ex is OperationCanceledException or InvalidDataException or IOException or NativeShelf.Core.UserError or System.Runtime.InteropServices.COMException){
            if(!token.IsCancellationRequested && ReferenceEquals(tile.Content,image))tile.Content="打开原页";
        }
    }
}
