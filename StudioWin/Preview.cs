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
        foreach(Button tile in Pages.Children){
            tile.Width=width;
            tile.Height=width*1.4;
            if(Pages.Tag!=current){
                tile.Opacity=0;
                tile.IsHitTestVisible=tile.IsTabStop=false;
            }
        }
        Pages.Tag=current;
    }

    void FillPages(Book book,int version,int index=0)
    {
        if(index>=Pages.Children.Count)return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            if(version!=navigation || current!=book)return;
            var tile=(Button)Pages.Children[index];
            if(tile.Opacity==0){
                tile.Content=Sample(book,index+1);
                tile.Opacity=1;
                tile.IsHitTestVisible=tile.IsTabStop=true;
                Appear(tile,.35f,100);
            }
            FillPages(book,version,index+1);
        });
    }

    async void Reader(int page,bool reading)
    {
        if(dialogOpen)return;
        var book=current;
        var viewer=new ContentDialog{XamlRoot=Root.XamlRoot,RequestedTheme=Root.RequestedTheme,
            CloseButtonText="关闭",PrimaryButtonText=reading?"":"从此页开始阅读"};
        var panel=new StackPanel{Spacing=10};
        var image=new ContentControl{Height=Math.Clamp(Root.ActualHeight-245,160,560),HorizontalAlignment=HorizontalAlignment.Center};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=18,HorizontalAlignment=HorizontalAlignment.Center};
        var previous=new Button{Content="上一页"};
        var next=new Button{Content="下一页"};
        var label=new TextBlock{VerticalAlignment=VerticalAlignment.Center};
        buttons.Children.Add(previous); buttons.Children.Add(label); buttons.Children.Add(next);
        panel.Children.Add(image); panel.Children.Add(buttons); viewer.Content=panel;
        void Display(int n){
            page=Math.Clamp(n,1,SampleCount);
            viewer.Title=book.Title+" · 合成样页";
            image.Content=Sample(book,page);
            Appear(image,.8f,85);
            label.Text=$"{page} / {SampleCount}";
            previous.IsEnabled=page>1; next.IsEnabled=page<SampleCount;
            if(!reading)return;
            history.Remove(book); history.Insert(0,book);
            book.LastPage=page;
            book.Update(nameof(Book.Progress)); book.Update(nameof(Book.Reading));
            Details();
        }
        previous.Click+=(_,_)=>Display(page-1);
        next.Click+=(_,_)=>Display(page+1);
        viewer.PrimaryButtonClick+=(_,args)=>{args.Cancel=true;reading=true;viewer.PrimaryButtonText="";Display(page);};
        viewer.KeyDown+=(_,args)=>{
            if(args.Key is VirtualKey.Left or VirtualKey.Right){
                Display(page+(args.Key==VirtualKey.Left?-1:1));args.Handled=true;
            }
        };
        Display(page);
        await Present(viewer);
    }
}
