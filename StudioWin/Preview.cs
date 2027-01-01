using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Shelf;

public sealed partial class Main
{
    const int PreviewCount=8;
    int stripStart=1;
    readonly Dictionary<int,ImageSource> stripCache=[];
    void JumpRead(object sender,RoutedEventArgs e){
        if(double.IsNaN(PageInput.Value) || PageInput.Value%1!=0)return;
        JumpFlyout.Hide();
        Reader((int)PageInput.Value);
    }
    void UpdateStart(){
        NearPage.Visibility=current.LastPage>1 && current.Pages>8 && AllPages.ItemsSource==null && Surface.ActualWidth>=530?Visibility.Visible:Visibility.Collapsed;
        NearPage.Content=stripStart==1?"上次位置":"从首页";
        JumpPage.Visibility=current.Data!=null && current.Pages>8?Visibility.Visible:Visibility.Collapsed;
        PageInput.Maximum=Math.Max(1,current.Pages);
        PageInput.Value=Math.Max(1,current.LastPage);
    }
    void SwitchStart(object sender,RoutedEventArgs e){
        stripStart=stripStart==1?Math.Min(current.LastPage,current.Pages-7):1;
        Pages.Tag=null;RenderPages();PreviewScroll.ChangeView(0,null,null,true);
    }
    void TogglePages(object sender,RoutedEventArgs e)=>ShowAllPages(AllPages.ItemsSource==null);

    void ShowAllPages(bool expand)
    {
        AllPages.ItemsSource=expand?Enumerable.Range(1,current.Pages).ToArray():null;
        AllPages.Visibility=expand?Visibility.Visible:Visibility.Collapsed;
        PreviewScroll.Visibility=expand?Visibility.Collapsed:Visibility.Visible;
        ExpandPages.Content=expand?"收起":"展开全部";
        UpdateStart();
        PreviewHint.Text=expand?$"共 {current.Pages} 页":stripStart>1?$"第 {stripStart} – {stripStart+7} 页":$"前 {Math.Min(PreviewCount,current.Pages)} 页";
    }

