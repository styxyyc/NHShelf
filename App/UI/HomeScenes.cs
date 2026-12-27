using System.Windows.Automation;

using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    event Action<string,BitmapSource>? coverDecoded;

    static Border GlassSheet()
    {
        var sheet = new Border
        {
            CornerRadius = new(20), BorderThickness = new(1.3), Margin = new(-13,0,1,-2),
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        sheet.SetResourceReference(Border.BorderBrushProperty,"SheetEdge");
        sheet.SetResourceReference(Border.BackgroundProperty,"SheetFill");
        return sheet;
    }

    void ShowSeascape(bool show, bool refresh=false)
    {
        if (!refresh && show == (Seascape.Visibility == Visibility.Visible)) return;
        Seascape.Visible(show);
        if (!show)
        {
            Seascape.Background=null;
            TitleBar.SetResourceReference(Border.BackgroundProperty,"ChromeBar");
            return;
        }
        Seascape.Background = Scenes.Backdrop(Design.Sea,IsDark);
        SeaWash.Background = IsDark ? Design.Wash("#57082836","#1F102134",82) :
            Design.Wash("#20E8FFFF","#10052B30",80);
        TitleBar.Background = IsDark ? Design.Wash("#D7102739","#BD102833",15) :
            Design.Wash("#F6FFFFFF","#DAEAF8FF",15);
    }

    static void ArrangeCatalogHeader(Grid row,StackPanel head,TextBlock title,TextBlock sub,Grid footer,TextBlock range,bool small)
    {
        int design=Design.StyleId;
        if(design==Design.Classic)return;
        bool tight=design is Design.Paper or Design.Night or Design.Inkline or Design.Sea;
        row.Margin=new(0,small?7:tight?12:16,13,small?8:tight?12:16);
        title.FontFamily=Design.Heading;
        title.FontSize=design switch { Design.Paper=>23,Design.Night=>20,Design.Inkline=>17,Design.Aurora=>27,_=>24 };
        title.LineHeight=Math.Ceiling(title.FontSize*1.34);
        if(tight)
        {
            // A single-line masthead leaves space for the illustration and contact sheet.
            if (row.ColumnDefinitions[0].Width.IsStar && head.Children.Contains(title))
            {
                head.Children.Clear();
                var bar=head.Put(Columns(0,-1));
                title.MaxWidth=240;
                bar.Put(title);
                sub.Margin=new(14,3,8,0);bar.Put(sub,1);
                head.VerticalAlignment=VerticalAlignment.Center;
            }
            title.MaxWidth=small?140:290;
            footer.Margin=new(0,6,13,6);
        }
        if(design==Design.Inkline)
        {
            range.FontFamily=sub.FontFamily=Design.Mono;
            if(footer.Tag==null)
            {
                var line=footer.Put(Rule().Gap(-16,-6,-16,0));line.VerticalAlignment=VerticalAlignment.Top;
                Grid.SetColumnSpan(line,3);footer.Tag=line;
            }
        }
        if(design==Design.Aurora && row.Tag==null)
        {
            var marker=row.Put(new Border{Height=32,Width=6,CornerRadius=new(3),VerticalAlignment=VerticalAlignment.Center,
                HorizontalAlignment=HorizontalAlignment.Left,Background=Design.Wash("#8640F0","#25CAB8",90),IsHitTestVisible=false});
            row.Tag=marker;head.Margin=new(15,0,0,0);
        }
        if(design==Design.Sea)
        {
            row.Margin=new(6,small?10:21,16,small?11:17);
            footer.Margin=new(10,small?11:15,23,small?10:15);
        }
    }

    FrameworkElement? HomeHeader(Place at, Card[] cards, CancellationToken ct, bool shortWindow,bool pinned)
    {
        var history = Pref.ResumeShelf ? ResumeShelf(ct) : null;
        if (pinned || !Design.Scenic || cards.Length == 0) return history;
        Card[] picks = cards.Take(5).ToArray();
        if (at.Featured >= picks.Length) at.Featured = 0;
        bool paper = Design.StyleId == Design.Paper, sea = Design.Glass, night = Design.StyleId == Design.Night;
        bool mix=Design.StyleId==Design.Aurora;
        double height = shortWindow ? 48 : night ? history!=null?221:276 : paper ? history!=null?161:188 : history!=null?169:195;
        double gap = shortWindow ? 9 : paper?22:night?18:14;
        double radius = paper ? 0 : sea ? 21 : night?10:18;
        var header = new StackPanel { Height = height + gap + (history?.Height ?? 0) };
        bool mixList=mix && !shortWindow && picks.Length>1;
        var spread=header.Put(mixList?Columns(-71,-29):Columns(-1));
        spread.Height=height;spread.Margin=new(0,0,0,gap);
        var scene = spread.Put(new Grid
        {
            Height = height, Background = sea||paper ? Brushes.Transparent : night && !shortWindow ? Design.Solid("#0D192F") : Scenes.Backdrop(Design.StyleId, IsDark)
        }).ClipCorners(radius);
        if(paper)
        {
            var mask=new LinearGradientBrush(Colors.Transparent,Colors.White,0);
            mask.GradientStops.Add(new GradientStop(Colors.Transparent,.25));
            mask.GradientStops.Add(new GradientStop(Colors.White,.68));
            scene.Put(new Border{Background=Paint(Pale),IsHitTestVisible=false});
            var pop=scene.Put(new Border{ RenderTransformOrigin=new(1,.5),IsHitTestVisible=false });
            pop.SetResourceReference(Border.BackgroundProperty,"ComicField");
            var splash=new TransformGroup();
            splash.Children.Add(new ScaleTransform(.64,1));splash.Children.Add(new SkewTransform(-16,0));
            splash.Children.Add(new TranslateTransform(34,0));pop.RenderTransform=splash;
            var stamp=scene.Put(new Border {OpacityMask=mask,IsHitTestVisible=false});
            stamp.SetResourceReference(Border.BackgroundProperty,"PaperStage");
            stamp.SetResourceReference(OpacityProperty,"PrintOpacity");
            scene.Put(new Border {BorderBrush=Paint(Ink),BorderThickness=new(0,2,0,2),IsHitTestVisible=false});
        }
        AutomationProperties.SetName(scene, "首页横幅");
        Border? panorama=null;
        if (night && !shortWindow)
        {
            Resources["NightPanorama"]=Scenes.Backdrop(Design.Night,IsDark);
            // Bound the panoramic crop on ultrawide displays. The left edge
            // feathers into the title scrim without stretching the source photo.
            var veil = new LinearGradientBrush(Colors.Transparent,Colors.White,0);
            veil.GradientStops.Add(new GradientStop(Colors.White,.31));
            veil.Freeze();
            panorama=scene.Put(new Border
            {
                Width=height*3.8, OpacityMask=veil, IsHitTestVisible=false,HorizontalAlignment=HorizontalAlignment.Right
            });
            panorama.SetResourceReference(Border.BackgroundProperty,"NightPanorama");
            scene.SizeChanged+=(_,e)=>panorama.Width=Math.Min(height*3.95,e.NewSize.Width);
        }
        if (night)
        {
            var scrim=new LinearGradientBrush(Design.Color("#F40B172F"),Design.Color("#14091933"),0);
            scrim.GradientStops.Add(new(Design.Color("#D510213F"),.24));
            scrim.GradientStops.Add(new(Design.Color("#220D2038"),.58));
            scene.Put(new Border { Background=scrim, IsHitTestVisible = false });
            scene.Put(new Border { Background = Design.Wash("#00091933","#7A061024",90), IsHitTestVisible = false });
        }
        if (Design.StyleId == Design.Aurora)
        {
            Scenes.Aurora(scene);
            Motion.Spotlight(scene, scene, 265, "#5059FFDF");
        }
        var row = scene.Put(shortWindow ? Columns(-1,0) : paper ? Columns(-46,-54) :
            mix ? Columns(-61,-39) : Columns(-54,-46));
        var content = row.Put(new Grid().Gap(0,sea && !shortWindow ? 8 : 0,shortWindow ? 119 : 0,sea && !shortWindow ? 8 : 0));
        if (sea) Frost(content,Seascape,shortWindow ? 17 : 22);
        var stack = content.Put(new StackPanel { VerticalAlignment=VerticalAlignment.Center }
            .Gap(sea ? 21 : shortWindow ? 23 : night?39:mix?24:27,0,sea ? 20 : 10));
        string titleColor = sea || paper ? Ink : White;
        string secondary = sea || paper ? Primary : night ? "#FFCD93" : "#AAFFED";
        if(!shortWindow && night)
        {
            var line=stack.Put(Row().Gap(bottom:8));
            line.Put(new Border{ Width=27, Height=2, Background=Design.Solid("#FFC684") });
            line.Put(Label("焦 点 推 荐",13,secondary,true).Gap(11));
        }
        var meta = Label("",12,secondary,true);
        if(!night)stack.Put(meta);
        var title = stack.Put(Label("", shortWindow ? 21 : paper ? 31 : night?36:mix?27:25,titleColor,true,!shortWindow)
            .Gap(0,shortWindow?2:night?0:6,0,shortWindow?6:night?4:11));
        if(paper)
        {
            title.FontWeight=FontWeights.Black;
            meta.FontFamily=Design.Display;
            meta.FontStyle=FontStyles.Italic;
        }
        title.LineHeight=Math.Ceiling(title.FontSize*1.28);
        if(!shortWindow && history!=null && night){title.FontSize=30;title.LineHeight=37;}
        if(night)stack.Put(meta.Gap(bottom:17));
        title.MaxHeight = title.LineHeight * (shortWindow ? 1 : 2);
        var buttons = stack.Put(Row());
        Button Link(string text, string symbol, bool primary, Action action)
        {
            var label = Row();
            string ink = primary ? paper ? White : "#102038" : titleColor;
            label.Put(Icon(symbol,ink,15).Gap(right:7));
            label.Put(Label(text=="阅读" && !shortWindow?"开始阅读":text,night && !shortWindow ? 14:13,ink,true));
            var button = buttons.Put(Control(label,action,"横幅 · "+text).Gap(right:9));
            button.Padding = night && !shortWindow ? new(20,10,20,10) : new(13,6,13,6);
            if (primary)
                button.Background = paper ? Paint(Brand) : Design.Solid(night ? "#FFD19C" : sea ? "#FFFFFF" : "#B0F8EA");
            else
                button.Background = sea || paper ? Paint(Tint) : Design.Solid(shortWindow ? "#CC101F39" : "#72111933");
            button.BorderBrush = !primary && (sea || paper) ? Paint(Line) : Design.Solid("#45FFFFFF");
            button.BorderThickness = new(1);
            return button;
        }
        Card Current() => picks[at.Featured];
        var read = Link("阅读","book",true,() => Open(Current(),true));
        var details = Link("查看详情","layers",false,() => Open(Current()));
        if (shortWindow)
        {
            meta.Visible(false);
            stack.Children.Remove(buttons);
            content.ColumnDefinitions.Add(new());
            content.ColumnDefinitions.Add(new() { Width=GridLength.Auto });
            foreach (UIElement part in content.Children) if (!ReferenceEquals(part,stack)) Grid.SetColumnSpan(part,2);
            content.Put(buttons.Gap(right:7),1);
            title.FontSize=16;
            title.LineHeight=24;
            title.Margin=new(0);
            title.MaxHeight=24;
        }
        var shelf = row.Put(new Grid { IsHitTestVisible=false },1);
        if (mix) shelf.Margin = new(0,0,0,shortWindow?0:24);

        var controls = scene.Put(Box(Row(),paper?Surface:"#CE10233D",paper?1:19,3).Gap(0,0,14,13));
        controls.HorizontalAlignment = HorizontalAlignment.Right;
        controls.VerticalAlignment = shortWindow ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        if (shortWindow) controls.Margin = new(0,0,8,0);
        var controlsRow = (StackPanel)controls.Child;
        var slots = new List<(string Path, Image View)>();
        var selectors=new List<(Button Button,TextBlock Caption, Border Mark)>();
        string arrowInk=paper?Ink:White;
        var position = Label("",12,arrowInk,true).Gap(2,0,2);
        controlsRow.Put(Tool("left","横幅上一部",() => Rotate(-1),arrowInk,15));
        controlsRow.Put(position);
        controlsRow.Put(Tool("right","横幅下一部",() => Rotate(1),arrowInk,15));
        controls.Visible(picks.Length > 1);
        foreach (var b in controlsRow.Children.OfType<Button>()) { b.Width=30; b.Height=30; }
        if (history != null) header.Put(history);
        if(mixList)
        {
            var tracklist=spread.Put(new UniformGrid {Columns=1,Rows=picks.Length}.Gap(13),1);
            for(int i=0;i<picks.Length;i++)
            {
                int slot=i;
                var line=Columns(28,-1,12);
                var number=line.Put(Label((i+1).ToString("00"),13,Primary,true));
                number.FontFamily=Design.Mono;
                var name=line.Put(Label(picks[i].Title,13),1);
                var mark=line.Put(new Border{Height=13,Width=5,CornerRadius=new(3),
                    Background=Paint(Primary),VerticalAlignment=VerticalAlignment.Center},2);
                var b=tracklist.Put(Control(line,()=>Rotate(slot-at.Featured),"切换展位 · "+picks[i].Title).Gap(0,1,0,1));
                b.VerticalAlignment=VerticalAlignment.Stretch;
                b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                b.Padding=new(13,0,9,0);
                Motion.Skate(b,line);
                selectors.Add((b,name,mark));
            }
        }
        if(night && !shortWindow && picks.Length>1)
        {
            var film=scene.Put(Row().Gap(0,0,0,11));
            film.VerticalAlignment=VerticalAlignment.Bottom;
            film.HorizontalAlignment=HorizontalAlignment.Center;
            for(int i=0;i<picks.Length;i++)
            {
                int slot=i;
                var mark=new Border {Width=25,Height=3,CornerRadius=new(1.5)};
                var cue=film.Put(Control(mark,()=>Rotate(slot-at.Featured),"放映位 · "+picks[i].Title));
                cue.Padding=new(4,9,4,9);
                selectors.Add((cue,position,mark));
            }
        }

        // Reuse decoded thumbnails of the visible list. The decorative pile
        // makes no image requests, even when the user turns off illustrations.
        void Supply(string path, BitmapSource image)
        {
            foreach (var (key,view) in slots)
                if (key == path) view.Source = image;
        }
        void Pile()
        {
            if (shortWindow || sea) return;
            slots.Clear(); shelf.Children.Clear();
            if(paper || night)
            {
                SceneCovers(shelf,paper,height,picks.Length,i=>
                {
                    string path=picks[(at.Featured+i)%picks.Length].Thumbnail;
                    var image=new Image{Source=session.Pictures.Thumbnail(path),Stretch=Stretch.UniformToFill};
                    RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                    slots.Add((path,image));
                    return image;
                });
                return;
            }
            double h = height * .65, w = h * .71;
            for (int i = Math.Min(2,picks.Length-1); i >= 0; i--)
            {
                int id = (at.Featured + i) % picks.Length;
                string path = picks[id].Thumbnail;
                var item = shelf.Put(new Grid { Width = w, Height = h, RenderTransformOrigin = new(.5,.7) });
                var transform = new TransformGroup();
                transform.Children.Add(new RotateTransform(-7 + i*11));
                transform.Children.Add(new TranslateTransform((i-1)*w*.36,0));
                item.RenderTransform = transform;
                item.Put(new Border { Background=Design.Solid("#3F130D24"),CornerRadius=new(6),
                    RenderTransform=new TranslateTransform(3,5) });
                var face = item.Put(new Grid { Background=Design.Solid(i==0?"#F9F5EB":"#CCB590") }).ClipCorners(4);
                face.Put(Icon("book","#865E35",24));
                var print = face.Put(new Image { Stretch=Stretch.UniformToFill, Margin=new(3) });
                RenderOptions.SetBitmapScalingMode(print,BitmapScalingMode.HighQuality);
                print.Source = session.Pictures.Thumbnail(path);
                slots.Add((path,print));
            }
        }
        void Show()
        {
            var card = Current();
            title.Text = card.Title;
            title.ToolTip = card.Title;
            string intro=paper ? $"PICK   {at.Featured+1:00}    /    #{card.Id}" : mix ? $"焦点作品    /    {at.Featured+1:00}" : $"#{card.Id}";
            meta.Text = intro + (card.NumPages > 0 ? $"    ·    {card.NumPages} 页" : "") + "    ·    " + LanguageFor(card);
            position.Text = $"{at.Featured+1:00} / {picks.Length:00}";
            for (int i=0;i<selectors.Count;i++)
            {
                var (b,text,mark)=selectors[i];
                bool active=i==at.Featured;
                if(night)
                {
                    mark.Width=active?38:22;mark.Background=Design.Solid(active?"#FFFFCA8D":"#96F1F1F1");
                }
                else
                {
                    mark.Opacity=active?1:0;
                    text.Foreground=Paint(active?Primary:Ink);
                    text.FontWeight=active?FontWeights.Bold:FontWeights.Normal;
                    b.Background=Paint(active?Tint:Pale);
                }
                AutomationProperties.SetItemStatus(b,active?"当前作品":"");
            }
            details.ToolTip = "查看详情 · " + card.Title;
            read.ToolTip = "阅读 · " + card.Title;
            Pile();
        }
        void Rotate(int offset)
        {
            if (offset==0) return;
            at.Featured = (at.Featured + offset + picks.Length) % picks.Length;
            Show();
            Motion.Fade(title,.48); Motion.Fade(meta,.7);
            if(mix) Motion.Fan(shelf,Math.Sign(offset));
            if(paper) Motion.Print(shelf,Math.Sign(offset));
            if(night) Motion.Pan(panorama,shelf,Math.Sign(offset));
        }
        if (!sea && !shortWindow)
        {
            header.Loaded += (_,_) =>
            {
                coverDecoded -= Supply;
                coverDecoded += Supply;
                foreach (var (path,view) in slots) view.Source = session.Pictures.Thumbnail(path);
            };
            header.Unloaded += (_,_) => coverDecoded -= Supply;
        }
        Show();
        if(night)Motion.Pan(panorama,shelf,1);
        if(mix) Motion.Fan(shelf,1);
        if(paper) Motion.Print(shelf,1);
        return header;
    }

    // The strip borrows only already-decoded covers from the grid. Oblique
    // masks crop the artwork without skewing or stretching its contents.
    static void SceneCovers(Grid host,bool comic,double height,int count,Func<int,Image> get)
    {
        if(!comic)
        {
            var reel=host.Put(new Border{Width=height*.55,Height=height*.78,Padding=new(2),
                Background=Design.Solid("#DAE4F4FF"),CornerRadius=new(6),Margin=new(0,0,88,0),HorizontalAlignment=HorizontalAlignment.Right});
            var box=new Grid {Background=Design.Solid("#0D1D34")};
            reel.Child=box.ClipCorners(5);
            box.Put(Icon("book",White,22));box.Put(get(0));
            if(!SystemParameters.HighContrast && RenderCapability.Tier>=0x20000)
                reel.Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=24,ShadowDepth=7,Opacity=.55};
            return;
        }
        host.ClipToBounds=true;
        var strip=host.Put(new Grid { MaxWidth=690, Margin=new(26,0,65,0) });
        for(int i=0;i<Math.Min(3,count);i++)
        {
            strip.ColumnDefinitions.Add(new(){Width=new(i==0?1.4:1,GridUnitType.Star)});
            var frame=strip.Put(new Grid { Background=Paint(Ink), Margin=new(-20,0,-20,0) },i);
            var surface=frame.Put(new Grid { Background=Paint(Surface) }.Gap(3,3,3,3));
            surface.Put(Icon("book",Muted,25));
            surface.Put(get(i));
            if(i>0) surface.Put(new Border{Background=Design.Solid("#240C1023")});
            static void Slash(object sender,SizeChangedEventArgs e)
            {
                var s=e.NewSize;
                double cut=Math.Min(47,s.Width*.43);
                var shape=new StreamGeometry();
                using(var ctx=shape.Open())
                {
                    ctx.BeginFigure(new(cut,0),true,true);
                    ctx.LineTo(new(s.Width,0),true,false);
                    ctx.LineTo(new(s.Width-cut,s.Height),true,false);
                    ctx.LineTo(new(0,s.Height),true,false);
                }
                shape.Freeze();
                ((Grid)sender).Clip=shape;
            }
            frame.SizeChanged+=Slash; surface.SizeChanged+=Slash;
        }
    }

    static void Frost(Grid panel, Grid scene, double radius)
    {
        var pane=panel.Put(new Border
        {
            CornerRadius=new(radius), BorderBrush=Design.Wash("#FBFFFFFF","#80FFFFFF",75),
            BorderThickness=new(1), IsHitTestVisible=false
        });
        pane.SetResourceReference(Border.BackgroundProperty,"SheetFill");
        panel.Background=Brushes.Transparent;
        LiquidGlass.Attach(pane,scene,LiquidGlass.Kind.Stand,panel);
        panel.ClipCorners(radius);
    }

}
