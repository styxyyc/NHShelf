using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    // This strip scrolls with the first set of tiles. Page-relative offsets
    // exclude its height when a bookmark belongs to a later API page.
    FrameworkElement? ResumeShelf(CancellationToken ct)
    {
        var items = Desk.Books.Visits.Where(v => v.Page > 0 && v.Page < v.Total)
            .DistinctBy(v=>v.Id).Select(v=>Store.Find(v.Id)).OfType<Entry>()
            .Where(e=>e.Page>0 && e.Page<e.Card.NumPages).Take(3).ToArray();
        if (items.Length==0) return null;
        var root = Columns(108, -1, 0);
        var intro = root.Put(new StackPanel { VerticalAlignment=VerticalAlignment.Center }.Gap(14));
        intro.Put(Label("继续阅读", 15, Ink, true));
        var history = intro.Put(Control(Label("全部记录  ›",12,Muted), ()=>Go(new(Area.History)), "全部阅读记录").Gap(top:5));
        history.Padding = new(0); history.HorizontalAlignment = HorizontalAlignment.Left;
        var slots = root.Put(Columns(Enumerable.Repeat(-1d,items.Length).ToArray()),1);
        for (int i=0; i<items.Length; i++)
        {
            var entry = items[i];
            var c = entry.Card;
            bool local = entry.File != null;
            var content = Columns(44, -1);
            var cover = content.Put(new Grid { Width=44, Height=60 }.ClipCorners(5));
            if(local || Desk.ShowCover && MediaAddress.ValidPath(c.Thumbnail))
                cover.Put(Photo(local ? Packages.LocalPath(c.Id,1) : c.Thumbnail, true, 160, ct));
            else cover.Put(Icon("book",Quiet,22));
            var words = content.Put(new StackPanel{VerticalAlignment=VerticalAlignment.Center}.Gap(12,0,6),1);
            words.Put(SelectableLabel(c.Title, 14, Ink, true));
            words.Put(Label((local ? "本地  ·  " : "") + $"第 {entry.Page} / {c.NumPages} 页",12,Muted).Gap(top:2));
            var progress = words.Put(new Grid { Height=3, MaxWidth=290, HorizontalAlignment=HorizontalAlignment.Left }.Gap(top:7)).ClipCorners(2);
            words.SizeChanged += (_,_)=>progress.Width=Math.Min(290,words.ActualWidth);
            progress.ColumnDefinitions.Add(new() { Width=new GridLength(entry.Page,GridUnitType.Star) });
            progress.ColumnDefinitions.Add(new() { Width=new GridLength(c.NumPages-entry.Page,GridUnitType.Star) });
            progress.Put(new Border { Background=Paint(Primary) });
            progress.Put(new Border { Background=Paint(Line) },1);
            var read = slots.Put(Control(content,()=>
            {
                var route = new Route(Area.Reader,Page:entry.Page,Id:c.Id,LocalCopy:File.Exists(entry.File));
                if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) NewTab(route,false); else Go(route);
            },"继续阅读 · "+c.Title),i);
            read.HorizontalContentAlignment=HorizontalAlignment.Stretch; read.Padding=new(9,5,8,5);
        }
        if(items.Length==1)
        {
            var similar = root.Put(ActionButton("从这本探索", ()=>Desk.ExploreFrom(items[0].Card.Id), "compass", outline:true).Gap(14,0,16),2);
            similar.ToolTip="根据上次阅读的作品找相似内容";
        }
        else
        {
            root.SizeChanged+=(_,_)=> {
                for(int i=1;i<items.Length;i++)
                {
                    bool visible=i==1 || root.ActualWidth>=785;
                    slots.ColumnDefinitions[i].Width=visible?new GridLength(1,GridUnitType.Star):new GridLength(0);
                    slots.Children[i].Visible(visible);
                }
            };
        }
        var card = Box(root, Pale, 12);
        card.Height=84; card.VerticalAlignment=VerticalAlignment.Top;
        var header = new Grid { Height=104 };
        header.Put(card);
        return header;
    }
}
