using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Windows.System;

namespace Shelf;

public sealed partial class Main
{
    const int SampleCount=8;
    static readonly string[] Lines=[
        "那天，风从海上来。","车站里只剩一盏灯。","我在等一班夜车。","它会经过那座山吗？",
        "远处传来汽笛声。","窗外的灯火向后退。","天边开始泛白。","我们到了。"
    ];

    // Original, generated sample panels. The offline catalog only supplies covers.
    static Viewbox Sample(Book book,int page)
    {
        var rng=new Random(book.Id*101+page);
        var ink=new SolidColorBrush(Color.FromArgb(255,27,34,54));
        var paper=new SolidColorBrush(Color.FromArgb(255,255,251,243));
        var sky=new SolidColorBrush(((page+book.Id)%4) switch {
            0=>Color.FromArgb(255,247,172,137),1=>Color.FromArgb(255,141,191,203),
            2=>Color.FromArgb(255,170,164,203),_=>Color.FromArgb(255,235,208,157)});
        var canvas=new Canvas{Width=300,Height=420,Background=paper};
        void Put(FrameworkElement item,double x,double y){
            Canvas.SetLeft(item,x); Canvas.SetTop(item,y); canvas.Children.Add(item);
        }
        void Rect(double x,double y,double w,double h,Brush fill)=>
            Put(new Rectangle{Width=w,Height=h,Fill=fill},x,y);
        void Panel(int left,int top,int width,int height,int kind)
        {
            Rect(left-2,top-2,width+4,height+4,ink);
            Rect(left,top,width,height,kind==0?ink:sky);
            int d=Math.Min(width,height)/3;
            Put(new Ellipse{Width=d,Height=d,Fill=paper},left+rng.Next(6,width-d-5),top+height/9);
            for(int i=0;i<16;i++)Rect(left+rng.Next(width-3),top+rng.Next(height/2),2,2,paper);
            int bottom=top+height;
            if(kind==1){
                var peaks=new Polygon{Fill=ink};
                peaks.Points.Add(new(left,bottom));
                for(int x=0;x<=width;x+=4)peaks.Points.Add(new(left+x,top+height*(.62+.12*Math.Sin(x*.047+page)+.06*Math.Sin(x*.1))));
                peaks.Points.Add(new(left+width,bottom));
                Put(peaks,0,0);
            }else{
                for(int x=0;x<width;x+=16){
                    int h=rng.Next(height/6,height*3/5);
                    Rect(left+x,bottom-h,Math.Min(width-x,16),h,kind==0?sky:ink);
                    for(int y=bottom-h+6;y<bottom-4;y+=9)
                        if(rng.Next(3)>0 && x+9<width)Rect(left+x+5,y,4,3,paper);
                }
            }
        }
        int split=page%2==0?132:208;
        Panel(12,12,276,split,page%3);
        Panel(12,split+26,116,349-split,(page+1)%3);
        Panel(142,split+26,146,349-split,(page+2)%3);
        Rect(23,24,153,30,paper);
        Put(new TextBlock{Text=Lines[page-1],Foreground=ink,FontSize=14},30,29);
        Put(new TextBlock{Text=book.Title,Foreground=ink,FontSize=13,MaxWidth=220,TextTrimming=TextTrimming.CharacterEllipsis},12,387);
        Put(new TextBlock{Text=page.ToString("00"),Foreground=ink,FontSize=13},265,387);
        return new Viewbox{Child=canvas};
    }

    void RenderPages()
    {
        PreviewHint.Text=Demo?"合成样页":$"前 {Math.Min(SampleCount,current.Pages)} 页";
        double width=Math.Clamp((Scroll.ActualWidth-52-70)/SampleCount,98,152);
        if(Pages.Children.Count==0){
            for(int i=1;i<=SampleCount;i++){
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
            if(Demo)tile.Content=Sample(current,i+1);
            else {
                var image=new Image{Stretch=Stretch.UniformToFill};
                tile.Content=image;
                _=Thumbnail(current.Data.Pages[i].Thumbnail,image,request.Token);
            }
        }
        Pages.Tag=current;
    }

    async Task Thumbnail(string path,Image image,CancellationToken token)
    {
        try{
            using var priority=NativeShelf.Core.NetworkScope.Enter(NativeShelf.Core.Feature.Hover,NativeShelf.Core.Urgency.Batch);
            var bytes=await online.Media(path,true,token);
            using var stream=new MemoryStream(bytes);
            using var random=stream.AsRandomAccessStream();
            var source=new Microsoft.UI.Xaml.Media.Imaging.BitmapImage{DecodePixelWidth=224};
            await source.SetSourceAsync(random);
            if(!token.IsCancellationRequested)image.Source=source;
        }catch(Exception ex) when(ex is OperationCanceledException or InvalidDataException or IOException or NativeShelf.Core.UserError or System.Runtime.InteropServices.COMException){}
    }
}
