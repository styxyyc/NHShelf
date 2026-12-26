using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal sealed partial class ReaderView
    {
        readonly Grid viewport;
        Grid? overview;
        ScrollViewer? thumbnails;
        internal Tiles? OverviewTiles { get; private set; }
        internal bool OverviewVisible => overview != null;

        internal void ToggleOverview()
        {
            if (ct.IsCancellationRequested) return;
            Keyboard.ClearFocus();
            if (overview != null)
            {
                viewport.Children.Remove(overview);
                overview = null; thumbnails = null; OverviewTiles = null;
                return;
            }
            var overlay = overview = viewport.Put(new Grid { Background = Paint("#65101219") });
            overlay.MouseLeftButtonUp += (_,e) =>
            {
                if (ReferenceEquals(e.OriginalSource,overlay)) { ToggleOverview(); e.Handled=true; }
            };
            var panel = overlay.Put(new DockPanel
            {
                Background=Paint(Bar), Width=440, HorizontalAlignment=HorizontalAlignment.Right
            });
            var top = panel.Docked(Columns(-1,0,0).Gap(20,13,13,12),Dock.Top);
            top.Put(Label("内页总览",17,White,true));
            top.Put(Label($"第 {Page} 页  /  共 {Total} 页",12,Dim).Gap(right:9),1);
            top.Put(Tool("close","关闭内页总览  Esc",ToggleOverview,White),2);
            var scroll = thumbnails = panel.Put(Scroll(new Grid()).Gap(15,0,6,8));
            scroll.Padding=new(0,0,9,0);
            var tiles = OverviewTiles = new Tiles(scroll,Total,112,9,w=>Math.Round(w*1.36)+25,(i,w)=>
            {
                var frame=new Grid();
                var page=book.Pages[i];
                var active=i==Page-1;
                frame.Put(new Border
                {
                    BorderBrush=active?Paint("#FF7293"):Brushes.Transparent,
                    BorderThickness=new(2), Padding=new(2), CornerRadius=new(8),
                    Child=shell.Photo(page.Thumbnail,true,240,ct,rounding:5,deferMs:85)
                }.Gap(bottom:24));
                var caption=frame.Put(Label(active?$"{i+1}   ·   当前页":(i+1).ToString(),12,
                    active?"#FF89A5":Dim,active));
                caption.VerticalAlignment=VerticalAlignment.Bottom;
                caption.HorizontalAlignment=HorizontalAlignment.Center;
                var go=Control(frame,()=>
                {
                    if (overview!=overlay) return;
                    ToggleOverview();
                    if (Page!=i+1) Jump(i+1);
                },$"阅读第 {i+1} 页");
                go.Padding=new(0);go.VerticalAlignment=VerticalAlignment.Stretch;
                go.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                go.VerticalContentAlignment=VerticalAlignment.Stretch;
                return go;
            });
            scroll.Content=tiles;
            _=scroll.Dispatcher.InvokeAsync(()=>
            {
                if (ct.IsCancellationRequested || overlay!=overview) return;
                scroll.UpdateLayout();
                scroll.ScrollToVerticalOffset(Math.Max(0,tiles.RowTop(Page-1)-(scroll.ViewportHeight-tiles.RowHeight)*.5));
            }, DispatcherPriority.Loaded);
        }

        bool OverviewKey(Key key)
        {
            if (thumbnails == null) return false;
            switch (key)
            {
                case Key.Escape: case Key.Back: ToggleOverview();break;
                case Key.PageUp: case Key.Left: thumbnails.PageUp();break;
                case Key.PageDown: case Key.Space: case Key.Right: thumbnails.PageDown();break;
                case Key.Home: thumbnails.ScrollToTop();break;
                case Key.End: thumbnails.ScrollToBottom();break;
                case Key.Up: thumbnails.ScrollToVerticalOffset(thumbnails.VerticalOffset-130);break;
                case Key.Down: thumbnails.ScrollToVerticalOffset(thumbnails.VerticalOffset+130);break;
                default: return false;
            }
            return true;
        }
    }
}
