using System.Windows.Documents;
using System.Windows.Media.Animation;

namespace NativeShelf.UI;

// Animate a visual inside a button, never the button's input area. No timers,
// polling, blocking transitions, render loops or per-frame window captures.
internal static class Motion
{
    internal static DoubleAnimation Tween(double start, double end, int ms) => new(start, end, TimeSpan.FromMilliseconds(ms))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    internal static void Fade(UIElement view, double from = .82, bool allow = true)
    {
        int strength = Design.Strength;
        view.BeginAnimation(UIElement.OpacityProperty, null);
        if (allow && strength > 0)
            view.BeginAnimation(UIElement.OpacityProperty, Tween(strength == 1 ? Math.Max(.93, from) : from,
                view.Opacity, strength switch { 1 => 95, 2 => 175, _ => 240 }));
    }

    internal static void OpenPage(FrameworkElement page, bool allow)
    {
        // Input stays exactly where layout put it, including on the first frame.
        page.RenderTransform=Transform.Identity;
        Fade(page,Design.StyleId==Design.Night?.58:Design.Glass?.76:.86,allow);
    }

    internal static void Print(UIElement strip,int direction)
    {
        if(Design.Strength==0)return;
        var slide=new TranslateTransform();strip.RenderTransform=slide;
        slide.BeginAnimation(TranslateTransform.XProperty,Tween(42*direction,0,190));
        strip.BeginAnimation(UIElement.OpacityProperty,Tween(.42,1,145));
    }

    internal static void Fold(Button hit,Grid art)
    {
        if(Design.Strength<1)return;
        var corner=new System.Windows.Shapes.Path
        {
            IsHitTestVisible=false,Width=34,Height=34,Data=Geometry.Parse("M0,0 H34 V34 Z"),
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
            Fill=Design.Wash("#FFBE34","#FFF7DA",45),Stroke=Elements.Paint(Elements.Ink),StrokeThickness=1,
            RenderTransformOrigin=new(1,0)
        };
        art.Children.Add(corner);
        var scale=new ScaleTransform(0,0);
        corner.RenderTransform=scale;
        void Turn(bool on)
        {
            double from=scale.ScaleX,to=on&&Design.Strength>0?1:0;
            scale.ScaleX=scale.ScaleY=to;
            var animation=Design.Strength>0?Tween(from,to,on?205:148):null;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
        }
        hit.MouseEnter+=(_,_)=>Turn(true);
        hit.MouseLeave+=(_,_)=>Turn(false);
    }

