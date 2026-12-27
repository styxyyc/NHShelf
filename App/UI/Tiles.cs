using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

// Pixel scrolling keeps the same anchor when items are prepended or the column count changes.
internal sealed class Tiles : Canvas
{
    readonly ScrollViewer parent;
    readonly double minimum;
    double space;
    readonly Func<double, double> height;
    BookFormat? books;
    int? pinned;
    double inset;
    int layoutVersion;
    public bool Adjusting { get; private set; }
    public event Action<int>? ColumnsChanged;
    readonly Func<int, double, FrameworkElement> create;
    readonly Dictionary<int, FrameworkElement> visible = [];
    FrameworkElement? header;
    bool headerChanged;
    public double HeaderHeight => header?.Height ?? 0;
    public void SetHeader(FrameworkElement? next)
    {
        if (header == next) return;
        if (header != null) Children.Remove(header);
        header = next;
        headerChanged=true;
    }
    int count, columns;
    double tileWidth, step, leftInset;
    bool scheduled;
    public event Action<int[]>? ViewportChanged;
    public int Active => visible.Count;
    public int FirstVisible => FirstAt(parent.VerticalOffset);
    // A shorter grid may put the desired row beyond the maximum scroll
    // offset. Retain the book and requested inset until the next user scroll.
    internal (int Index,double Inset) Bookmark(double y)
    {
        if(pinned is int index && index<count)return (index,inset);
        int first=Math.Clamp(FirstAt(y),0,Math.Max(0,count-1));
        return (first,Math.Max(0,y-RowTop(first)));
    }
    internal double Restore(int index,double within)
    {
        pinned=index;
        inset=within;
        BeginAdjustment();
        return RowTop(index)+Math.Clamp(within,0,Math.Max(0,step-1));
    }
    void BeginAdjustment()
    {
        Adjusting=true;
        int ticket=++layoutVersion;
        Dispatcher.InvokeAsync(()=>{if(ticket==layoutVersion)Adjusting=false;},DispatcherPriority.ContextIdle);
    }
    public int FirstAt(double offset) => Math.Max(0, (int)Math.Floor((offset - HeaderHeight) / Math.Max(1,step)) * Columns);
    public int[] OnScreen() => visible.Keys.Where(i => RowTop(i)+step-space > parent.VerticalOffset && RowTop(i)<parent.VerticalOffset+parent.ViewportHeight).Order().ToArray();
    public void InvalidateItems(IEnumerable<int> items)
    {
        foreach (var i in items)
            if (visible.Remove(i, out var old)) Children.Remove(old);
        Schedule();
    }
    public void Resize(int newCount)
    {
        count = newCount; Reflow();
    }
    // Pagination may move an existing item to a new index. Reuse its actual
    // cover (and live preview) when the source card is unchanged.
    public void Reindex(Card[] before,Card[] after)
    {
        var indices=after.Select((card,index)=>(card.Id,index)).ToDictionary(p=>p.Id,p=>p.index);
        if (pinned is int anchor)
            pinned=anchor<before.Length && indices.TryGetValue(before[anchor].Id,out var moved)?moved:null;
        var old=visible.ToArray();visible.Clear();
        foreach(var (i,element) in old)
        {
            if(i>=before.Length||!indices.TryGetValue(before[i].Id,out var next)||
                !ReferenceEquals(before[i],after[next])||Math.Abs(element.Width-tileWidth)>.1){Children.Remove(element);continue;}
            visible[next]=element;
            SetLeft(element,LeftAt(next));SetTop(element,RowTop(next));
        }
        Resize(after.Length);
    }
    public IReadOnlyDictionary<int, FrameworkElement> Realized => visible;
    public int Columns => Math.Max(1, columns);
    public double RowHeight => step;
    public double RowGap => space;
    // Every row, including an incomplete last row, uses the same column origins.
    double LeftAt(int i) => leftInset+i%Columns*(tileWidth+space);
    public bool FitFirstRow { get; init; }
    public Tiles(ScrollViewer parent,int count,BookFormat format,Func<int,double,FrameworkElement> make)
        : this(parent,count,0,format.Space,format.Height,make)
    {
        books=format;
    }
    internal void Reformat(BookFormat format)
    {
        if (books==format) return;
        books=format;
        space=format.Space;
        Reflow(true);
    }
    public Tiles(ScrollViewer parent, int count, double minimum, double space, Func<double, double> height, Func<int, double, FrameworkElement> create)
    {
        this.parent = parent; this.count = count; this.minimum = minimum; this.space = space; this.height = height; this.create = create;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Top;
        Loaded += (_, _) => { parent.ScrollChanged += OnScroll; Reflow(); };
        Unloaded += (_, _) => { parent.ScrollChanged -= OnScroll; Reset(); ViewportChanged?.Invoke([]); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Reflow(); else ViewportChanged?.Invoke([]); };
        SizeChanged += (_, e) => { if (e.WidthChanged) Reflow(); };
    }
    void Reset() { Children.Clear(); visible.Clear(); pinned=null; }
    public void Refresh(int newCount)
    {
        count = newCount; Reset(); Reflow();
    }
    public double RowTop(int i) => HeaderHeight + Math.Floor((double)i / Columns) * step;
    void Reflow(bool changing=false)
    {
        if (ActualWidth < 5 || !IsLoaded) return;
        var previous = columns;
        double start=0;
        if(books!=null && parent.Content!=this && parent.IsAncestorOf(this))
            start=TranslatePoint(new Point(),parent).Y+parent.VerticalOffset;
        double y=parent.VerticalOffset-start;
        var anchor = FirstAt(y);
        var previousStep = step;
        var remainder = y - RowTop(anchor);
        int slots = books?.Slots(ActualWidth) ?? (minimum == 0 ? 1 : Math.Clamp((int)((ActualWidth + space) / (minimum + space)), 1, 10));
        columns = slots;
        var newWidth = books?.ColumnWidth(ActualWidth,slots) ?? Math.Floor((ActualWidth - (slots - 1) * space) / slots);
        double insetX=books==null?0:Math.Floor((ActualWidth-slots*newWidth-(slots-1)*space)*.5);
        bool widthChanged = Math.Abs(tileWidth-newWidth) > .1 || leftInset!=insetX;
        leftInset=insetX;
        tileWidth = newWidth;
        double cellHeight = books?.Height(tileWidth) ?? height(tileWidth);
        // In short windows keep the title and metadata visible under the first cover.
        if (FitFirstRow && books is {List:false,Level:<=2} && parent.ViewportHeight > 0)
        {
            // The compact strip and the card share one viewport. A full hero
            // remains scrollable instead of forcing an unreadable tiny cover.
            double reserved=HeaderHeight<=64?HeaderHeight:0;
            cellHeight = Math.Min(cellHeight,Math.Max(224,Math.Floor(parent.ViewportHeight-reserved)-1));
        }
        step = cellHeight + space;
        bool rowsChanged=previous != columns || Math.Abs(previousStep-step) > .1;
        if (rowsChanged || widthChanged || changing || headerChanged)
        {
            headerChanged=false;
            if(books==null) Reset();
            else
            {
                foreach(var (i,element) in visible.ToArray())
                {
                    if(element is BookCell cell && cell.List==books.Value.List)
                        PlaceCell(i,element);
                    else { Children.Remove(element); visible.Remove(i); }
                }
                if(previous!=columns || changing)ColumnsChanged?.Invoke(Columns);
            }
        }
        if (header != null)
        {
            header.Width = ActualWidth;
            if (header.Parent == null) Children.Add(header);
        }
        Height = HeaderHeight + Math.Max(0, (int)Math.Ceiling((double)count / columns) * step - space);
        if(books!=null && previous>0 && (rowsChanged||changing) && parent.IsAncestorOf(this))
        {
            // Several slider ticks can arrive before WPF commits the first
            // offset. Keep the original book, even if it moves inside a row.
            if(pinned==null && y>0 && y>=HeaderHeight && anchor<count)
            {
                pinned=anchor;
                inset=remainder;
            }
            BeginAdjustment();
            if(pinned is int index && index<count)
                parent.ScrollToVerticalOffset(start+RowTop(index)+Math.Clamp(inset,0,step-1));
        }
        else if (books==null && previous>0 && rowsChanged && anchor>0 && parent.Content==this)
            parent.ScrollToVerticalOffset(RowTop(anchor)+Math.Clamp(remainder,0,step-1));
        Schedule();
    }
    void OnScroll(object sender, ScrollChangedEventArgs args)
    {
        if (!Adjusting && args.VerticalChange!=0) pinned=null;
        if (FitFirstRow && args.ViewportHeightChange != 0) Reflow();
        else Schedule();
    }
    void PlaceCell(int index,FrameworkElement element)
    {
        double w=tileWidth,h=step-space;
        element.Width=w; element.Height=h;
        SetLeft(element,LeftAt(index));SetTop(element,RowTop(index));
        if(element is BookCell cell)cell.Fit?.Invoke(w,h);
    }
    void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        Dispatcher.InvokeAsync(() => { scheduled = false; Update(); }, DispatcherPriority.Loaded);
    }
    void Update()
    {
        if (!IsLoaded || !IsVisible || !parent.IsAncestorOf(this) || step <= 0) return;
        var offset = -TranslatePoint(new Point(), parent).Y;
        var first = Math.Max(0, (int)Math.Floor((offset - HeaderHeight) / step) - 1) * columns;
        var end = Math.Min(count, Math.Max(0, (int)Math.Ceiling((offset - HeaderHeight + parent.ViewportHeight) / step) + 1) * columns);
        foreach (var i in visible.Keys.Where(i => i < first || i >= end).ToList())
        {
            Children.Remove(visible[i]); visible.Remove(i);
        }
        // Keep the visible row ahead of overscan images in the transport queue.
        foreach (var i in Enumerable.Range(first, Math.Max(0, end - first)).OrderBy(i => RowTop(i) + step <= offset || RowTop(i) > offset + parent.ViewportHeight))
        {
            if (visible.ContainsKey(i)) continue;
            var element = create(i, tileWidth);
            PlaceCell(i,element);
            visible.Add(i, element); Children.Add(element);
        }
        ViewportChanged?.Invoke(visible.Keys.Where(i=>RowTop(i)+step-space>offset&&RowTop(i)<offset+parent.ViewportHeight)
            .OrderByDescending(i=>Math.Min(RowTop(i)+step-space,offset+parent.ViewportHeight)-Math.Max(RowTop(i),offset))
            .ThenBy(i=>i).ToArray());
    }
}