    void PreparePreview(ItemsRepeater sender,ItemsRepeaterElementPreparedEventArgs args)
    {
        var tile=(Button)args.Element;
        var image=(Image)((Grid)tile.Content).Children[0];
        var pending=CancellationTokenSource.CreateLinkedTokenSource(request.Token);
        tile.ContextFlyout=null;
        tile.Tag=pending;
        MarkPage(tile,args.Index+1);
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
        if(index>=0)Reader(index+1,(Button)sender);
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
        double width=Math.Floor(Math.Clamp((DetailContent.MaxWidth-52-70)/PreviewCount,88,
            Surface.ActualHeight<760?Math.Clamp(Surface.ActualHeight*.16,98,120):Math.Clamp(Surface.ActualHeight*.205,152,380)));
        if(Pages.Children.Count==0){
            for(int i=1;i<=PreviewCount;i++){
                int n=i;
                var tile=new Button{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch,Padding=new Thickness(1),CornerRadius=new CornerRadius(6)};
                tile.Loaded+=PressReady;
                tile.Click+=(_,_)=>Reader(stripStart+n-1,tile);
                ToolTipService.SetToolTip(tile,$"预览第 {i} 页");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile,$"预览第 {i} 页");
                Pages.Children.Add(tile);
            }
        }
        UpdateStart();
        for(int i=0;i<Pages.Children.Count;i++){
            var tile=(Button)Pages.Children[i];
            tile.Width=width;
            tile.Height=width*1.4;
            tile.Visibility=i<current.Pages?Visibility.Visible:Visibility.Collapsed;
            if(Pages.Tag==current || i>=current.Pages)continue;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tile,$"预览第 {stripStart+i} 页");
            var image=new Image{Stretch=Stretch.UniformToFill};
            var grid=new Grid();
            grid.Children.Add(image);
            grid.Children.Add(new Border{CornerRadius=new(4),Margin=new(5),Padding=new(6,2,6,2),
                HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
                Background=new SolidColorBrush(Windows.UI.Color.FromArgb(195,24,24,30)),
                Child=new TextBlock{Text=(stripStart+i).ToString(),FontSize=12,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White)}});
            tile.Content=grid;
            tile.ContextFlyout=null;
            if(stripCache.TryGetValue(stripStart+i,out var cached)){
                image.Source=cached;ToolTipService.SetToolTip(tile,"点击阅读");
            }else _=Thumbnail(current.Data.Pages[stripStart+i-1],tile,image,request.Token);
        }
        Pages.Tag=current;
        MarkPages();
    }

    void MarkPages(){
        foreach(var tile in Pages.Children.Cast<Button>())MarkPage(tile,Pages.Children.IndexOf(tile)+stripStart);
        if(AllPages.ItemsSource!=null)
            foreach(var tile in
                Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(AllPages)).Select(i=>VisualTreeHelper.GetChild(AllPages,i)).OfType<Button>())
                MarkPage(tile,AllPages.GetElementIndex(tile)+1);
    }
    void MarkPage(Button tile,int pageNumber){
        tile.BorderThickness=new Thickness(2);
        tile.BorderBrush=new SolidColorBrush(pageNumber==current.LastPage?Windows.UI.Color.FromArgb(255,220,39,74):
            pageNumber<=current.Furthest?Windows.UI.Color.FromArgb(95,116,135,155):Microsoft.UI.Colors.Transparent);
    }
    async Task Thumbnail(NativeShelf.Core.PageImage page,Button tile,Image image,CancellationToken token,bool thumbnailOnly=false)
    {
        var content=(Grid)tile.Content;
        var hint=content.Children.OfType<TextBlock>().FirstOrDefault();
        if(hint==null){
            hint=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontSize=12,Opacity=.72};
            content.Children.Add(hint);
        }
        hint.Text="加载中";
        try{
            using var priority=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Hover,NativeShelf.Core.Urgency.Batch);
            bool thumb=NativeShelf.Core.MediaAddress.ValidPath(page.Thumbnail);
            if(current.LocalPath==null && thumbnailOnly && !thumb){hint.Text="暂无预览";ToolTipService.SetToolTip(tile,"无缩略图 · 点击阅读");return;}
            ToolTipService.SetToolTip(tile,"正在加载");
            byte[] bytes;
            if(current.LocalPath is string path){
                using var archive=await Task.Run(()=>new Reading.Archive(path),token);
                bytes=await archive.PreviewAsync(page.Number,token);
            }else bytes=await online.Media(thumb?page.Thumbnail:page.Path,thumb,token);
            using var stream=new MemoryStream(bytes);
            using var random=stream.AsRandomAccessStream();
            var source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=224};
            await source.SetSourceAsync(random);
            if(!token.IsCancellationRequested && ReferenceEquals(content,tile.Content)){
                hint.Text="";
                if(!thumbnailOnly && stripCache.Count<16)stripCache[page.Number]=source;
                image.Source=source;
                ToolTipService.SetToolTip(tile,"点击阅读");
                tile.ContextFlyout=null;
            }
        }catch(Exception ex) when(ex is OperationCanceledException or InvalidDataException or IOException or NativeShelf.Core.UserError or System.Runtime.InteropServices.COMException){
            if(token.IsCancellationRequested || !ReferenceEquals(content,tile.Content))return;
            hint.Text="加载失败";
            ToolTipService.SetToolTip(tile,"加载失败 · 右键重试");
            var menu=new MenuFlyout();
            menu.Items.Add(MenuCommand("重新加载缩略图",()=>{if(!token.IsCancellationRequested)_=Thumbnail(page,tile,image,token,thumbnailOnly);}));
            tile.ContextFlyout=menu;
        }
    }
}
