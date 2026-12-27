using System.Windows.Controls.Primitives;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    Button selectionButton = null!;
    static MemoryPage Capture(Place p)
    {
        var route = p.VisiblePage > 0 ? p.Route with { Page = p.VisiblePage } : p.Route;
        return new(route, p.Name, p.Filter, p.VisiblePage > 0 ? p.PageOffset : p.Offset, p.Draft, p.Section, p.Zoom,
            route is { Area:Area.Latest, Page:1 } ? p.PriorHeader : null, p.Offset > 0 ? p.AnchorBook : null, p.WithinRow);
    }
    static Place Recall(MemoryPage p) => new(p.Route) { Filter = p.Filter, Offset = Math.Max(0, p.Offset), Draft = p.Draft, Section = p.Section, Zoom = Math.Clamp(p.Zoom, .4, 4),
        PriorHeader=p.HomeHeader is >=0 and <=500 ? p.HomeHeader : null, AnchorBook=p.AnchorBook,
        WithinRow=double.IsFinite(p.WithinRow) ? Math.Max(0,p.WithinRow) : 0 };
    void SaveWorkspace()
    {
        Pref.OpenTabs = Pref.RestoreTabs ? tabs.Select(t => Capture(t.View)).ToList() : [];
        Pref.ActiveTab = tabs.IndexOf(current);
    }
    void RestoreWorkspace()
    {
        foreach (var item in Pref.OpenTabs.Take(24))
        {
            if (item.Route is not { Page: > 0 } || !Enum.IsDefined(item.Route.Area)) continue;
            tabs.Add(new(item.Route) { View = Recall(item) });
        }
        if (tabs.Count == 0) NewTab(new());
        else SelectTab(tabs[Math.Clamp(Pref.ActiveTab, 0, tabs.Count - 1)]);
    }
    void OpenBookmark(MemoryPage page)
    {
        Snapshot(); Push(current.Back); current.Forward.Clear();
        current.View = Recall(page); Start();
    }
    internal void ToggleBookmark()
    {
        if (Route.Area is Area.Settings or Area.Random) { Note("这个页面无法保存书签"); return; }
        Snapshot();
        var captured = Capture(Here);
        int existing = Pref.Bookmarks.FindIndex(m => m.Route == captured.Route && m.Filter == Here.Filter);
        if (existing >= 0) { Pref.Bookmarks.RemoveAt(existing); Note("已移除本页书签"); }
        else
        {
            if (Pref.Bookmarks.Count >= 200) { Note("书签已满，请移除部分书签后再试"); return; }
            Pref.Bookmarks.Insert(0, captured); Note("已保存当前页面 · Ctrl+D 可取消");
        }
        SavePreferences();
    }
    static (Popup Popup, StackPanel Panel) PopupList(FrameworkElement owner, string title)
    {
        var panel = new StackPanel { Width = 360 };
        panel.Put(Label(title, 17, Ink, true).Gap(bottom: 12));
        var popup = new Popup
        {
            PlacementTarget = owner,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            VerticalOffset = 6,
            Child = Box(panel, Surface, 12, 16, Line)
        };
        panel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) popup.IsOpen = false; };
        popup.Opened+=(_,_)=>Motion.Fade(popup.Child,.65);
        return (popup, panel);
    }
    void Bookmarks()
    {
        var (popup, panel) = PopupList((Button)ToolActions.Children[1], "页面书签");
        Snapshot();
        var toggle = panel.Put(ActionButton(Pref.Bookmarks.Any(p => p.Route == Capture(Here).Route && p.Filter == Here.Filter) ? "移除当前书签" : "保存当前页  ·  Ctrl+D", () =>
        {
            popup.IsOpen = false; ToggleBookmark();
        }, "save", active: true).Gap(bottom: 9));
        if (!ToolActions.Children[0].IsVisible)
            panel.Put(ActionButton("最近搜索", () => { popup.IsOpen = false; RecentMenu(); }, "time", outline: true).Gap(bottom: 9));
        var list = new StackPanel();
        panel.Put(Scroll(list)).MaxHeight = Math.Min(365, Math.Max(120, ActualHeight - 310));
        void Draw()
        {
            list.Children.Clear();
            if (Pref.Bookmarks.Count == 0) list.Put(Label("还没有保存页面。", 13, Muted).Gap(8, 7));
            foreach (var item in Pref.Bookmarks)
            {
                var row = list.Put(Columns(-1, 0));
                string name = item.Name + (item.Route.Page > 1 || item.Route.Area == Area.Reader ? " · 第 " + item.Route.Page + " 页" : "");
                var open = row.Put(Control(Label(name, 13), () => { popup.IsOpen = false; OpenBookmark(item); }, name));
                open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                row.Put(Tool("close", "移除书签", () => { Pref.Bookmarks.Remove(item); SavePreferences(); popup.IsOpen = false; }, Muted, 14), 1);
            }
        }
        Draw(); popup.IsOpen = true; toggle.Focus();
    }

    bool Picked(int id) => Desk.IsSelected(id);
    void UpdateSelected()
    {
        int count = Desk.SelectedCount;
        var words = Row();
        words.Put(Icon("check", count > 0 ? Primary : Ink, 16).Gap(right: 6));
        words.Put(Label("已选 " + count, 13, count > 0 ? Primary : Ink, count > 0)); selectionButton.Content = words;
        selectionButton.Background = Paint(count > 0 ? Tint : Surface);
        selectionButton.ToolTip = "查看已选";
        System.Windows.Automation.AutomationProperties.SetName(selectionButton,$"查看已选清单，{count} 本");
    }
    internal void TogglePick(Card card)
    {
        if (File.Exists(Store.Find(card.Id)?.File)) { Note("本机已经下载这本作品"); return; }
        if (Desk.InQueue(card.Id)) { Note("这本作品已在队列中"); return; }
        Desk.ToggleSelection(card); UpdateSelected();
        Note(Picked(card.Id) ? "已加入选择 · 共 " + Desk.SelectedCount + " 本" : "已移出选择");
    }
    Button SelectionControl(Card card, bool dark = false)
    {
        var button = Control("", null, "加入或移出已选");
        void Draw()
        {
            var row = Row();
            bool picked = Picked(card.Id);
            string color = dark ? White : picked ? Primary : Muted;
            row.Put(Icon(picked ? "check" : "plus", color, 16).Gap(right: 6));
            string title=Desk.InQueue(card.Id)?"查看队列":Store.Find(card.Id)?.File!=null?"本地阅读":picked?"已选":"加入已选";
            row.Put(Label(title,13,color));button.Content=row;
            button.ToolTip=picked?"移出已选清单":title;
            System.Windows.Automation.AutomationProperties.SetName(button,(string)button.ToolTip);
            button.Background = Paint(picked ? dark ? "#413445" : Tint : dark ? "#313642" : Pale);
        }
        Draw(); button.Click += (_, _) =>
        {
            if(Desk.InQueue(card.Id)){LibraryPage(4);return;}
            if(Store.Find(card.Id)?.File!=null){Open(card,true);return;}
            TogglePick(card); Draw();
        };
        return button;
    }
    void Selections() => LibraryPage(3);
}