    internal static void Pan(Border? background,Grid frame,int direction)
    {
        if(Design.Strength<2||background==null)return;
        background.RenderTransformOrigin=new(.68,.61);
        var lens=new ScaleTransform();
        background.RenderTransform=lens;
        var pan=new DoubleAnimation(1.18,1,TimeSpan.FromMilliseconds(1150))
        {
            EasingFunction=new SineEase {EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop
        };
        lens.BeginAnimation(ScaleTransform.ScaleXProperty,pan);
        lens.BeginAnimation(ScaleTransform.ScaleYProperty,pan);
        var x=new TranslateTransform();
        frame.RenderTransform=x;
        x.BeginAnimation(TranslateTransform.XProperty,Tween(29*direction,0,465));
        frame.BeginAnimation(UIElement.OpacityProperty,Tween(.08,1,400));
    }

    internal static void Cascade(FrameworkElement cover,int order)
    {
        if(Design.Strength!=3 || order<0 || order>=14)return;
        var move=new TranslateTransform();
        cover.RenderTransform=move;
        var drop = Tween(34,0,415);
        drop.EasingFunction=new BackEase{Amplitude=.54,EasingMode=EasingMode.EaseOut};
        drop.BeginTime=TimeSpan.FromMilliseconds(order*23);
        move.Y=34;
        drop.Completed+=(_,_)=>move.Y=0;
        move.BeginAnimation(TranslateTransform.YProperty,drop);
    }


    internal static void Glide(Border pill,double delta)
    {
        var transforms=new TransformGroup();
        var stretch=new ScaleTransform();
        var shift=new TranslateTransform();
        transforms.Children.Add(stretch);
        transforms.Children.Add(shift);
        pill.RenderTransform=transforms;
        var travel=Tween(delta,0,370);
        travel.EasingFunction=new BackEase{Amplitude=.21,EasingMode=EasingMode.EaseOut};
        shift.BeginAnimation(TranslateTransform.XProperty,travel);
        var squish=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        squish.KeyFrames.Add(new LinearDoubleKeyFrame(1,TimeSpan.Zero));
        squish.KeyFrames.Add(new EasingDoubleKeyFrame(1+Math.Min(.38,Math.Abs(delta)/575),TimeSpan.FromMilliseconds(85)));
        squish.KeyFrames.Add(new EasingDoubleKeyFrame(.92,TimeSpan.FromMilliseconds(235)));
        squish.KeyFrames.Add(new EasingDoubleKeyFrame(1,TimeSpan.FromMilliseconds(365)));
        stretch.BeginAnimation(ScaleTransform.ScaleXProperty,squish);
        stretch.BeginAnimation(ScaleTransform.ScaleYProperty,Tween(.84,1,265));
    }

    internal static void Dock(Button host,FrameworkElement glyph)
    {
        var group=new TransformGroup();
        var grow=new ScaleTransform();
        var move=new TranslateTransform();
        group.Children.Add(grow); group.Children.Add(move);
        glyph.RenderTransform=group; glyph.RenderTransformOrigin=new(.5,.5);
        void Change(bool over)
        {
            var n=Design.Strength;
            double size=n>=2 && over ? n==3?1.29:1.17 : 1;
            double rise=n>=2 && over ? n==3?-5:-3 : 0;
            double start=grow.ScaleX,from=move.Y;
            grow.ScaleX=grow.ScaleY=size; move.Y=rise;
            var scale=n>=2?Tween(start,size,over?185:148):null;
            if (over && scale != null) scale.EasingFunction=new BackEase {Amplitude=.58,EasingMode=EasingMode.EaseOut};
            grow.BeginAnimation(ScaleTransform.ScaleXProperty,scale);
            grow.BeginAnimation(ScaleTransform.ScaleYProperty,scale);
            move.BeginAnimation(TranslateTransform.YProperty,n>=2 ? Tween(from,rise,180) : null);
        }
        host.MouseEnter+=(_,_)=>Change(true);
        host.MouseLeave+=(_,_)=>Change(false);
    }

    internal static void Skate(Button host, FrameworkElement content)
    {
        var x = new TranslateTransform();
        content.RenderTransform = x;
        void Slide(bool enter)
        {
            double start=x.X;
            x.X=enter&&Design.Strength>=2?-3:0;
            x.BeginAnimation(TranslateTransform.XProperty,Design.Strength>=2?Tween(start,x.X,162):null);
        }
        host.MouseEnter+=(_,_)=>Slide(true);
        host.MouseLeave+=(_,_)=>Slide(false);
    }

    internal static void Lens(Button host, FrameworkElement photo)
    {
        if (Design.Strength < 2) return;
        var scale=new ScaleTransform();
        photo.RenderTransform=scale;
        photo.RenderTransformOrigin=new(.5,.5);
        void Zoom(bool over)
        {
            var from=scale.ScaleX;
            var to=over&&Design.Strength>=2 ? (Design.Strength==3?1.085:1.052) : 1;
            scale.ScaleX=scale.ScaleY=to;
            var animation=Design.Strength>=2 ? Tween(from,to,over?480:230):null;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
        }
        host.MouseEnter+=(_,_)=>Zoom(true); host.MouseLeave+=(_,_)=>Zoom(false);
    }

    internal static void Switch(Border knob, bool on)
    {
        int level = Design.Strength;
        if (level == 0) { knob.RenderTransform = Transform.Identity; return; }
        double distance = on ? -18 : 18;
        var move = new TranslateTransform();
        knob.RenderTransform = move;
        var animation = Tween(distance, 0, level switch { 1 => 100, 2 => 180, _ => 245 });
        if (level == 3) animation.EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .35 };
        move.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    internal static void Pop(FrameworkElement glyph)
    {
        int level = Design.Strength;
        if (level == 0) return;
        var scale = new ScaleTransform();
        glyph.RenderTransformOrigin = new(.5, .5);
        glyph.RenderTransform = scale;
        double begin = level switch { 1 => .95, 2 => .85, _ => .72 };
        var animation = Tween(begin, 1, level switch { 1 => 110, 2 => 200, _ => 335 });
        if (level == 3) animation.EasingFunction = new BackEase { Amplitude = .8, EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    internal static void OnHover(Button button, FrameworkElement glyph)
    {
        ScaleTransform? transform = null;
        void Scale(bool active)
        {
            int level = Design.Strength;
            if (level < 2 && transform == null) return;
            if (transform == null)
            {
                glyph.RenderTransformOrigin = new(.5, .5);
                glyph.RenderTransform = transform = new ScaleTransform();
            }
            double value = active && level >= 2 ? (level == 3 ? 1.14 : 1.07) : 1;
            double start = transform.ScaleX;
            transform.ScaleX = transform.ScaleY = value;
            var animation = level == 0 ? null : Tween(start, value, level == 3 ? 185 : 125);
            transform.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            transform.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        button.MouseEnter += (_, _) => Scale(true);
        button.MouseLeave += (_, _) => Scale(false);
    }

    internal static void Confirm(Button owner, FrameworkElement glyph)
    {
        Pop(glyph);
        if (Design.Strength < 3 || !owner.IsVisible || AdornerLayer.GetAdornerLayer(owner) is not {} layer) return;
        var spark = new Spark(owner);
        layer.Add(spark);
        var pulse = Tween(0,1,385);
        pulse.Completed += (_,_)=>layer.Remove(spark);
        spark.BeginAnimation(Spark.PhaseProperty,pulse);
    }

    sealed class Spark : Adorner
    {
        internal static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
            "Phase",typeof(double),typeof(Spark),new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
        readonly Pen warm = new(Design.Solid(Design.Current.Dark.Glint),2.5) { StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round };
        readonly Pen bright = new(Design.Solid(Design.Palette.Primary),2.5) { StartLineCap=PenLineCap.Round, EndLineCap=PenLineCap.Round };
        internal Spark(UIElement element) : base(element) { IsHitTestVisible=false; Focusable=false; }
        protected override void OnRender(DrawingContext context)
        {
            if (Design.Strength<3) return;
            double phase = (double)GetValue(PhaseProperty);
            var center = new Point(ActualWidth/2,ActualHeight/2);
            context.PushOpacity(1-phase*phase);
            for(int i=0;i<8;i++)
            {
                double angle=i*Math.PI/4+.22;
                var axis=new Vector(Math.Cos(angle),Math.Sin(angle));
                double r=13+18*phase;
                context.DrawLine(i%2==0?warm:bright, center+axis*r, center+axis*(r+6-3*phase));
            }
            context.Pop();
        }
    }

    internal static void Fan(Panel pile, int direction)
    {
        int level = Design.Strength;
        if (level < 2) { Fade(pile,.7); return; }
        int i=0;
        foreach (FrameworkElement book in pile.Children)
        {
            if (book.RenderTransform is not TransformGroup group ||
                group.Children[0] is not RotateTransform rotation ||
                group.Children[1] is not TranslateTransform move) continue;
            double shift=(level==3?28:12)*direction;
            var slide=Tween(move.X+shift,move.X,(level==3?300:195)+i++*25);
            if (level==3) slide.EasingFunction = new BackEase { EasingMode=EasingMode.EaseOut, Amplitude=.32 };
            move.BeginAnimation(TranslateTransform.XProperty,slide);
            rotation.BeginAnimation(RotateTransform.AngleProperty,Tween(rotation.Angle+shift*.55,rotation.Angle,295));
        }
    }

    internal static void Glare(Button target, Grid cover, double corner)
    {
        if (Design.Strength<2) return;
        var sweep=new TranslateTransform(-1.6,0);
        var film = new LinearGradientBrush
        {
            StartPoint = new(0,.2), EndPoint=new(1,.6), RelativeTransform=sweep
        };
        film.GradientStops.Add(new(Colors.Transparent,.29));
        film.GradientStops.Add(new(Design.Color("#38FFFFFF"),.5));
        film.GradientStops.Add(new(Colors.Transparent,.69));
        cover.Children.Add(new Border { Background=film,CornerRadius=new(corner),IsHitTestVisible=false });
        target.MouseEnter+=(_,_) =>
        {
            if(Design.Strength>=2)
                sweep.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(-1.2,1.2,TimeSpan.FromMilliseconds(435))
                    {FillBehavior=FillBehavior.Stop,AccelerationRatio=.2,DecelerationRatio=.2});
        };
    }

    internal static void Spotlight(FrameworkElement target, Panel overlay, double radius, string color)
    {
        if (Design.Strength < 2) return;
        var gradient = new RadialGradientBrush(Design.Color(color), Design.Color("#00" + color[^6..]))
        {
            MappingMode = BrushMappingMode.Absolute, RadiusX = radius, RadiusY = radius
        };
        var layer = new Border { Background = gradient, IsHitTestVisible = false, Opacity = 0 };
        overlay.Children.Add(layer);
        void Show(bool visible)
        {
            int level = Design.Strength;
            double before = layer.Opacity;
            layer.Opacity = visible && level >= 2 ? 1 : 0;
            layer.BeginAnimation(UIElement.OpacityProperty, level < 2 ? null : Tween(before, layer.Opacity, visible ? 130 : 210));
        }
        target.MouseEnter += (_, e) =>
        {
            gradient.Center = gradient.GradientOrigin = e.GetPosition(layer);
            Show(true);
        };
        target.MouseMove += (_, e) =>
        {
            if (Design.Strength >= 2) gradient.Center = gradient.GradientOrigin = e.GetPosition(layer);
        };
        target.MouseLeave += (_, _) => Show(false);
    }
}
