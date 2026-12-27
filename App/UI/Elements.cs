using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using Shape = System.Windows.Shapes.Path;

namespace NativeShelf.UI;

internal static class Elements
{
    public const string Ink = "#20232E", Muted = "#687185", Quiet = "#80889A", Primary = "#D72C53", Tint = "#FDECF0", Line = "#E5E8EF", Pale = "#F5F6F9", White = "#FFFFFF";
    // White is fixed for text over artwork or tinted controls. Surface tracks
    // the desktop theme. Shared brushes update the visible widgets in place.
    public const string Surface = "#FFFFFFFF", Brand = "#FFD72C53";
    static readonly Dictionary<string, SolidColorBrush> palette = new();
    public static bool IsDark { get; private set; }
    static string Resolve(string hex) => Design.Substitute(hex) ?? (!IsDark ? hex : hex switch
    {
        Ink => "#F0F2F7", Muted => "#B0BACD", Quiet => "#9FA9BF",
        Primary => "#FF809C", Tint => "#432532",
        Line => "#343A49", Pale => "#252A36", Surface => "#161922",
        "#F8F9FB" => "#1C202B", "#E9ECF2" or "#EFF1F5" => "#2B303D",
        "#EDF0F5" => "#272D3A", "#B8BFCD" => "#717B93",
        "#F7FFFFFF" => "#EB202530", "#B9BFCC" => "#485165",
        "#95631D" or "#96631B" => "#FFD290", "#FFF2D6" or "#FFF3D8" => "#483527",
        "#137858" => "#75DBB7", "#E4F7EE" => "#203D35",
        _ => hex
    });
    static Color ThemeColor(string key) => (Color)ColorConverter.ConvertFromString(Resolve(key));
    public static void SetTheme(bool dark, int appearance = 0)
    {
        int prior = Design.StyleId;
        Design.Configure(appearance);
        if (IsDark == dark && prior == Design.StyleId) return;
        IsDark = dark;
        foreach (var key in palette.Keys.ToArray())
        {
            var brush = palette[key];
            var color = ThemeColor(key);
            if (brush.Color == color) continue;
            if (brush.IsFrozen) palette[key] = new(color);
            else brush.Color = color;
        }
    }
    public static Brush Paint(string hex)
    {
        if (!palette.TryGetValue(hex, out var b))
        {
            palette.Add(hex, b = new SolidColorBrush(ThemeColor(hex)));
        }
        return b;
    }
    public static T Put<T>(this Panel panel, T child, int col = 0, int row = 0) where T : UIElement
    {
        if (col > 0) Grid.SetColumn(child, col);
        if (row > 0) Grid.SetRow(child, row);
        panel.Children.Add(child);
        return child;
    }
    public static T Docked<T>(this DockPanel panel, T child, Dock dock) where T : UIElement
    {
        DockPanel.SetDock(child, dock);
        return panel.Put(child);
    }
    public static T Gap<T>(this T element, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }
    public static void Visible(this UIElement e, bool yes) => e.Visibility = yes ? Visibility.Visible : Visibility.Collapsed;
    public static StackPanel Row() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public static Grid Columns(params double[] widths)
    {
        var grid = new Grid();
        foreach (double w in widths) grid.ColumnDefinitions.Add(new() { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : w == 0 ? GridLength.Auto : new(w) });
        return grid;
    }
    public static TextBlock Label(string text, double size = 14, string color = Ink, bool strong = false, bool wrap = false) => new()
    {
        Text = text,
        FontSize = size,
        FontFamily = size >= 20 ? Design.Heading : Design.Sans,
        Foreground = Paint(color),
        FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        LineHeight = Math.Ceiling(size * 1.53)
    };
    public static TextBlock SelectableLabel(string text,double size=14,string color=Ink,bool strong=false,bool wrap=false)
    {
        var label=Label(text,size,color,strong,wrap);
        label.Cursor=Cursors.IBeam;
        label.Focusable=true;
        KeyboardNavigation.SetIsTabStop(label,false);
        return label;
    }
    public static Border Box(UIElement child, string fill = Pale, double radius = 9, double pad = 0, string? border = null) => new()
    {
        Background = Paint(fill),
        CornerRadius = new(radius),
        Padding = new(pad),
        Child = child,
        BorderBrush = border == null ? null : Paint(border),
        BorderThickness = new(border == null ? 0 : 1)
    };
    public static Border Rule() => new() { Background = Paint(Line), Height = 1 };
    public static Border Badge(string title, string color = Muted, string back = Pale)
    {
        var b = Box(Label(title, 12, color, true), back, 5); b.Padding = new(8, 3, 8, 3); b.VerticalAlignment = VerticalAlignment.Center;
        b.HorizontalAlignment = HorizontalAlignment.Left; return b;
    }
    public static FrameworkElement Icon(string name, string color = Muted, double size = 18)
    {
        string d = name switch
        {
            "mobile" => "M7,2 H17 Q19,2 19,4 V20 Q19,22 17,22 H7 Q5,22 5,20 V4 Q5,2 7,2 M11,18 H13",
            "compass" => "M2,12 A10,10 0 1 0 22,12 A10,10 0 1 0 2,12 M16.5,7.5 L14,14 7.5,16.5 10,10 Z",
            "books" => "M3,4 H7 V20 H3 Z M10,4 H14 V20 H10 Z M17,5 L20,4 23,19 20,20 Z",
            "layers" => "M2,8 L12,3 22,8 12,13 Z M2,12 L12,17 22,12 M2,16 L12,21 22,16",
            "home" => "M3,10 L12,3 21,10 V20 H15 V14 H9 V20 H3 Z",
            "fire" => "M13,2 C15,9 7,9 9,13 Q5,12 5,9 C-1,22 16,26 20,16 Q23,8 13,2 Z M10,21 Q7,18 13,13 Q17,18 14,21",
            "shuffle" => "M3,6 H6 C12,6 12,18 18,18 H21 M18,15 L21,18 18,21 M3,18 H6 Q8,18 10,15 M14,9 Q16,6 18,6 H21 M18,3 L21,6 18,9",
            "save" => "M6,3 H18 V21 L12,17 6,21 Z",
            "bookmark" => "M4,3 H20 V21 H4 Z M10,3 V14 L13,11 16,14 V3",
            "heart" => "M12,21 L4,13 C-2,7 6,0 12,6 C18,0 26,7 20,13 Z",
            "pulse" => "M2,12 H7 L10,4 14,20 17,12 H22",
            "time" => "M3,10 A9,9 0 1 1 4,17 M3,5 V10 H8 M12,7 V12 L16,14",
            "download" => "M12,3 V15 M7,10 L12,15 17,10 M3,15 V20 H21 V15",
            "gear" => "M10,2 H14 L15,5 18,5 20.5,9 19,12 20.5,15 18,19 15,19 14,22 10,22 9,19 6,19 3.5,15 5,12 3.5,9 6,5 9,5 Z M15.5,12 A3.5,3.5 0 1 1 8.5,12 A3.5,3.5 0 1 1 15.5,12",
            "search" => "M17,10 A7,7 0 1 1 3,10 A7,7 0 1 1 17,10 M15,15 L21,21",
            "left" => "M15,5 L8,12 15,19",
            "right" => "M9,5 L16,12 9,19",
            "back" => "M20,12 H4 M11,5 L4,12 11,19",
            "forward" => "M4,12 H20 M13,5 L20,12 13,19",
            "reload" => "M20,10 A8.5,8.5 0 1 0 19,17 M20,4 V10 H14",
            "plus" => "M4,12 H20 M12,4 V20",
            "minus" => "M4,12 H20",
            "close" => "M5,5 L19,19 M5,19 L19,5",
            "grid" => "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
            "list" => "M4,5 H5 M4,12 H5 M4,19 H5 M9,5 H21 M9,12 H21 M9,19 H21",
            "filter" => "M3,6 H8 M12,6 H21 M3,17 H13 M17,17 H21 M8,3 V9 H12 V3 Z M13,14 V20 H17 V14 Z",
            "down" => "M6,9 L12,15 18,9",
            "up" => "M6,15 L12,9 18,15",
            "check" => "M4,12 L10,18 20,6",
            "more" => "M4,12 H5 M11,12 H12 M18,12 H19",
            "user" => "M16,8 A4,4 0 1 1 8,8 A4,4 0 1 1 16,8 M4,21 C4,13 20,13 20,21",
            "book" => "M12,6 Q7,3 2,5 V19 Q7,17 12,20 Q17,17 22,19 V5 Q17,3 12,6 V20",
            "single" => "M5,3 H19 V21 H5 Z",
            "spread" => "M2,4 H22 V20 H2 Z M12,4 V20",
            "strip" => "M5,2 H19 V10 H5 Z M5,14 H19 V22 H5 Z",
            "full" => "M3,9 V3 H9 M15,3 H21 V9 M3,15 V21 H9 M15,21 H21 V15",
            "exit" => "M3,9 H9 V3 M15,3 V9 H21 M3,15 H9 V21 M15,21 V15 H21",
            "copy" => "M8,8 H20 V21 H8 Z M4,16 V3 H16",
            "link" => "M9,15 L15,9 M8,11 L4,15 A4,4 0 0 0 10,21 L14,17 M10,7 L14,3 A4,4 0 0 1 20,9 L16,13",
            "folder" => "M2,5 H9 L12,8 H22 V20 H2 Z",
            "delete" => "M3,6 H21 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17",
            "cloud" => "M7,18 H18 A4,4 0 0 0 18,10 A6,6 0 0 0 6,10 A4,4 0 0 0 7,18",
            "offline" => "M3,3 L21,21 M6,10 A4,4 0 0 0 7,18 H13 M10,6 A6,6 0 0 1 18,10 A4,4 0 0 1 21,16",
            "grip" => "M6,7 H18 M6,12 H18 M6,17 H18",
            "sort" => "M3,6 H21 M3,12 H16 M3,18 H10",
            "image" => "M3,4 H21 V20 H3 Z M3,17 L9,11 15,17 18,14 21,17 M16,8 H17",
            "menu" => "M3,5 H21 V19 H3 Z M9,5 V19",
            "chat" => "M4,4 H20 V17 H11 L5,21 V17 H4 Z M8,9 H16 M8,13 H13",
            "key" => "M12,9 A5,5 0 1 0 10,13 L18,21 22,17 19,14 17,16 14,13 16,11 13,8 Z",
            _ => "M12,3 A9,9 0 1 0 12.01,3 M12,7 V13 M12,17 V17.3"
        };
        var path = new Shape
        {
            Data = Geometry.Parse(d),
            Stroke = Paint(color),
            StrokeThickness = name == "more" ? 3.5 : 1.85,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 24,
            Height = 24
        };
        return new Viewbox { Width = size, Height = size, Child = path, VerticalAlignment = VerticalAlignment.Center };
    }
    public static Button Control(object content, Action? action = null, string? help = null)
    {
        var button = new Button { Content = content, ToolTip = help, VerticalAlignment = VerticalAlignment.Center };
        if (help != null) AutomationProperties.SetName(button, help);
        if (action != null) button.Click += (_, _) => action();
        return button;
    }
    public static Button Tool(string icon, string help, Action? run = null, string color = Muted, double size = 18)
    {
        var button = Control(Icon(icon, color, size), run, help);
        button.Padding = new(0); button.Width = 34; button.Height = 34; return button;
    }
    public static Button ActionButton(string title, Action? run = null, string icon = "", bool main = false, bool active = false, bool outline = false)
    {
        var row = Row();
        string c = main ? White : active ? Primary : Ink;
        var glyph = icon != "" ? row.Put(Icon(icon, c, 16).Gap(right: 7)) : null;
        row.Put(Label(title, 13, c, main || active));
        var b = Control(row, run);
        AutomationProperties.SetName(b, title);
        b.Background = Paint(main ? Brand : active ? Tint : Surface);
        b.BorderBrush = Paint(outline ? Line : main ? Brand : active ? Tint : Surface);
        b.BorderThickness = new(outline ? 1 : 0);
        b.Padding = new(13, 7, 13, 7);
        if (glyph != null) Motion.OnHover(b,glyph);
        return b;
    }
    internal static void StyleMenu(ContextMenu menu, FrameworkElement? owner)
    {
        if (SystemParameters.HighContrast || owner?.TryFindResource("CommandsPanel") is not ControlTemplate template) return;
        menu.Template = template;
        menu.Background = Paint(Surface);
        menu.BorderBrush = Paint(Line);
        menu.FontFamily = Design.Sans;
        menu.FontSize = 13;
        menu.MaxHeight = Math.Max(170,SystemParameters.WorkArea.Height*.85);
        menu.MinWidth = Math.Max(164, menu.MinWidth);
        menu.Padding = new(5);
        menu.Resources["CommandRadius"] = new CornerRadius(Math.Min(11,Design.Current.Radius));
        menu.Resources["CommandAccent"] = Paint(Primary);
        menu.Resources["CommandHover"] = Paint(Tint);
        menu.Resources["CommandInk"] = Paint(Ink);
        menu.Resources["CommandEdge"] = Paint(Line);
        menu.Resources[typeof(MenuItem)] = owner.FindResource("ShelfCommand");
        menu.Resources[typeof(Separator)] = owner.FindResource("CommandRule");
        menu.Opened += (_,_)=> Motion.Fade(menu,.65);
    }
    public static void Menu(Button target, IEnumerable<(string Name, Action Action, bool Selected)> items)
    {
        ContextMenu menu = new() { PlacementTarget = target, Placement = PlacementMode.Bottom, MinWidth = 154, FontSize = 14, Padding = new(4) };
        StyleMenu(menu,target);
        foreach (var (title, run, active) in items)
        {
            var item = new MenuItem { Header = title, Padding = new(10, 7, 13, 7), IsChecked = active };
            item.Click += (_, _) => run(); menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }
    public static string Count(int n) => n >= 10000 ? $"{n / 10000.0:0.#}万" : n.ToString("N0");
    public static ScrollViewer Scroll(UIElement element) => new() { Content = element, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, CanContentScroll = false };
    public static T ClipCorners<T>(this T e, double radius) where T : FrameworkElement
    {
        e.SizeChanged += (_, a) => e.Clip = new RectangleGeometry(new Rect(a.NewSize), radius, radius);
        return e;
    }
}
