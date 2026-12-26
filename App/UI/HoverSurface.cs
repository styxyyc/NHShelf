using System.Windows.Automation;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

// Render in one non-interactive window overlay, in WPF units. It cannot
// activate another window, cover the pointer or intercept a click / wheel.
internal sealed class HoverSurface(Shell window,int id,Grid cover,Button hit)
{
    internal int Id=>id;
    internal Action Dismiss=()=>{};
    Canvas? layer;
    Border? card;
    Grid? strip;
    TextBlock? caption,tip;
    readonly List<(Image Image,TextBlock Badge)> slots=[];
    readonly int[] pages=new int[3];
    internal int[] Pages=>pages.Where(n=>n>0).ToArray();
    internal void Enable()=>ToolTipService.SetIsEnabled(hit,false);
    void Open()
    {
        if(layer!=null)return;
        layer=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
        Panel.SetZIndex(layer,12);
        AutomationProperties.SetName(layer,"悬停内页浮层");
        window.Layout.Put(layer,row:1);
        layer.LayoutUpdated+=Position;
    }
    void Mount(UIElement content)
    {
        Open();
        layer!.Children.Clear();
        var shadow=new DropShadowEffect{Color=Color.FromRgb(15,20,36),BlurRadius=18,ShadowDepth=3,Opacity=.26};
        var underlay=layer.Put(new Border{Background=Paint(Surface),CornerRadius=new(13),Effect=shadow});
        card=layer.Put(Box(content,Surface,13,10,Line));
        underlay.SetBinding(FrameworkElement.WidthProperty,new System.Windows.Data.Binding("Width"){Source=card});
        underlay.SetBinding(FrameworkElement.HeightProperty,new System.Windows.Data.Binding("Height"){Source=card});
        Position(null,EventArgs.Empty);
    }
    internal void Hint(string message)
    {
        slots.Clear();Array.Clear(pages);strip=null;
        var line=Row();
        line.Put(Icon("book",Primary,16).Gap(right:8));
        line.Put(Label(message,12));
        Mount(line);
    }
    internal void Prepare(int count,int total,bool manual,bool rotate)
    {
        if(strip==null||slots.Count!=count)
        {
            slots.Clear();Array.Clear(pages);
            var body=new DockPanel();
            var header=body.Docked(Columns(0,-1,0).Gap(bottom:8),Dock.Top);
            var name=header.Put(Row());
            name.Put(Icon("book",Primary,16).Gap(1,0,6));
            name.Put(Label("内页预览",13,Ink,true));
            tip=header.Put(Label("",11,Muted).Gap(10,0,6),1);
            caption=header.Put(Label("",12,Muted,true).Gap(right:1),2);
            strip=body.Put(Columns(Enumerable.Repeat(-1d,count).ToArray()));
            for(int i=0;i<count;i++)
            {
                var slot=new Grid{ClipToBounds=true};
                strip.Put(Box(slot,Pale,6).Gap(i==0?0:3,0,i==count-1?0:3),i);
                var image=slot.Put(new Image{Stretch=Stretch.Uniform});
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                var badge=Label("加载中",11,White,true);
                var pill=slot.Put(Box(badge,"#C9232733",5).Gap(0,0,5,5));
                pill.HorizontalAlignment=HorizontalAlignment.Right;
                pill.VerticalAlignment=VerticalAlignment.Bottom;
                pill.Padding=new(6,1,6,1);
                slots.Add((image,badge));
            }
            Mount(body);
        }
        caption!.Text=$"共 {total} 页";
        tip!.Text=rotate?"自动轮换 · 横移选页":manual?"已定位 · Esc 收起":total<=3?"Esc 收起":"横移选页 · Esc 收起";
    }
    internal void Show(int slot,BitmapSource image,int page)
    {
        var (view,label)=slots[slot];
        if(view.Source==image&&pages[slot]==page)return;
        bool animate=view.Source!=null&&SystemParameters.ClientAreaAnimation;
        view.Source=image;pages[slot]=page;label.Text=page.ToString();
        if(animate)view.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.42,1,TimeSpan.FromMilliseconds(155)){FillBehavior=FillBehavior.Stop});
    }
    internal void Unavailable(int slot,bool manual)
    {
        var (view,label)=slots[slot];
        if(manual){view.Source=null;pages[slot]=0;}
        if(view.Source==null)label.Text="暂无预览";
    }
    internal static Rect Fit(Rect anchor,Size available,int count)
    {
        const double margin=12,gutter=10;
        double left=anchor.Left-margin-gutter,right=available.Width-anchor.Right-margin-gutter;
        double above=anchor.Top-margin-gutter,below=available.Height-anchor.Bottom-margin-gutter;
        double desired=count==0?202:Math.Max(206,22+166*count);
        double room=Math.Max(left,right),vertical=Math.Max(above,below);
        bool side=room>=desired||vertical<224||room>=desired*.77;
        double width=Math.Floor(Math.Max(1,Math.Min(desired,side?room:available.Width-margin*2)));
        double height=count==0?46:Math.Floor(Math.Max(1,Math.Min(
            51+Math.Min(226,(width-22)/count*1.38),side?available.Height-margin*2:vertical)));
        double x=side?(right>=left?anchor.Right+gutter:anchor.Left-gutter-width):anchor.Left+(anchor.Width-width)/2;
        double y=side?anchor.Top+(anchor.Height-height)/2:(below>=above?anchor.Bottom+gutter:anchor.Top-gutter-height);
        x=Math.Clamp(Math.Round(x),margin,Math.Max(margin,available.Width-width-margin));
        y=Math.Clamp(Math.Round(y),margin,Math.Max(margin,available.Height-height-margin));
        return new(x,y,width,height);
    }
    void Position(object? sender,EventArgs args)
    {
        if(layer==null||card==null||!cover.IsLoaded||window.Layout.ActualWidth<100||window.Layout.ActualHeight<100)return;
        if(!window.Layout.IsAncestorOf(cover))return;
        // The Canvas has not been arranged yet on a memory hit. Calculate in
        // the already arranged window to avoid a frame at the upper left.
        var origin=cover.TranslatePoint(new(),window.Layout);
        origin.Y-=window.TitleRow.ActualHeight;
        var size=new Size(window.Layout.ActualWidth,window.Layout.ActualHeight-window.TitleRow.ActualHeight);
        var rect=Fit(new Rect(origin,cover.RenderSize),size,slots.Count);
        if(card.Width==rect.Width&&card.Height==rect.Height&&Canvas.GetLeft(card)==rect.Left&&Canvas.GetTop(card)==rect.Top)return;
        card.Width=rect.Width;card.Height=rect.Height;
        foreach(UIElement e in layer.Children){Canvas.SetLeft(e,rect.Left);Canvas.SetTop(e,rect.Top);}
        if(tip!=null)tip.Visible(rect.Width>=295&&slots.Count==3);
    }
    internal void Reset()
    {
        if(layer!=null)
        {
            layer.LayoutUpdated-=Position;
            foreach(var (view,_) in slots)view.Source=null;
            slots.Clear();Array.Clear(pages);
            window.Layout.Children.Remove(layer);
            layer=null;strip=null;card=null;caption=null;tip=null;
        }
        ToolTipService.SetIsEnabled(hit,true);
    }
}
