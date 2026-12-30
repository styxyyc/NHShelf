using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace Shelf;

public sealed partial class Main
{
    sealed class HoverSurface(Main window,Grid cover)
    {
        readonly List<(Image Image,TextBlock Badge)> slots=[];
        readonly int[] pages=new int[3];
        internal bool HasPage=>pages[0]!=0 || pages[1]!=0 || pages[2]!=0;
        internal int[] Pages=>pages.Where(n=>n>0).ToArray();
        internal Border Card {get;private set;}
        TextBlock tip,caption;
        Brush ColorBrush(string name)=>(Brush)Application.Current.Resources[name];
        void Mount(UIElement content)
        {
            var layer=window.HoverLayer;
            layer.Children.Clear();
            Card=new Border{
                Background=ColorBrush("SolidBackgroundFillColorBaseBrush"),
                BorderBrush=ColorBrush("CardStrokeColorDefaultBrush"),BorderThickness=new(1),
                CornerRadius=new(13),Padding=new(10),Child=content,
                Shadow=new ThemeShadow(),Translation=new(0,0,24)
            };
            layer.Children.Add(Card);
            Position();
        }
        internal void Hint(string message)
        {
            slots.Clear();
            Array.Clear(pages);
            Mount(new TextBlock{Text="📖  "+message,FontSize=12,VerticalAlignment=VerticalAlignment.Center});
        }
        internal void Prepare(int count,int total,bool manual,bool rotate)
        {
            if(slots.Count!=count){
                slots.Clear();
                Array.Clear(pages);
                var body=new Grid{RowSpacing=8};
                body.RowDefinitions.Add(new(){Height=GridLength.Auto});
                body.RowDefinitions.Add(new());
                var header=new Grid{ColumnSpacing=8};
                header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                header.ColumnDefinitions.Add(new());
                header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                var title=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
                title.Children.Add(new FontIcon{Glyph="\uE736",FontSize=16,Foreground=ColorBrush("Ruby")});
                title.Children.Add(new TextBlock{Text="内页预览",FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                header.Children.Add(title);
                tip=new TextBlock{FontSize=11,Opacity=.7,VerticalAlignment=VerticalAlignment.Center};
                caption=new TextBlock{FontSize=12,Opacity=.8,VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(tip,1);
                Grid.SetColumn(caption,2);
                header.Children.Add(tip);
                header.Children.Add(caption);
                body.Children.Add(header);
                var strip=new Grid{ColumnSpacing=6};
                Grid.SetRow(strip,1);
                body.Children.Add(strip);
                for(int i=0;i<count;i++){
                    strip.ColumnDefinitions.Add(new());
                    var cell=new Grid{CornerRadius=new(6),Background=ColorBrush("LayerFillColorDefaultBrush")};
                    Grid.SetColumn(cell,i);
                    strip.Children.Add(cell);
                    var image=new Image{Stretch=Stretch.Uniform};
                    cell.Children.Add(image);
                    var badge=new TextBlock{Text="加载中",FontSize=11,Foreground=new SolidColorBrush(Microsoft.UI.Colors.White)};
                    cell.Children.Add(new Border{CornerRadius=new(5),Padding=new(6,1,6,1),Margin=new(5),
                        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
                        Background=new SolidColorBrush(Windows.UI.Color.FromArgb(201,35,39,51)),Child=badge});
                    slots.Add((image,badge));
                }
                Mount(body);
            }
            caption.Text=$"共 {total} 页";
            tip.Text=rotate?"自动轮换 · 横移选页":manual?"已定位 · Esc 收起":total<=3?"Esc 收起":"横移选页 · Esc 收起";
        }
        internal void Show(int slot,BitmapSource image,int page)
        {
            var (view,label)=slots[slot];
            if(view.Source==image && pages[slot]==page)return;
            if(view.Source!=null)window.Appear(view,.42f,155);
            view.Source=image;pages[slot]=page;label.Text=page.ToString();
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
        internal void Position()
        {
            if(Card==null || !cover.IsLoaded)return;
            var layer=window.HoverLayer;
            var origin=cover.TransformToVisual(layer).TransformPoint(default);
            var rect=Fit(new Rect(origin,new Size(cover.ActualWidth,cover.ActualHeight)),
                new Size(layer.ActualWidth,layer.ActualHeight),slots.Count);
            if(Card.Width==rect.Width && Card.Height==rect.Height &&
               Canvas.GetLeft(Card)==rect.Left && Canvas.GetTop(Card)==rect.Top)return;
            Card.Width=rect.Width;Card.Height=rect.Height;
            Canvas.SetLeft(Card,rect.Left);Canvas.SetTop(Card,rect.Top);
            if(tip!=null)tip.Visibility=rect.Width>=295 && slots.Count==3?Visibility.Visible:Visibility.Collapsed;
        }
    }
}
