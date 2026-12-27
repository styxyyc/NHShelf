using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

// Stable ids are persisted with the library. Never infer an appearance from a
// light/dark choice, a reading mode, or a user's grid/cover size.
internal static class Design
{
    internal const int Classic = 0, Paper = 1, Night = 2, Sea = 3, Aurora = 4, Inkline = 5;
    internal sealed record Colors(string Ground, string Surface, string Sidebar, string Fill,
        string Edge, string Ink, string Subtle, string Quiet, string Primary, string Brand, string Tint, string Glint);

    internal sealed record Style(string Name, string Caption, int Radius, int Strength, Colors Light, Colors Dark)
    {
        internal Colors For(bool dark) => dark ? Dark : Light;
    }

    internal static readonly Style[] Styles =
    [
        new("经典", "原版布局 · 轻反馈", 7, 1,
            new("#FFFFFF","#FFFFFF","#F8F9FB","#F5F6F9","#E5E8EF","#20232E","#687185","#80889A","#D72C53","#D72C53","#FDECF0","#FFB6CA"),
            new("#161922","#161922","#1C202B","#252A36","#343A49","#F0F2F7","#B0BACD","#9FA9BF","#FF809C","#D72C53","#432532","#FFB6CA")),
        new("漫刊", "分镜横幅 · 横排书单", 3, 1,
            new("#FFFBF2","#FFFFFF","#FFF7DE","#FFF2C4","#D2C9B7","#1C1B23","#53505A","#66616B","#BB213D","#C92246","#FFDF55","#FFE051"),
            new("#19181D","#24232A","#262329","#333036","#59515B","#FFF8E9","#D4CDD7","#C6BCC4","#FFE15F","#BB1F44","#523144","#FFDE47")),
        new("夜航", "影院边栏 · 海报墙", 9, 2,
            new("#F2F5FC","#FBFCFF","#E5ECF9","#EBF0FA","#CED9EB","#172946","#50637E","#60728C","#3059A8","#315FB3","#D9E6FF","#EDA059"),
            new("#0E1729","#152139","#111D33","#1D2C48","#30425F","#F1F6FF","#B7C7DF","#9AACC8","#FDC486","#345FA9","#363443","#FBB477")),
        new("海雾", "液态玻璃 · 悬浮底栏", 18, 2,
            new("#E8F5FA","#F9FEFF","#D8ECF4","#E4F2F6","#BEDAE3","#123746","#446671","#55717B","#00687C","#007488","#CFEDF2","#69DFDB"),
            new("#0B202C","#102D3D","#143344","#1A3A4A","#2E5363","#EEFDFE","#ADD3DB","#95B7C6","#77E7E4","#007284","#164A55","#68E2E3")),
        new("极光", "右侧导航 · 整齐网格", 13, 3,
            new("#F5F3FF","#FDFBFF","#EBE7FC","#EEEAFB","#DCD4F3","#291E45","#655981","#70658B","#6440C8","#6942D6","#E6DFFC","#26C3B2"),
            new("#161127","#211A37","#1D1732","#2D2445","#453956","#F6F2FF","#C7BCE1","#AF9ECF","#C2A0FF","#7042D7","#402E6B","#68F1D1")),
        new("墨线", "双栏索引 · 作品检视", 1, 0,
            new("#FCFCFA","#FFFFFF","#F2F2EF","#F0F0EC","#C9CAC5","#151614","#444642","#565953","#B52E15","#B73119","#FCE6DD","#FF856D"),
            new("#111210","#191A18","#151614","#252622","#474A44","#FFFFFF","#CDCFCA","#AFB2AA","#FF9678","#B73119","#48271F","#FF9865"))
    ];

    internal static int StyleId { get; private set; }
    internal static Style Current => Styles[StyleId];
    internal static Colors Palette => Current.For(IsDark);
    internal static bool Scenic => StyleId is Paper or Night or Sea or Aurora;
    internal static bool Glass => StyleId == Sea;
    internal static int Valid(int id) => (uint)id < (uint)Styles.Length ? id : Classic;
    internal static int ValidMotion(int mode) => mode is >= 0 and <= 3 ? mode : 0;

