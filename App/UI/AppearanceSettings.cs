using System.Windows.Automation;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    Action? refreshAppearance;

    SettingsIndex? settingsDirectory;
    internal void OpenAppearance() => OpenSettingsTo("主题外观");
    internal void OpenAccountSettings() => OpenSettingsTo("官网账号");
    void OpenSettingsTo(string section)
    {
        if (Route.Area == Area.Settings && settingsDirectory != null)
            settingsDirectory.JumpTo(section);
        else Go(new(Area.Settings),section:section);
    }

    void ApplyDesignChrome()
    {
        var id = Design.StyleId;
        var p = Design.Palette;
        int radius = Design.Current.Radius;
        Resources["ButtonRadius"] = new CornerRadius(radius);
        Resources["InputRadius"] = new CornerRadius(id == Design.Classic ? 6 : radius);
        Resources["CanvasBrush"] = Design.Canvas;
        Resources["ChromeBar"] = id is Design.Classic or Design.Inkline ? Design.Solid(p.Surface) :
            Design.Wash(p.Surface, p.Sidebar, 8);
        Resources["Side"] = Design.Rail;
        Resources["HeadingFace"] = Design.Heading;
        Resources["DetailFill"] = Design.Wash(p.Surface,p.Fill,15);
        if(id==Design.Night && started && tabs.Count>0 && Route.IsList)Resources["NightPanorama"]=Scenes.Backdrop(id,IsDark);
        else Resources.Remove("NightPanorama");
        Resources["PaperStage"] = Scenes.Screen(IsDark);
        Resources["ComicField"] = Design.Solid(IsDark?"#792C50":"#FFDA40");
        Resources["PrintOpacity"] = IsDark ? .36 : .52;
        Resources["SheetEdge"] = Design.Wash(IsDark ? "#69B2E3FD" : "#FFFFFFFF","#45FFFFFF",75);
        Resources["SheetFill"] = IsDark ? Design.Wash("#ED0D2635","#DC102737",88) : Design.Wash("#E7F9FFFF","#C9E5F8FF",72);
        Resources["SectionRadius"] = new CornerRadius(id == Design.Classic ? 12 : radius);
        if (!started || tabs.Count == 0 || Route.Area != Area.Reader) SetReaderChrome(false, false);
        if (started && tabs.Count > 0) ApplyShellLayout();
        Resources["ReaderAccent"] = Design.Solid(id == Design.Classic ? "#EC5275" : Design.Current.Dark.Glint);
        SearchBorder.CornerRadius = new(id switch
        {
            Design.Paper => 1, Design.Sea => 20, Design.Inkline => 0, Design.Night => 20, _ => 12
        });
        Message.CornerRadius = new(id == Design.Classic ? 9 : radius);
        refreshAppearance?.Invoke();
        settingsDirectory?.Restyle();
    }

    void AppearanceSettings(Panel panel, SettingsIndex directory)
    {
        var db = Desk.Books;
        var actions = new List<Action>();
        void Change(Func<bool> save, FrameworkElement target)
        {
            if (!save()) return;
            Refresh();
            Motion.Pop(target);
        }
        var top=panel.Put(Columns(-1,0).Gap(bottom:11));
        var status=top.Put(Label("",13,Ink,true,true).Gap(right:10));
        var home=top.Put(ActionButton("查看首页",()=>Go(new(Area.Latest)),"right",outline:true),1);
        AutomationProperties.SetName(home,"查看首页");
        home.ToolTip="打开最新上架，查看当前主题的布局和动效";
        actions.Add(()=>status.Text=Design.Current.Name+"   /   "+Design.Current.Caption);
        var samples = panel.Put(new UniformGrid { Columns = 3, Margin = new(-5,-5,-5,0) });
        samples.SizeChanged+=(_,_)=>samples.Columns=samples.ActualWidth<620?2:3;
        for (int i = 0; i < Design.Styles.Length; i++)
        {
            int id = i;
            var look = Design.Styles[id];
            var face = new StackPanel();
            var illustration = face.Put(new Border { Height=132 });
            var line = face.Put(Columns(-1,0).Gap(7,5,7,0));
            var words = line.Put(new StackPanel());
            words.Put(Label(look.Name, 15, Ink, true));
            words.Put(Label(look.Caption, 12, Muted));
            var check = line.Put(Box(Icon("check", White, 13), Brand, 11, 4), 1);
            check.VerticalAlignment = VerticalAlignment.Center;
            var button = samples.Put(Control(face, null, "主题 · " + look.Name).Gap(5,5,5,5));
            button.ToolTip = look.Name + " · " + look.Caption;
            button.Padding = new(5,5,5,7);
            button.BorderThickness = new(2);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Click += (_,_) => Change(() => Desk.ChooseAppearance(appearance:id), check);
            directory.Index(look.Name + "主题", look.Caption + (id == Design.Sea ? " 液态玻璃" : ""), button);
            bool? lastDark = null;
            actions.Add(() =>
            {
                bool active = db.Appearance == id;
                if (lastDark != IsDark)
                {
                    illustration.Child = Scenes.Sample(id, IsDark);
                    lastDark = IsDark;
                }
                button.Background = Paint(active ? Tint : Surface);
                button.BorderBrush = Paint(active ? Primary : Line);
                check.Visibility = active ? Visibility.Visible : Visibility.Hidden;
                AutomationProperties.SetItemStatus(button, active ? "当前主题" : "可选择");
            });
        }

        void Choice(string heading, string hint, (string Name,int Value)[] choices, Func<int> selected, Func<int,bool> save)
        {
            panel.Put(Rule().Gap(0,13,0,13));
            var row = panel.Put(Columns(-1,0));
            var description = row.Put(new StackPanel { VerticalAlignment=VerticalAlignment.Center }.Gap(right:12));
            description.Put(Label(heading,14,Ink,true));
            description.Put(Label(hint,12,Muted,false,true).Gap(top:2));
            var parts = Row();
            row.Put(Box(parts,Pale,11,3),1).VerticalAlignment = VerticalAlignment.Center;
            directory.Index(heading, hint + " " + string.Join(" ", choices.Select(v => v.Name)), row);
            foreach (var (name,value) in choices)
            {
                var label = Label(name,13,Muted,true);
                var option = parts.Put(Control(label,null,heading+" · "+name));
                option.Padding = new(12,5,12,5);
                option.Click += (_,_) => Change(() => save(value), label);
                actions.Add(() =>
                {
                    bool active = selected() == value;
                    option.Background = active ? Paint(Surface) : Brushes.Transparent;
                    label.Foreground = Paint(active ? Primary : Muted);
                    if (active) row.Tag = option;
                    AutomationProperties.SetItemStatus(option,active ? "已选" : "未选");
                });
            }
        }

        Choice("明暗模式", "窗口图标和托盘图标随明暗模式切换。",
            [("浅色",1),("深色",0),("跟随系统",2)], () => db.Theme, v => Desk.ChooseAppearance(theme:v));

        panel.Put(Rule().Gap(0,13,0,13));
        var sizes=panel.Put(Columns(-1,0));
        var sizeInfo=sizes.Put(new StackPanel().Gap(right:12));
        sizeInfo.Put(Label("封面大小",14,Ink,true));
        sizeInfo.Put(Label("在首页和书架上按住 Ctrl 滚动鼠标，按 Ctrl + 0 恢复标准。",12,Muted,false,true).Gap(top:2));
        var adjust=new CoverTools(this,_=>{},settings:true);
        sizes.Put(adjust.Root,1);
        directory.Index("封面大小","封面尺寸 缩略图 网格 列数 列表 密度 迷你 较小 标准 较大 特大",sizes);
        actions.Add(adjust.Repaint);

        void Refresh()
        {
            foreach (var action in actions) action();
        }
        refreshAppearance = Refresh;
        Refresh();
    }
}
