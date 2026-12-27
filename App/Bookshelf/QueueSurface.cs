using NativeShelf.UI;
using System.Windows.Threading;
using static NativeShelf.UI.Elements;
using E = NativeShelf.UI.Elements;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    QueueSurface? queueSurface;

    // Keep one viewport for the lifetime of this page. In particular, a network
    // completion must not remove a pressed button from the visual tree.
    sealed class QueueSurface
    {
        readonly Shelf owner;
        readonly CancellationToken lifetime;
        readonly Grid head = Columns(-1,0).Gap(bottom: 14);
        readonly DockPanel naming = new();
        readonly TextBlock caption = Label("", 12, E.Muted).Gap(0,4,10);
        (string Text,double Width)[] summaries=[];
        readonly ScrollViewer viewer = Scroll(new Grid());
        readonly StackPanel empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Tiles tiles;
        readonly DispatcherTimer retry = new() { Interval = TimeSpan.FromMilliseconds(60) };
        readonly QueueDrag drag;
        int[] ids = [];
        int current;
        bool busy, pending, initialized;
        double? requestedOffset;
        (bool Busy, bool Errors, bool Empty, bool Preparing) commands;
        (bool Busy, bool Manual, bool Smart, bool Missing, bool Multiple, bool Chinese, int Inferred, bool Offline) names;

        internal QueueSurface(Shelf owner, CancellationToken lifetime)
        {
            this.owner = owner; this.lifetime = lifetime;
            var page = new DockPanel { Margin = new(2,1,1,0) };
            owner.pageSlot.Content = page;
            page.Docked(head,Dock.Top);
            var words = head.Put(new StackPanel());
            words.Put(Label("下载队列",25,E.Ink,true)); words.Put(caption);
            caption.SizeChanged+=(_,_)=>FitCaption();
            page.Docked(naming,Dock.Top);
            var area = page.Put(new Grid());
            owner.taskViewer = area.Put(viewer);
            viewer.Padding = new(0,0,12,0);
            tiles = owner.taskTiles = new Tiles(viewer,0,0,TransferGap,_=>TransferHeight,
                (i,_)=>owner.WaitingRow(ids[i],i,lifetime));
            viewer.Content = tiles;
            // A mouse press on a partially visible button also asks WPF to
            // bring it into view. Keep keyboard navigation and explicit jumps.
            tiles.RequestBringIntoView+=(_,e)=>
            {
                if (Mouse.LeftButton==MouseButtonState.Pressed && e.TargetObject is ButtonBase button &&
                    tiles.IsAncestorOf(button)) e.Handled=true;
            };
            area.Put(empty);
            empty.Put(Icon("download",E.Muted,34));
            empty.Put(Label("队列是空的",18,E.Ink,true).Gap(0,15,0,6)).TextAlignment = TextAlignment.Center;
            empty.Put(Label("在已选清单中确认要下载的作品",13,E.Muted)).TextAlignment = TextAlignment.Center;
            empty.Put(ActionButton("查看已选",()=>owner.Go(3),main:true).Gap(top:19)).HorizontalAlignment = HorizontalAlignment.Center;
            drag = new QueueDrag(owner,area,viewer,tiles,()=>ids);
            retry.Tick += (_,_) => Update();
            lifetime.Register(()=>{retry.Stop(); drag.Cancel();});
            viewer.ScrollChanged += (_,e) => { if (Math.Abs(e.VerticalChange)>.1) requestedOffset=null; };
            viewer.Loaded += (_,_) =>
            {
                if (!lifetime.IsCancellationRequested && owner.offsets[4]>0 && viewer.VerticalOffset==0)
                    viewer.ScrollToVerticalOffset(owner.offsets[4]);
            };
        }

        // Keep the count of failures visible even when Retry adds a sixth
        // command. Don't change row heights or rebuild the queue on resize.
        void SetCaption(int total,int failed)
        {
            var counts=$"待处理 {total:N0} 本    ·    失败 {failed:N0} 本";
            string full=counts+(total>1?"    ·    拖动序号或封面排序":"");
            if(caption.ToolTip as string==full)return;
            caption.ToolTip=full;
            var choices=new[]{full,counts,$"待处理 {total:N0}  ·  失败 {failed:N0}",$"队列 {Count(total)} · 失败 {Count(failed)}"};
            summaries=choices.Distinct().Select(text=>
            {
                var meter=Label(text,caption.FontSize);
                meter.FontFamily=caption.FontFamily;
                meter.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                return (text,Math.Ceiling(meter.DesiredSize.Width));
            }).ToArray();
            FitCaption();
        }
        void FitCaption()
        {
            if(summaries.Length==0)return;
            caption.Text=summaries.FirstOrDefault(x=>x.Width+2<=caption.ActualWidth).Text??summaries[^1].Text;
        }

        internal QueueDrag Gesture => drag;
        internal bool CancelDrag() => drag.Cancel();
        internal void Update(bool force = false)
        {
            if (lifetime.IsCancellationRequested) return;
            pending |= force;
            if (drag.Held || Mouse.LeftButton == MouseButtonState.Pressed && (viewer.IsMouseOver || viewer.IsMouseCaptureWithin))
            {
                retry.Start(); return;
            }
            retry.Stop();
            var db = owner.db;
            bool running = owner.QueueBusy;
            if (!running && db.PlanQueue()) owner.SaveChanges();
            int[] next = db.Queue.ToArray();
            int failed = next.Count(db.Errors.ContainsKey);
            SetCaption(next.Length,failed);
            var buttons = (running, failed>0, next.Length==0, owner.PreparingNames);
            if (!initialized || buttons != commands)
            {
                if (head.Children.Count > 1) head.Children.RemoveAt(1);
                owner.TransferCommands(head,false,next);
                commands = buttons;
            }
            var options = (running, !db.AutoOrder, db.SmartNames,
                !running && (db.SmartNames||db.AutoOrder) && next.Any(owner.MissingNameData),
                next.Length>1, db.Naming.ChineseFirst, db.SmartNames ? next.Count(id=>db.NameFor(id).Inferred) : 0, owner.Settings.Offline || owner.Disabled(Feature.Metadata));
            if (!initialized || options != names)
            {
                naming.Children.Clear(); owner.NamingBar(naming,next);
                names = options;
            }

            // A completion above the viewport shifts indices. Preserve the ID
            // and intra-row offset. Manual reorders keep the exact pixel offset.
            // Several local hits can finish in one dispatcher pass, before
            // WPF has applied the preceding ScrollToVerticalOffset command.
            double y = requestedOffset ?? viewer.VerticalOffset;
            int top = tiles.FirstAt(y);
            if (next.Length<ids.Length && top>0 && top<ids.Length && tiles.RowHeight>0)
            {
                int index = Array.IndexOf(next,ids[top]);
                if (index>=0) y += (index-top)*tiles.RowHeight;
            }
            var changed = tiles.Realized.Keys.Where(i=> pending || running!=busy ||
                i>=next.Length || i>=ids.Length || ids[i]!=next[i] ||
                current!=owner.active && (ids[i]==current || ids[i]==owner.active)).ToArray();
            ids = next; busy = running; current = owner.active; initialized = true; pending = false;
            if (changed.Length>0)
            {
                if (current==0 || changed.Any(i=>i<ids.Length && ids[i]==current))
                { owner.taskText = null; owner.taskBar = null; }
                tiles.InvalidateItems(changed);
            }
            empty.Visible(ids.Length==0); viewer.Visible(ids.Length>0);
            tiles.Resize(ids.Length);
            if (Math.Abs(viewer.VerticalOffset-y)>.5)
            {
                requestedOffset=Math.Max(0,y);
                viewer.ScrollToVerticalOffset(requestedOffset.Value);
                _=viewer.Dispatcher.InvokeAsync(()=>requestedOffset=null,DispatcherPriority.ContextIdle);
            }
            if (ids.Length==0){owner.offsets[4]=0;requestedOffset=null;}
        }
    }
}
