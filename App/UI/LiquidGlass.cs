using System.Runtime.CompilerServices;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

// The lens samples only the embedded photograph, in the same UniformToFill
// coordinate system as Seascape. No desktop capture, HWND or shader requirement.
// A rounded edge changes the sampling position, not the input or the foreground.
// Optics and input behaviour adapted from Glass HQ's public liquid-glass design.
internal sealed class LiquidGlass : Animatable
{
    internal enum Kind { Bar, Dock, Stand, Sheet, Label }
    static readonly DependencyProperty EnergyProperty = DependencyProperty.Register("Energy",
        typeof(double),typeof(LiquidGlass),new PropertyMetadata(0d,(d,_)=>((LiquidGlass)d).Request()));
    static readonly DependencyProperty LensProperty=DependencyProperty.RegisterAttached("Lens",
        typeof(LiquidGlass),typeof(LiquidGlass),new PropertyMetadata(null));
    static readonly ConditionalWeakTable<BitmapSource,Photo> photographs = new();
    internal static LiquidGlass? On(Border surface) => (LiquidGlass?)surface.GetValue(LensProperty);
    internal static LiquidGlass Attach(Border surface,Grid backdrop,Kind kind,FrameworkElement? input=null)
    {
        if(On(surface) is { } prior)return prior;
        var lens = new LiquidGlass { pane=surface, scene=backdrop, type=kind };
        surface.SetValue(LensProperty,lens);
        surface.Loaded+=lens.Start;
        surface.Unloaded+=lens.Stop;
        if(kind!=Kind.Sheet)
        {
            var receiver=input??surface;
            receiver.MouseEnter+=lens.Hover;
            receiver.MouseMove+=lens.Hover;
            receiver.PreviewMouseLeftButtonDown+=lens.Press;
            receiver.PreviewMouseLeftButtonUp+=lens.Release;
            receiver.MouseLeave+=(_,_)=>lens.Off();
        }
        if(surface.IsLoaded)lens.Start(surface,new RoutedEventArgs());
        return lens;
    }

