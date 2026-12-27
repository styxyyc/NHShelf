using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

internal static class Scenes
{
    // Stock photos and previews are embedded. Screen coordinates are never captured.
    // Only decode the scene when it is first shown.
    static readonly Dictionary<string,WeakReference<BitmapSource>> images = new();
    static readonly Dictionary<string,BitmapSource> previews = new();
    // Keep the last selected day/night pair warm during repeated comparisons.
    // Non-glass themes do not allocate either photograph until first selected.
    static BitmapSource? lastCoast, lastLake;

    static BitmapSource Decode(Stream file, int width = 0)
    {
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.DecodePixelWidth = width;
        source.StreamSource = file;
        source.EndInit();
        source.Freeze();
        return source;
    }

    // Optional local JPEGs live beside this particular copy of the program.
    // Never enumerate the user's photo directories or embed these in exports.
    internal static BitmapSource? LocalPhoto(string directory,string name,int width)
    {
        if(name is not ("day" or "night" or "sea" or "cove"))return null;
        string file=Path.Combine(directory,"Scenes",name+".jpg");
        if(!File.Exists(file))return null;
        try
        {
            using var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length is < 256 or > 40*1024*1024 || stream.ReadByte()!=255 || stream.ReadByte()!=216)return null;
            stream.Position=0;
            var size=new JpegBitmapDecoder(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
            int w=size.PixelWidth,h=size.PixelHeight;
            if(w<480 || h<240 || h>w*2 || (long)w*h>64000000)return null;
            stream.Position=0;
            return Decode(stream,Math.Min(w,width));
        }
        // Third-party decoders may also throw for truncated metadata. This
        // optional decoration must never block opening the application.
        catch(Exception ex) when(ex is not OutOfMemoryException){return null;}
    }

    internal static BitmapSource Image(int id, bool dark)
    {
        string name = id switch
        {
            Design.Night=>dark?"night":"day",
            Design.Sea=>dark ? "cove" : "sea",
            _=>throw new ArgumentOutOfRangeException(nameof(id))
        };
        if(id==Design.Sea && (dark?lastCoast:lastLake) is {} active)return active;
        if (images.TryGetValue(name,out var reference) && reference.TryGetTarget(out var cached)) return cached;
        using var stream = typeof(Scenes).Assembly.GetManifestResourceStream($"NHShelf.Scenes.{name}.jpg");
        int width=id==Design.Night?2560:3200;
        var source=LocalPhoto(AppContext.BaseDirectory,name,width) ??
            Decode(stream ?? throw new FileNotFoundException(name),name=="cove"?0:width);
        images[name] = new(source);
        if(id==Design.Sea){if(dark)lastCoast=source;else lastLake=source;}
        return source;
    }

    internal static Brush Screen(bool dark)
    {
        var dots=new DrawingGroup();
        using(var draw=dots.Open())
        {
            var ink=Design.Solid(dark ? "#FFF167" : "#503F4B");
            draw.DrawEllipse(ink,null,new(2,2),1.12,1.12);
            draw.DrawEllipse(ink,null,new(6,6),1.12,1.12);
        }
        var brush=new DrawingBrush(dots)
        {
            ViewportUnits=BrushMappingMode.Absolute, Viewport=new Rect(0,0,8,8),
            ViewboxUnits=BrushMappingMode.Absolute, Viewbox=new Rect(0,0,8,8),TileMode=TileMode.Tile
        };
        brush.Freeze();
        return brush;
    }

    internal static Brush Backdrop(int id, bool dark)
    {
        var p = Design.Styles[id].For(dark);
        if (id is Design.Night or Design.Sea)
        {
            var scene = new ImageBrush(Image(id, dark)) { Stretch = Stretch.UniformToFill };
            if(id==Design.Sea && !dark)
            {
                // Keep the span of the bridge between the featured cover
                // and its caption, instead of behind the grid of other books.
                scene.Viewbox=new Rect(.10,.29,.80,.60);
            }
            if(id==Design.Night)
            {
                // Different horizons: leave the maple frame above the summit at dusk,
                // and retain the snow line and lake in the daylight panorama.
                scene.AlignmentY=AlignmentY.Top;
                scene.Viewbox=dark ? new Rect(0,.18,1,.82) : new Rect(0,.062,1,.938);
            }
            scene.Freeze();
            return scene;
        }
        if(id==Design.Paper)return Screen(dark);
        if (id == Design.Aurora)
        {
            var light = new LinearGradientBrush(Design.Color("#201644"), Design.Color("#0A6A72"), 20);
            light.GradientStops.Add(new GradientStop(Design.Color("#6935B2"), .49));
            light.Freeze();
            return light;
        }
        return Design.Wash(p.Fill, p.Tint, 12);
    }

    internal static void Aurora(Grid scene)
    {
        static Border Mist(string tint, double x, double y, double w, double h)
        {
            var brush = new RadialGradientBrush(Design.Color(tint),Design.Color("#00"+tint[^6..]))
                { Center=new(x,y), GradientOrigin=new(x,y), RadiusX=w, RadiusY=h };
            brush.Freeze();
            return new Border { Background=brush,IsHitTestVisible=false };
        }
        scene.Put(Mist("#9A08E2C2",.72,1.17,.45,.98));
        scene.Put(Mist("#9EED73F0",.47,-.39,.27,1.37));
        scene.Put(Mist("#BB1C1238",.14,.87,.39,1.19));
        var canvas = new Canvas { Width=1000, Height=200, ClipToBounds=true };
        for (int i=0;i<8;i++)
        {
            double offset=i*6;
            var curve = new StreamGeometry();
            using (var context = curve.Open())
            {
                context.BeginFigure(new(240,267-offset),false,false);
                context.BezierTo(new(550,263-offset*2.2),new(544,26+offset),new(771,43+offset*1.5),true,true);
                context.BezierTo(new(926,50+offset*1.2),new(942,90+offset*1.2),new(1085,-20+offset),true,true);
            }
            curve.Freeze();
            canvas.Put(new System.Windows.Shapes.Path
            {
                Data=curve,Stroke=Design.Wash("#00FEF0FE","#53A8FDE7",10),StrokeThickness=1.1
            });
        }
        scene.Put(new Viewbox { Child=canvas, Stretch=Stretch.Fill, IsHitTestVisible=false });
    }

    internal static FrameworkElement Sample(int id, bool dark)
    {
        string name = $"sample-{id}-{(dark ? "dark" : "light")}";
        if(!previews.TryGetValue(name, out var source))
        {
            // Tiny captures of the actual 5.6 home with fictional covers, never the user's library.
            using var stream=typeof(Scenes).Assembly.GetManifestResourceStream($"NHShelf.Scenes.{name}.jpg");
            if(stream==null) return new Border { Height=94,Background=Design.Solid(Design.Styles[id].For(dark).Tint) };
            previews[name]=source=Decode(stream);
        }
        var thumbnail=new Image { Source=source,Stretch=Stretch.Uniform,MaxHeight=156,
            HorizontalAlignment=HorizontalAlignment.Center,IsHitTestVisible=false };
        RenderOptions.SetBitmapScalingMode(thumbnail,BitmapScalingMode.HighQuality);
        return thumbnail.ClipCorners(Math.Min(8,Design.Styles[id].Radius));
    }
}
