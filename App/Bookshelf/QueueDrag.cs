using System.Windows.Threading;
using NativeShelf.UI;
using static NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // Resolve the drop against live identifiers. The source or target may
    // have completed, or become the active download, while the mouse was held.
    internal bool MoveWaiting(int source, int target, bool after)
    {
        if (source == target || source == active || target == active) return false;
        int from = db.Queue.IndexOf(source), to = db.Queue.IndexOf(target);
        if (from < 0 || to < 0) return false;
        to += (after ? 1 : 0) - (from < to ? 1 : 0);
        if (from == to) return false;
        db.MoveInQueue(source, to);
        SaveChanges(); Render();
        Note($"已将 #{source} 移到第 {to+1} 位");
        return true;
    }

    static readonly object dragHandle = new();
    internal static bool CanDragFrom(DependencyObject? source, DependencyObject item, bool requireHandle=false)
    {
        bool hit=!requireHandle;
        for (var node=source; node is Visual; node=VisualTreeHelper.GetParent(node))
        {
            if (node==item) return hit;
            if (node is FrameworkElement el && ReferenceEquals(el.Tag,dragHandle)) hit=true;
            if (node is ButtonBase or ScrollBar or TextBoxBase or Slider or ComboBox) return false;
        }
        return false;
    }

    internal QueueDrag? QueueGesture => queueSurface?.Gesture;
    internal sealed class QueueDrag
    {
        readonly Shelf owner;
        readonly ScrollViewer viewer;
        readonly Tiles tiles;
        readonly Func<int[]> items;
        readonly Border marker;
        readonly DispatcherTimer edge = new() { Interval=TimeSpan.FromMilliseconds(35) };
        Point origin;
        int source, target;
        bool moving, after;
        internal bool Held => source>0;

        internal QueueDrag(Shelf owner, Grid area, ScrollViewer viewer, Tiles tiles, Func<int[]> items)
        {
            this.owner=owner; this.viewer=viewer; this.tiles=tiles; this.items=items;
            marker=area.Put(new Border { IsHitTestVisible=false, Height=3, CornerRadius=new(1.5),
                VerticalAlignment=VerticalAlignment.Top, Background=Paint(Primary), Visibility=Visibility.Collapsed });
            viewer.PreviewMouseLeftButtonDown += (_,e) =>
            {
                if (!Begin(e.OriginalSource as DependencyObject,e.GetPosition(viewer))) return;
                viewer.Focus();
                if (viewer.CaptureMouse()) e.Handled=true;
                else Cancel();
            };
            viewer.PreviewMouseMove += (_,e) =>
            {
                if (!Held) return;
                if (e.LeftButton!=MouseButtonState.Pressed) { Cancel(); return; }
                if (!Move(e.GetPosition(viewer))) return;
                edge.Start();e.Handled=true;
            };
            edge.Tick += (_,_) =>
            {
                if (!moving || Mouse.LeftButton!=MouseButtonState.Pressed) { Cancel(); return; }
                Point p=Mouse.GetPosition(viewer);
                if (Inside(p))
                {
                    if (p.Y<26) viewer.ScrollToVerticalOffset(viewer.VerticalOffset-16);
                    else if (p.Y>viewer.ViewportHeight-26) viewer.ScrollToVerticalOffset(viewer.VerticalOffset+16);
                }
                Locate(p);
            };
            viewer.PreviewMouseLeftButtonUp += (_,e) =>
            {
                if (!Held) return;
                e.Handled=true;
                Drop(e.GetPosition(viewer));
            };
            viewer.LostMouseCapture += (_,_) => { if (Held && !viewer.IsMouseCaptured) Cancel(); };
            viewer.Unloaded += (_,_) => Cancel();
        }
        internal bool Begin(DependencyObject? original,Point at)
        {
            var ids=items();
            if (Held || ids.Length<2 || !Inside(at)) return false;
            foreach (var (index,row) in tiles.Realized)
            {
                if (index>=ids.Length || !CanDragFrom(original,row,requireHandle:true)) continue;
                int id=ids[index];
                if (id==owner.active || !owner.db.Queue.Contains(id)) return false;
                source=id;
                origin=at;
                return true;
            }
            return false;
        }
        internal bool Move(Point at)
        {
            if (!Held || !moving && Math.Abs(at.Y-origin.Y)<Math.Max(7,SystemParameters.MinimumVerticalDragDistance)) return false;
            moving=true; viewer.Cursor=Cursors.SizeNS; Locate(at); return true;
        }
        internal bool Drop(Point at)
        {
            if (!Held) return false;
            if (moving) Locate(at);
            int id=source, dest=target;
            bool below=after;
            Cancel();
            return dest!=0 && owner.MoveWaiting(id,dest,below);
        }
        bool Inside(Point p) => p.X>=0 && p.X<=viewer.ViewportWidth && p.Y>=0 && p.Y<=viewer.ViewportHeight;
        void Locate(Point p)
        {
            target=0; marker.Visible(false);
            if (!Inside(p) || tiles.RowHeight<=0) return;
            double y=p.Y+viewer.VerticalOffset;
            var ids=items();
            if (ids.Length==0) return;
            int index=Math.Min(tiles.FirstAt(y),ids.Length-1);
            if (source==owner.active || ids[index]==owner.active || ids[index]==source) return;
            target=ids[index];
            // Only the row itself participates in the midpoint test. The
            // insertion line sits in the gutter, whose width depends on theme.
            after=y-tiles.RowTop(index)>(tiles.RowHeight-tiles.RowGap)*.5;
            double top=tiles.RowTop(index+(after?1:0))-viewer.VerticalOffset-(tiles.RowGap+marker.Height)*.5;
            marker.Margin=new(0,Math.Clamp(top,0,Math.Max(0,viewer.ViewportHeight-3)),25,0);
            marker.Visible(true);
        }
        internal bool Cancel()
        {
            if (!Held) return false;
            source=target=0; moving=false;
            marker.Visible(false); edge.Stop(); viewer.Cursor=null;
            if (viewer.IsMouseCaptured) viewer.ReleaseMouseCapture();
            return true;
        }
    }
}