    // One sharp sampler and one low-pass sampler per photograph, shared by
    // all surfaces. Downscale once, without a live BlurEffect on a text layer.
    sealed class Photo
    {
        readonly record struct Raster(int Width,int Height,int[] Pixels)
        {
            public static Raster Read(BitmapSource image,int maxWidth)
            {
                if(image.PixelWidth>maxWidth)
                {
                    double s=(double)maxWidth/image.PixelWidth;
                    image=new TransformedBitmap(image,new ScaleTransform(s,s));
                }
                if(image.Format!=PixelFormats.Bgra32 && image.Format!=PixelFormats.Bgr32)
                    image=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
                int w=image.PixelWidth,h=image.PixelHeight;
                var pixels=new int[w*h];
                image.CopyPixels(pixels,w*4,0);
                return new(w,h,pixels);
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public int Read(float u,float v)=>Pixels[Math.Clamp((int)(v*Height),0,Height-1)*Width+
                Math.Clamp((int)(u*Width),0,Width-1)];
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            public int Linear(float u,float v)
            {
                float a=Math.Clamp(u*Width-.5f,0,Width-1),b=Math.Clamp(v*Height-.5f,0,Height-1);
                int x=(int)a,y=(int)b,next=Math.Min(x+1,Width-1),row=Math.Min(y+1,Height-1)*Width;
                int first=Mix(Pixels[y*Width+x],Pixels[y*Width+next],a-x);
                int second=Mix(Pixels[row+x],Pixels[row+next],a-x);
                return Mix(first,second,b-y);
            }
        }
        readonly Raster sharp,soft;
        public readonly double Aspect;
        public Photo(BitmapSource image)
        {
            Aspect=image.Width/image.Height;
            sharp=Raster.Read(image,2180); soft=Raster.Read(image,144);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Sample(float u,float v,float prism,float mist)
        {
            int c=sharp.Read(u,v);
            if(MathF.Abs(prism)>.0002f)
                c=(sharp.Read(u+prism,v)&0xff0000)|(c&0xff00)|(sharp.Read(u-prism,v)&255);
            return Mix(c,soft.Linear(u,v),mist);
        }
    }

    Border pane=null!;
    Grid scene=null!;
    Kind type;
    Photo? photo;
    BitmapSource? source;
    ImageBrush? brush;
    WriteableBitmap? pixels;
    int[] still=[], patch=[];
    int width,height;
    float dx,dy,w,h,radius,scaleX,scaleY,u0,v0,band,tint;
    bool scheduled, watching, dark;
    DispatcherTimer? resize;
    double lastDpi,lastCorner;
    readonly float[] peaks=new float[4];
    Rect lastView;
    Rect crop;
    Size lastScene;
    Point pointer;
    Int32Rect previous;
    protected override Freezable CreateInstanceCore()=>new LiquidGlass();
    double Energy => (double)GetValue(EnergyProperty);
    internal int PaintCount {get;private set;}
    internal double MaxBend {get;private set;}
    internal bool Ready=>brush!=null && ReferenceEquals(pane.Background,brush);
    internal double Intensity=>Energy;
    void Start(object sender,RoutedEventArgs e)
    {
        if(watching)return;
        watching=true;
        pane.LayoutUpdated+=Layout;
        Layout(null,EventArgs.Empty);
    }
    void Stop(object sender,RoutedEventArgs e)
    {
        watching=false;
        pane.LayoutUpdated-=Layout;
        Clear();
    }
    void Clear()
    {
        resize?.Stop();
        if(brush==null)return;
        if(ReferenceEquals(pane.Background,brush))pane.Background=Paint(Surface);
        BeginAnimation(EnergyProperty,null);
        SetValue(EnergyProperty,0d);
        photo=null;source=null;brush=null;pixels=null;still=patch=[];previous=default;
    }
    bool Enabled=>Design.Glass && !SystemParameters.HighContrast && pane.IsVisible && scene.IsVisible
        && pane.ActualWidth>3 && pane.ActualHeight>3 && scene.ActualWidth>1 && scene.ActualHeight>1;
    void Layout(object? sender,EventArgs e)=>Refresh(false);
    void Refresh(bool final)
    {
        if(!watching||!Enabled){Clear();return;}
        if(scene.Background is not ImageBrush { ImageSource: BitmapSource image } backdrop ||
            scene.Parent is not DependencyObject root || !pane.IsDescendantOf(root))return;
        var rect=new Rect(pane.TranslatePoint(new Point(),scene),pane.RenderSize);
        double dpi=VisualTreeHelper.GetDpi(pane).DpiScaleX,corner=pane.CornerRadius.TopLeft;
        if(lastView==rect && lastScene==scene.RenderSize && lastDpi==dpi && lastCorner==corner && dark==IsDark && brush!=null &&
           source==image && crop==backdrop.Viewbox)
        {
            if(!ReferenceEquals(pane.Background,brush))pane.Background=brush;
            return;
        }
        // First paint and theme switches are immediate. During a resize,
        // sample the most recent layout once per tick, including the last one.
        if(!final && brush!=null && source==image && dark==IsDark)
        {
            if(resize==null)
            {
                resize=new DispatcherTimer(DispatcherPriority.Input,pane.Dispatcher)
                    {Interval=TimeSpan.FromMilliseconds(16)};
                resize.Tick+=(_,_)=>{resize.Stop();Refresh(true);};
            }
            if(!resize.IsEnabled)resize.Start();
            return;
        }
        resize?.Stop();
        lastDpi=dpi;lastCorner=corner;
        lastView=rect; lastScene=scene.RenderSize;dark=IsDark;
        source=image;
        photo=photographs.GetValue(image,static bitmap=>new Photo(bitmap));
        crop=backdrop.Viewbox;
        var s=Math.Max(lastScene.Width/(photo.Aspect*crop.Width),lastScene.Height/crop.Height);
        scaleY=(float)(1/s);scaleX=(float)(1/(s*photo.Aspect));
        u0=(float)(crop.X+crop.Width/2+(rect.X-lastScene.Width/2)*scaleX);
        v0=(float)(crop.Y+crop.Height/2+(rect.Y-lastScene.Height/2)*scaleY);
        w=(float)rect.Width; h=(float)rect.Height;
        radius=Math.Min(Math.Min(w,h)/2,(float)corner);
        band=Math.Min(Math.Min(w,h)*.44f,type is Kind.Stand or Kind.Sheet?27f:17f);
        tint=type switch {Kind.Stand=>.72f,Kind.Dock=>.63f,Kind.Sheet=>.91f,Kind.Label=>.78f,_=>.73f};
        if(dark)tint+=.045f;
        double density=Math.Min(dpi,
            Math.Min(1.4,Math.Sqrt((type==Kind.Sheet?230000:265000)/(w*h))));
        width=Math.Max(1,(int)Math.Round(w*density));height=Math.Max(1,(int)Math.Round(h*density));
        dx=w/width;dy=h/height;
        previous=default;
        if(pixels==null||pixels.PixelWidth!=width||pixels.PixelHeight!=height||!ReferenceEquals(pane.Background,brush))
        {
            pixels=new WriteableBitmap(width,height,96,96,PixelFormats.Bgra32,null);
            brush=new ImageBrush(pixels){Stretch=Stretch.Fill};
            still=new int[width*height];
        }
        TraceRegion(0,0,width,height,0,0,0,still);
        pixels.WritePixels(new(0,0,width,height),still,width*4,0);
        pane.Background=brush;
        PaintCount++;
        if(Energy>.001)Request();
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Mix(int a,int b,float amount)
    {
        int m=Math.Clamp((int)(amount*256),0,256),n=256-m;
        int rb=unchecked(((a&0xff00ff)*n+(b&0xff00ff)*m)>>8)&0xff00ff;
        int g=(((a&0xff00)*n+(b&0xff00)*m)>>8)&0xff00;
        return unchecked((int)0xff000000)|rb|g;
    }
    // The UI thread owns the lens and waits for each disjoint row range.
    // No WPF properties or mutable input state are read by a worker.
    void TraceRegion(int x0,int y0,int cols,int rows,float ax,float ay,float energy,int[] output)
    {
        if(Environment.ProcessorCount<4 || cols*rows<16384 || rows<4)
        {
            float peak=TraceRows(x0,y0,cols,0,rows,ax,ay,energy,output);
            if(energy==0)MaxBend=peak;
            return;
        }
        Parallel.For(0,4,i=>
            peaks[i]=TraceRows(x0,y0,cols,i*rows/4,(i+1)*rows/4,ax,ay,energy,output));
        if(energy==0)MaxBend=peaks.Max();
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    float TraceRows(int x0,int y0,int cols,int start,int end,float ax,float ay,float energy,int[] output)
    {
        float peak=0;
        for(int j=start,i=start*cols;j<end;j++)
        {
            int y=y0+j;
            float py=(y+.5f)*dy,vy=py-ay;
            for(int x=x0;x<x0+cols;x++,i++)
            {
                float px=(x+.5f)*dx,vx=px-ax;
                // Outside the 112 DIP halo all pointer terms vanish.
                if(energy>0 && vx*vx+vy*vy>112*112+1)
                    output[i]=still[y*width+x];
                else
                    output[i]=Optics(px,py,ax,ay,energy,ref peak);
            }
        }
        return peak;
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    int Optics(float x,float y,float ax,float ay,float energy,ref float peak)
    {
        // Distance and inward normal on a rounded rectangle. The shoulder
        // compresses the background near the rim, then releases it into a
        // lightly magnified centre. RGB separation is confined to the bevel.
        float cx=x-w*.5f,cy=y-h*.5f;
        float qx=MathF.Abs(cx)-w*.5f+radius,qy=MathF.Abs(cy)-h*.5f+radius;
        float d,nx=0,ny=0;
        if(qx>0 && qy>0)
        {
            float length=MathF.Sqrt(qx*qx+qy*qy);
            nx=qx/length;ny=qy/length;d=radius-length;
        }
        else if(qx>qy){d=radius-qx;nx=1;}
        else{d=radius-qy;ny=1;}
        if(cx>0)nx=-nx;
        if(cy>0)ny=-ny;
        float edge=Math.Clamp(1-d/band,0,1),slope=edge*edge*(3-2*edge);
        float bend=band*1.77f*slope;
        float bx=nx*bend-Math.Clamp(cx*.035f,-7,7),by=ny*bend-Math.Clamp(cy*.035f,-7,7);
        float halo=0,caustic=0,shade=0,prism=0;
        if(energy>0)
        {
            float vx=x-ax,vy=y-ay;
            float dist=MathF.Sqrt(vx*vx+vy*vy);
            float zone=MathF.Max(0,1-dist*dist/(112*112));
            halo=zone*zone*energy;
            // A soft depression follows the pointer. Its bright shoulder
            // tightens under pressure, then releases on the spring animation.
            float r=73-17*energy;
            float arc=MathF.Max(0,1-MathF.Abs(dist-r)/13);
            float inner=MathF.Max(0,1-MathF.Abs(dist-r+9)/17);
            float direction=Math.Clamp((vx*.61f+vy*.79f)/r,-1,1);
            caustic=arc*arc*energy*(.43f-.27f*direction);
            shade=inner*inner*energy*(.19f-.10f*direction);
            float pull=halo*.84f-arc*arc*.21f*energy;
            bx-=vx*pull;by-=vy*pull;
            prism=arc*energy*.95f;
        }
        else if(bend>peak)peak=bend;
        float clear=type==Kind.Stand && !dark && h>615
            ? Math.Clamp((h-y-224)/43,0,1)*Math.Clamp((y-320)/75,0,1):0;
        int c=photo!.Sample(u0+(x+bx)*scaleX,v0+(y+by)*scaleY,
            (slope*1.8f*(nx+ny*.55f)+prism)*scaleX,MathF.Max(.08f,.81f-.69f*slope-halo*.48f-clear*.61f));
        float light=nx*.54f+ny*.84f;
        float film=tint*(1-.78f*slope)+.03f*(.5f-y/h)-halo*.105f-clear*.5f;
        c=Mix(c,dark?0x092336:0xf1fcff,film);
        if(edge>0)
        {
            float glint=MathF.Max(0,1-MathF.Abs(d-1.25f)*.62f);
            float ridge=MathF.Max(0,1-MathF.Abs(d-band*.66f)/(band*.27f));
            float shine=glint*(.28f+.68f*MathF.Abs(light)) + slope*MathF.Max(0,light)*.34f
                + ridge*ridge*(.07f+.13f*MathF.Max(0,-light));
            c=Mix(c,0x082432,slope*(.13f-.12f*light));
            c=Mix(c,0xfaffff,shine);
        }
        if(halo>0)
        {
            c=Mix(c,0x04394b,shade);
            c=Mix(c,0xf7ffff,halo*((dark?.13f:.22f)+.36f*edge)+caustic);
        }
        return c;
    }
    void Hover(object sender,MouseEventArgs e)=>Track(e.GetPosition(pane),e.LeftButton==MouseButtonState.Pressed);
    void Press(object sender,MouseButtonEventArgs e)=>Track(e.GetPosition(pane),true);
    void Release(object sender,MouseButtonEventArgs e)=>Track(e.GetPosition(pane),false);
    internal void Track(Point point,bool pressed)
    {
        if(!Enabled||Design.Strength<2)return;
        pointer=point;
        Change(pressed?1.12:.58);
        Request();
    }
    internal void Off()=>Change(0);
    void Change(double value)
    {
        if((double)GetAnimationBaseValue(EnergyProperty)==value)return;
        var prior=Energy;
        SetValue(EnergyProperty,value);
        var animation=Motion.Tween(prior,value,value==0?235:value>1?105:245);
        if(value>0 && prior>1)animation.EasingFunction=new BackEase{Amplitude=.48,EasingMode=EasingMode.EaseOut};
        BeginAnimation(EnergyProperty,Design.Strength>=2?animation:null);
    }
    void Request()
    {
        if(scheduled||!watching)return;
        scheduled=true;
        pane.Dispatcher.InvokeAsync(PaintPointer,DispatcherPriority.Render);
    }
    void PaintPointer()
    {
        scheduled=false;
        if(!Enabled||pixels==null||photo==null)return;
        // Restore the previous patch and only trace the finger-sized region.
        // No frame callbacks survive a resting pointer or a page change.
        if(previous.Width>0)
            pixels.WritePixels(previous,still,width*4,previous.X,previous.Y);
        previous=default;
        float a=(float)Energy;
        if(a<.002f||Design.Strength<2)return;
        int x0=Math.Clamp((int)((pointer.X-113)/dx),0,width),y0=Math.Clamp((int)((pointer.Y-113)/dy),0,height);
        int x1=Math.Clamp((int)((pointer.X+114)/dx),x0,width),y1=Math.Clamp((int)((pointer.Y+114)/dy),y0,height);
        int cols=x1-x0,rows=y1-y0;
        if(cols==0||rows==0)return;
        if(patch.Length<cols*rows)patch=new int[cols*rows];
        TraceRegion(x0,y0,cols,rows,(float)pointer.X,(float)pointer.Y,a,patch);
        previous=new(x0,y0,cols,rows);
        pixels.WritePixels(new(0,0,cols,rows),patch,cols*4,x0,y0);
        PaintCount++;
    }
}