    internal static void Configure(int id) => StyleId=Valid(id);

    internal static int Strength => !SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast
        ? 0 : Current.Strength;

    // Keep pure white lettering over photographs and saturated buttons fixed.
    // Error, success and warning colors retain their original semantic mapping.
    internal static string? Substitute(string key)
    {
        if (StyleId == Classic) return null;
        var p = Palette;
        return key switch
        {
            Elements.Surface => p.Surface, Elements.Ink => p.Ink, Muted => p.Subtle,
            Quiet => p.Quiet, Primary => p.Primary, Brand => p.Brand, Tint => p.Tint,
            Line => p.Edge, Pale => p.Fill, "#F8F9FB" => p.Sidebar,
            "#E9ECF2" or "#EFF1F5" or "#EDF0F5" => p.Fill,
            "#F7FFFFFF" => "#F5" + p.Surface[1..],
            _ => null
        };
    }

    internal static Color Color(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    internal static SolidColorBrush Solid(string hex)
    {
        var b = new SolidColorBrush(Color(hex));
        b.Freeze();
        return b;
    }

    internal static LinearGradientBrush Wash(string a, string b, double angle = 0)
    {
        var brush = new LinearGradientBrush(Color(a), Color(b), angle);
        brush.Freeze();
        return brush;
    }

    internal static Brush Canvas => StyleId is Classic or Inkline ? Solid(Palette.Ground) :
        Wash(Palette.Ground, Palette.Surface, 78);
    internal static Brush Rail => StyleId switch
    {
        Classic or Inkline => Solid(Palette.Sidebar),
        Sea => Wash(Palette.Surface, Palette.Sidebar, 68),
        Aurora => Wash(Palette.Sidebar, IsDark ? "#102D34" : "#E1F6F3", 78),
        _ => Wash(Palette.Sidebar, Palette.Ground, 84)
    };

    internal static Brush Selected()
    {
        var p = Palette;
        if (StyleId == Classic) return Paint(Tint);
        if (StyleId == Sea) return Wash(IsDark ? "#255464" : "#FCFFFF", p.Tint, 72);
        if (StyleId == Aurora) return Wash(p.Tint, IsDark ? "#233D47" : "#CBF5F0", 22);
        if (StyleId == Night) return Wash(p.Tint, p.Fill, 15);
        return Solid(p.Tint);
    }

    // Chrome stays dark against artwork even for light desktop palettes.
    internal static Brush ReaderBar => StyleId switch
    {
        Paper => Solid("#211F27"),
        Night => Wash("#13233F","#162F4E",15),
        Sea => Wash("#10364A","#1A4658",22),
        Aurora => Wash("#251942","#163949",5),
        Inkline => Solid("#181C23"),
        _ => Paint("#20232C")
    };
    internal static Brush ReaderActive => StyleId switch
    {
        Paper => Solid("#97314B"),
        Night => Solid("#465373"),
        Sea => Solid("#256175"),
        Aurora => Wash("#6446AA","#196469",15),
        Inkline => Solid("#2B4F74"),
        _ => Paint("#424855")
    };

    internal static readonly FontFamily Sans = new("Microsoft YaHei UI, Segoe UI");
    internal static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Microsoft YaHei UI");
    internal static readonly FontFamily Display = new("Segoe UI Black, Microsoft YaHei UI");
    internal static FontFamily Heading => StyleId switch { Paper or Aurora => Display, Inkline => Mono, _ => Sans };
    internal static double BarHeight => StyleId switch
    {
        Paper => 62, Night => 57, Sea => 62, Aurora => 62, Inkline => 48, _ => 60
    };
    internal static bool HorizontalNav => StyleId is Paper or Sea;
}
