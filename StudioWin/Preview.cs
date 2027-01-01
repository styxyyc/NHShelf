using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    const int PreviewCount=8;
    void TogglePages(object sender,RoutedEventArgs e)=>ShowAllPages(AllPages.ItemsSource==null);

    void ShowAllPages(bool expand)
    {
        AllPages.ItemsSource=expand?Enumerable.Range(1,current.Pages).ToArray():null;
        AllPages.Visibility=expand?Visibility.Visible:Visibility.Collapsed;
        PreviewScroll.Visibility=expand?Visibility.Collapsed:Visibility.Visible;
        ExpandPages.Content=expand?"收起":"展开全部";
        PreviewHint.Text=expand?$"共 {current.Pages} 页":$"前 {Math.Min(PreviewCount,current.Pages)} 页";
    }

    void PreparePreview(ItemsRepeater sender,ItemsRepeaterElementPreparedEventArgs args)
    {
        var tile=(Button)args.Element;
        var image=(Image)((Grid)tile.Content).Children[0];
        var pending=CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        tile.Tag=pending;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile,$"打开第 {args.Index+1} 页");
        _=Thumbnail(current.Data.Pages[args.Index],tile,image,pending.Token,true);
    }

    void ClearPreview(ItemsRepeater sender,ItemsRepeaterElementClearingEventArgs args)
    {
        var tile=(Button)args.Element;
        if(tile.Tag is CancellationTokenSource pending){pending.Cancel();pending.Dispose();tile.Tag=null;}
        ((Image)((Grid)tile.Content).Children[0]).Source=null;
    }

    void OpenPreview(object sender,RoutedEventArgs e)
    {
        var index=AllPages.GetElementIndex((Button)sender);
        if(index>=0)Reader(index+1,false);
    }

    void RenderPages()
    {
        if(current?.Data==null){
            Pages.Tag=null;
            AllPages.ItemsSource=null;
            AllPages.Visibility=PreviewScroll.Visibility=ExpandPages.Visibility=Visibility.Collapsed;
            PreviewHint.Text="正在获取内页";
            return;
        }
        if(Pages.Tag!=current)ShowAllPages(false);
        ExpandPages.Visibility=current.Pages>PreviewCount?Visibility.Visible:Visibility.Collapsed;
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

    async Task Thumbnail(NativeShelf.Core.PageImage page,Button tile,Image image,CancellationToken token,bool thumbnailOnly=false)
    {
        try{
            using var priority=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Hover,NativeShelf.Core.Urgency.Batch);
            bool thumb=NativeShelf.Core.MediaAddress.ValidPath(page.Thumbnail);
            if(thumbnailOnly && !thumb)return;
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
