using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    async Task RenderDirectory(Place at, bool reload, CancellationToken ct)
    {
        var route = at.Route;
        var type = route.Caption == "" ? "tag" : route.Caption;
        var data = await Api.TagDirectory(type, route.Page, route.Sort, reload, ct);
        ct.ThrowIfCancellationRequested();
        var index = data.Value;
        var root = new DockPanel { Margin = new(29, 20, 16, 0) };
        var top = root.Docked(Columns(-1, 0, 0).Gap(0, 0, 12, 18), Dock.Top);
        top.Put(Label("分类浏览", 25, Ink, true));
        var filter = top.Put(new TextBox { Width = 174, Height = 34, Text = at.Filter, MaxLength = 96, ToolTip = "筛选本页名称" }, 1);
        var hint = top.Put(Label("筛选本页名称", 12, Quiet).Gap(10), 1);
        hint.IsHitTestVisible = false;
        bool alpha = route.Sort == "name";
        top.Put(ActionButton(alpha ? "名称顺序" : "人气顺序", () => Go(route with { Page = 1, Sort = alpha ? "popular" : "name" }), "sort", outline: true).Gap(10), 2);
        string[] names = ["标签", "作者", "社团", "原作", "角色", "语言", "分类"];
        var nav = root.Docked(new WrapPanel().Gap(bottom: 11), Dock.Top);
        for (int i = 0; i < names.Length; i++)
        {
            string key = Catalog.Types[i];
            nav.Put(ActionButton(names[i], () => Go(route with { Page = 1, Caption = key }), active: key == type).Gap(right: 7));
        }
        if (data.Notice != null) root.Docked(Badge(data.Notice, "#96631B", "#FFF3D8").Gap(bottom: 10), Dock.Top);
        root.Docked(Rule().Gap(0, 0, 12, 15), Dock.Top);
        var foot = root.Docked(Columns(-1, 0, -1).Gap(0, 12, 12, 12), Dock.Bottom);
        var status = foot.Put(Label("", 13, Muted));
        if (index.NumPages > 1)
        {
            var controls = foot.Put(Row(), 1);
            controls.Put(Tool("left", "上一页分类", () => Go(route with { Page = route.Page - 1 }))).IsEnabled = route.Page > 1;
            var entry = controls.Put(new TextBox { Width = 56, Height = 30, Text = route.Page.ToString(), MaxLength = 6, TextAlignment = TextAlignment.Center, ToolTip = "输入页码按回车" });
            entry.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (int.TryParse(entry.Text, out var p) && p > 0 && p <= index.NumPages) Go(route with { Page = p });
                else Note("可输入 1 至 " + index.NumPages + " 的页码");
            };
            controls.Put(Label("/  " + index.NumPages, 13, Muted).Gap(8, 0, 5));
            controls.Put(Tool("right", "下一页分类", () => Go(route with { Page = route.Page + 1 }))).IsEnabled = route.Page < index.NumPages;
        }
        var viewer = scroll = root.Put(Scroll(new Grid()));
        viewer.Padding = new(0, 0, 12, 0);
        var shown = index.Result;
        var tiles = new Tiles(viewer, 0, type=="artist"?300:210, 12, _ => 55, (i, width) =>
        {
            var tag = shown[i];
            var row = Columns(-1, 0);
            row.Put(SelectableLabel(tag.Name, 14, Ink, true).Gap(right: 9));
            row.Put(Badge(Count(tag.Count), Muted, Pale), 1);
            Route target = TagRoute(tag);
            var hit = Control(row, () => { if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) NewTab(target, false); else Go(target); }, tag.Name);
            hit.Height = 54; hit.Padding = new(14, 7, 12, 7); hit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            hit.BorderBrush = Paint(Line); hit.BorderThickness = new(1);
            hit.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; NewTab(target, false); } };
            if(tag.Type!="artist"||tag.Id<1)return hit;
            var pair=Columns(-1,0); pair.Put(hit);pair.Put(FollowButton(tag,true).Gap(6),1);
            return pair;
        });
        viewer.Content = tiles;
        void Refresh()
        {
            at.Filter = filter.Text.Trim();
            hint.Visible(filter.Text.Length == 0);
            shown = index.Result.Where(t => t.Name.Contains(at.Filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            status.Text = shown.Length > 0 ? "本页 " + shown.Length.ToString("N0") + " 项" + (index.Total != null ? "   ·   共 " + index.Total.Value.ToString("N0") + " 项" : "") : "本页没有匹配的名称";
            tiles.Refresh(shown.Length); viewer.ScrollToTop();
        }
        filter.TextChanged += (_, _) => Refresh();
        Refresh(); Body.Content = root;
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        if (!ct.IsCancellationRequested) viewer.ScrollToVerticalOffset(at.Offset);
    }
}
