using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    static void DetailsBackdrop(Grid main)
    {
        int id=Design.StyleId;
        double radius = id is Design.Paper or Design.Inkline?0:Design.Current.Radius+5;
        var backdrop=main.Put(new Grid { IsHitTestVisible=false }.Gap(-15,-10,-13,-6)).ClipCorners(radius);
        Grid.SetColumnSpan(backdrop,3);
        Grid.SetRowSpan(backdrop,2);
        var tint = backdrop.Put(new Border
        {
            CornerRadius = new(radius),
            BorderThickness = id switch {Design.Paper=>new(0,2,0,1),Design.Inkline=>new(1),_=>new(1)},
            BorderBrush = id==Design.Paper?Paint(Ink):Design.Glass ? Design.Wash("#E9FFFFFF","#5EA6C8D6",70) : Paint(Line)
        });
        tint.SetResourceReference(Border.BackgroundProperty,id switch
        {
            Design.Paper=>"CanvasBrush",Design.Inkline=>"Paper",Design.Sea=>"SheetFill",_=>"DetailFill"
        });
        if (id is Design.Night or Design.Aurora or Design.Paper)
        {
            var layer=backdrop.Put(new Border
            {
                Background=Scenes.Backdrop(id,IsDark),
                Opacity=id==Design.Night?.8:id==Design.Paper?.31:.15,
                OpacityMask=Design.Wash("#00FFFFFF","#FFFFFFFF"),
                CornerRadius=tint.CornerRadius,
                Margin=new(0,2,0,1)
            });
            var mask=new LinearGradientBrush(Colors.Transparent,Colors.White,0);
            mask.GradientStops.Add(new(Colors.Transparent,id==Design.Night?.53:.24));
            layer.OpacityMask=mask;
        }
        main.Margin = new(0,12,0,12);
    }

    static void ComposeDetail(Grid main,Button cover,StackPanel info,StackPanel tags,TextBlock title,
        WrapPanel labels,StackPanel meta,WrapPanel actions)
    {
        int id=Design.StyleId;
        bool paper=id==Design.Paper, night=id==Design.Night, sea=id==Design.Sea,
            neon=id==Design.Aurora, ink=id==Design.Inkline;
        main.RowDefinitions.Add(new(){Height=GridLength.Auto});
        main.RowDefinitions.Add(new(){Height=GridLength.Auto});
        main.ColumnDefinitions.Add(new(){Width=new(0)});
        Grid.SetRowSpan(cover,2);
        Grid.SetRow(tags,1);
        if(id==Design.Classic)
        {
            tags.Margin=new(info.Margin.Left,0,0,0);
            return;
        }
        title.FontFamily=Design.Heading;
        title.FontWeight=FontWeights.Bold;
        if(paper || ink)
        {
            info.Children.Remove(labels);
            info.Children.Insert(info.Children.IndexOf(meta),labels);
            labels.Margin=new(0,13,0,1);
            meta.Margin=new(0,6,0,13);
            if(ink)title.FontFamily=Design.Sans;
        }
        if (night)
        {
            var screen=new LinearGradientBrush(Design.Color(IsDark?"#FF152139":"#FFFBFCFF"),Design.Color(IsDark?"#5B152139":"#79FBFCFF"),0);
            screen.GradientStops.Add(new(Design.Color(IsDark?"#F3152139":"#F3FBFCFF"),.55));
            var shade=new Border {Background=screen,IsHitTestVisible=false,Margin=new(-13,-8,-12,-5),CornerRadius=new(13)};
            Grid.SetColumnSpan(shade,3);Grid.SetRowSpan(shade,2);main.Children.Insert(1,shade);
            title.MaxWidth=645;title.HorizontalAlignment=HorizontalAlignment.Left;
            foreach (var b in actions.Children.OfType<Button>())b.Padding=new(16,9,16,9);
        }
        if(sea||paper||neon)
        {
            cover.Background=Paint(Surface);
            cover.Padding=new(sea?8:paper?5:6);
            cover.BorderBrush=Paint(Line);
            cover.BorderThickness=new(1);
            if ((RenderCapability.Tier>>16)>=2 && !SystemParameters.HighContrast)
                cover.Effect=new System.Windows.Media.Effects.DropShadowEffect
                {Color=Design.Color("#182237"),Opacity=sea?.20:.14,BlurRadius=sea?18:10,ShadowDepth=4};
        }
        if(neon || ink)foreach(var row in tags.Children.OfType<Grid>())
        {
            row.Margin=new(0,0,0,5);
            var line=row.Put(Rule());Grid.SetColumnSpan(line,2);line.VerticalAlignment=VerticalAlignment.Bottom;line.Opacity=.85;
        }
        if(ink)
        {
            var rule=main.Put(new Border{Width=1,HorizontalAlignment=HorizontalAlignment.Right,Background=Paint(Line),IsHitTestVisible=false}.Gap(0,-10,0,-5));
            Grid.SetRowSpan(rule,2);
        }
        int capacity=-1;
        void Arrange()
        {
            int next=main.ActualWidth<790?0:main.ActualWidth<980?1:2;
            if(next==capacity)return;
            capacity=next;bool narrow=capacity==0;
            bool split=(neon||ink) && capacity>=2 && tags.Children.Count>0;
            bool reversed=paper || sea || split && neon;
            double width=narrow?161:paper?252:night?249:sea?240:ink?190:215;
            main.ColumnDefinitions[0].Width=reversed ? new(1,GridUnitType.Star) : new(width);
            main.ColumnDefinitions[1].Width=!reversed ? new(1,GridUnitType.Star) : new(width);
            main.ColumnDefinitions[2].Width=split?new(307):new(0);
            Grid.SetColumn(cover,reversed?1:0);
            Grid.SetColumn(info,reversed?0:1);
            Grid.SetColumn(tags,split?2:reversed?0:1);
            Grid.SetRowSpan(info,split?2:1);
            Grid.SetRow(tags,split?0:1);Grid.SetRowSpan(tags,split?2:1);
            info.VerticalAlignment=split?VerticalAlignment.Center:VerticalAlignment.Top;
            double gap=narrow?18:paper?37:27;
            info.Margin=new(reversed?0:gap,paper||sea||night?7:0,reversed?gap:0,0);
            tags.Margin=split?new(gap,5,0,0):new(info.Margin.Left,0,info.Margin.Right,0);
            if(ink) cover.Margin=new(0,0,13,0);
            cover.Height=Math.Floor((width-(ink?13:0))*1.38);
            title.FontSize=narrow?20:paper?33:night?32:ink?21:26;
            title.LineHeight=Math.Ceiling(title.FontSize*1.36);
        }
        main.SizeChanged+=(_,_)=>Arrange();
        Arrange();
    }

    static double CoverRadius => Design.StyleId switch
    {
        Design.Paper => 1, Design.Night => 10, Design.Sea => 15,
        Design.Aurora => 12, Design.Inkline => 2, _ => 8
    };

    static void FrameCover(Button target, Grid art)
    {
        if (Design.StyleId == Design.Classic) return;
        double radius = CoverRadius;
        art.ClipCorners(radius);
        Border Trim(Brush brush, Thickness line) => art.Put(new Border
        {
            IsHitTestVisible = false, CornerRadius = new(radius),
            BorderBrush = brush, BorderThickness = line
        });
        switch (Design.StyleId)
        {
            case Design.Paper:
                Trim(Paint(Ink),new(1.5));
                Motion.Fold(target,art);
                break;
            case Design.Night:
                Trim(Design.Wash("#2FFFFFFF","#384D7295",77),new(1));
                break;
            case Design.Sea:
                Trim(Design.Wash("#F4FFFFFF","#5591CBE2",70),new(1.5));
                break;
            case Design.Aurora:
                Trim(Design.Wash("#63BE9AFA","#6F66E5D1",60),new(1.4));
                break;
            case Design.Inkline:
                Trim(Paint(Line),new(1));
                break;
        }
        if (Design.Strength < 2) return;
        if (Design.StyleId is Design.Sea or Design.Night) Motion.Glare(target,art,radius);
        if (Design.Glass || Design.Strength == 3)
            Motion.Spotlight(target,art,102,Design.Glass ? "#48FFFFFF" : "#396CFFF7");

        var highlight = Trim(Design.StyleId == Design.Aurora ?
            Design.Wash("#C997FA","#6FFFD7",25) : Paint(Primary), new(2));
        highlight.Opacity = 0;
        void Change(bool enabled)
        {
            double old = highlight.Opacity;
            highlight.Opacity = enabled ? 1 : 0;
            highlight.BeginAnimation(OpacityProperty, Design.Strength < 2 ? null : Motion.Tween(old,highlight.Opacity,145));
        }
        target.MouseEnter += (_,_) => Change(true);
        target.MouseLeave += (_,_) => Change(target.IsKeyboardFocused);
        target.IsKeyboardFocusedChanged += (_,_) => Change(target.IsKeyboardFocused || target.IsMouseOver);
    }

    static void TileFrame(Button hit,Grid layout,Grid cover,StackPanel info,TextBlock title,bool list)
    {
        int id=Design.StyleId;
        if(id==Design.Classic)return;
        FrameCover(hit,cover);
        if(id==Design.Inkline)
        {
            hit.BorderBrush=Paint(Line); hit.BorderThickness=new(0,0,list?0:1,1);
            hit.Background=Paint(Surface);
            return;
        }
        if(id==Design.Paper)
        {
            title.FontFamily=Design.Display;
            title.FontWeight=FontWeights.Bold;
            hit.BorderBrush=Paint(Line);hit.BorderThickness=new(0,0,0,1);
            if(!list)
            {
                info.Margin=new(15,0,9,0);
            }
            return;
        }
        if(id==Design.Sea)
        {
            hit.Background=Design.Wash(IsDark?"#EF13394D":"#F8FFFFFF",IsDark?"#D3112C40":"#DCEBFAFF",72);
            hit.BorderBrush=Design.Wash(IsDark?"#90F6FFFF":"#FFFFFFFF",IsDark?"#674C8897":"#9DFFFFFF",35);
            hit.BorderThickness=new(1.25);
        }
        if(id==Design.Aurora)
        {
            bool large=layout.ColumnDefinitions.Count==2;
            hit.Background=large ? Design.Wash(IsDark?"#342455":"#E6D6FF", IsDark?"#1B4047":"#CDFCF4",48) : Paint(Pale);
            hit.BorderBrush=large ? Paint(Primary) : Paint(Line);
            hit.BorderThickness=new(1);
            if (!list && large)
            {
                var marker=layout.Put(new Border {Height=5,Width=36,CornerRadius=new(3),IsHitTestVisible=false,
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
                    Background=Design.Wash("#9560F6","#18CBB7"), Margin=new(14,18,0,0)},1);
            }
        }
        if (list && id==Design.Night)
            hit.Background=Design.Wash(Design.Palette.Surface,Design.Palette.Fill,24);
    }

}