public partial class Shell
{
    internal FrameworkElement Photo(string path, bool thumb, int width, CancellationToken ct, Stretch stretch = Stretch.UniformToFill, double rounding = 8, int deferMs = 0)
    {
        var box = new Grid { Background = Paint(IsDark ? Pale : "#EDF0F5"), ClipToBounds = true }.ClipCorners(rounding);
        var placeholder = box.Put(Icon("image", "#B8BFCD", 28));
        var view = box.Put(new Image
        {
            Stretch = stretch,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.HighQuality);
        var retry = box.Put(Tool("reload", "重试加载图片", null, Muted, 20)); retry.Visible(false);
        CancellationTokenSource? life = null;
        async void Load()
        {
            if (ct.IsCancellationRequested || !box.IsLoaded) return;
            life?.Cancel(); life?.Dispose(); life = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = life.Token;
            placeholder.Visible(true); retry.Visible(false);
            try
            {
                if (deferMs > 0) await Task.Delay(deferMs, token);
                var image = await session.Pictures.Get(path, thumb, width, token);
                if (token.IsCancellationRequested) return;
                view.Source = image; placeholder.Visible(false);
                if (thumb && width == 320)
                {
                    coverDecoded?.Invoke(path, image);
                    if (Design.Strength > 1) Motion.Fade(view,.65);
                }
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                placeholder.Visible(false); retry.Visible(true); retry.ToolTip = UserError.Explain(ex) + " · 点击重试";
            }
        }
        retry.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Left) { e.Handled = true; Load(); } };
        retry.Click += (_, e) => { e.Handled = true; Load(); };
        box.Loaded += (_, _) => Load();
        box.Unloaded += (_, _) => { life?.Cancel(); life?.Dispose(); life = null; view.Source = null; };
        return box;
    }
}
