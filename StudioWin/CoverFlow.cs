using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Imaging;
using Windows.UI;
namespace Shelf;

public sealed partial class Main
{
    sealed record Slot(Grid Card,Image Art,Border Shade,TextBlock Hint){
        internal readonly Visual Face=Layer(Card),Dim=Layer(Shade);
    }
    readonly List<Slot> slots=[];
    Image CentralImage=>slots.FirstOrDefault(s=>s.Art.DataContext==Offered)?.Art;
    ExploreDeck flowDeck;
    double offsetFlow,flowGap,coverWidth,angleFlow=22,gapFactor=1.06;
    bool flowing,dragFlow;
    long wheelTime;
    double flowTime,dragTime;
    static double FlowMilliseconds=>System.Diagnostics.Stopwatch.GetTimestamp()*(1000d/System.Diagnostics.Stopwatch.Frequency);
    double downX,lastX,velocity,downOffset,wheelSum;
    readonly Dictionary<Book,Color> colors=[];
    uint dragId;
    double downY,travel;
    readonly DispatcherTimer flowStatus=new(){Interval=TimeSpan.FromMilliseconds(300)};
    readonly List<(CompositionColorGradientStop Stop,byte Alpha)> glow=[];
    Color lastTint;

    void WireFlow(){
        Halo.Opacity=.33;
        flowStatus.Tick+=(_,_)=>CheckSlots();
        Closed+=(_,_)=>ClearFlow();
        Offer.SizeChanged+=(_,e)=>{if(e.NewSize.Width!=e.PreviousSize.Width && flowDeck!=null)SizeFlow();};
        CreateGlow();
        for(int i=0;i<5;i++){
            var card=new Grid{CornerRadius=new(12),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Background=new SolidColorBrush(Color.FromArgb(24,128,128,128)),IsHitTestVisible=false,Shadow=new ThemeShadow()};
            var art=new Image{Stretch=Stretch.UniformToFill};
            art.Loaded+=Mount;art.Unloaded+=Unmount;art.DataContextChanged+=Rebind;
            var shade=new Border{Background=new SolidColorBrush(Microsoft.UI.Colors.Black)};
            var hint=new TextBlock{Text="正在加载",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Opacity=.65};
            card.Children.Add(hint);
            card.Children.Add(art);card.Children.Add(shade);
            Offer.Children.Add(card);
            slots.Add(new(card,art,shade,hint));
            art.RegisterPropertyChangedCallback(Image.SourceProperty,(_,_)=>{
                hint.Visibility=art.Source==null?Visibility.Visible:Visibility.Collapsed;
                if(art.Source!=null && art.DataContext is Book b && b==Offered && !colors.ContainsKey(b))
                    _=CachedHalo(b,art);
            });
        }
        Offer.PointerPressed+=FlowDown;
        Offer.PointerMoved+=FlowMove;
        Offer.PointerReleased+=FlowUp;
        Offer.PointerCaptureLost+=CancelDrag;
        Offer.PointerCanceled+=CancelDrag;
        Offer.PointerWheelChanged+=(_,e)=>{
            if(Down(Windows.System.VirtualKey.Control) || dragFlow || flowDeck==null)return;
            var p=e.GetCurrentPoint(Offer).Properties;
            int delta=p.MouseWheelDelta*(p.IsHorizontalMouseWheel?1:-1);
            if(delta==0)return;
            e.Handled=true;
            long now=Environment.TickCount64;
            if(now-wheelTime>190 || Math.Sign(delta)!=Math.Sign(wheelSum))wheelSum=0;
            wheelTime=now;
            wheelSum+=delta;
            if(Math.Abs(wheelSum)<90)return;
            int step=Math.Sign(wheelSum);
            wheelSum=0;
            if(Math.Abs(delta)<120 && now-lastWheelStep<65 && step==wheelDirection)return;
            wheelDirection=step;lastWheelStep=now;
            if(CanSlide(step))_=MoveOffer(step);
        };
    }
    int wheelDirection;
    long lastWheelStep;
    bool CanSlide(int step)=>flowDeck!=null && (step<0?focusIndex>0:focusIndex+1<results.Count || flowDeck.More);
    long statusUntil;
    void CheckSlots(){
        bool waiting=false;
        foreach(var s in slots){
            if(s.Card.DataContext is not Book b || s.Art.Source!=null)continue;
            bool failed=failedImages.Contains(b) || string.IsNullOrWhiteSpace(b.FileName) || Environment.TickCount64>=statusUntil;
            s.Hint.Text=failed?"封面不可用":"正在加载";
            waiting|=!failed;
        }
        if(waiting && flowDeck!=null)flowStatus.Start();else flowStatus.Stop();
    }
    void SizeFlow(){
        double width=Math.Max(120,Offer.ActualWidth>0?Offer.ActualWidth:Scroll.ActualWidth-56);
        double height=Math.Clamp(Math.Min(Scroll.ActualHeight-338,width*.49),100,900);
        ExploreToolbar.MaxWidth=Math.Clamp(height*2,784,1590);
        OfferMeta.MaxWidth=Math.Clamp(height*1.35,680,960);
        Offer.Height=height+46;
        coverWidth=height*.707;
        flowGap=Math.Min(coverWidth*gapFactor,(width-coverWidth*.52)/2);
        foreach(var s in slots){s.Card.Width=coverWidth;s.Card.Height=height;}
        PoseFlow();
    }
    void ClearFlow(){
        // The shared transition batch also waits for the longer shelf slide.
        // Release our snapshot as soon as its own opacity transition ends.
        if(flowDeck!=null && page=="发现" && Still.Source!=null){
            var snapshot=Still.Source;
            Frame(async ()=>{
                await Task.Delay(110);
                if(Still.Source==snapshot)DropStill();
            });
        }
        StopFlow();flowDeck=null;dragFlow=false;offsetFlow=wheelSum=0;
        Offer.ReleasePointerCaptures();
        flowStatus.Stop();
        colors.Clear();lastTint=default;Halo.Visibility=Visibility.Collapsed;
        foreach(var s in slots){s.Card.DataContext=null;s.Art.Source=null;s.Card.Visibility=Visibility.Collapsed;}
    }
    int focusIndex;
    void BindFlow(){
        if(Offered==null){ClearFlow();return;}
        var deck=feed.Deck;
        bool same=flowDeck==deck && Math.Abs(deck.Position-focusIndex)<=1;
        if(!same)wheelSum=0;
        // Retry a failed neighbor once when it becomes the selected cover.
        if(!same || focusIndex!=deck.Position)failedImages.Remove(Offered);
        if(dragFlow){dragFlow=false;Offer.ReleasePointerCaptures();}
        offsetFlow=same?Math.Clamp(offsetFlow+deck.Position-focusIndex,-1,1):0;
        focusIndex=deck.Position;
        flowDeck=deck;
        for(int d=-2;d<=2;d++){
            int i=focusIndex+d;
            var s=slots[(i+5)%5];
            var book=i>=0 && i<results.Count?results[i]:null;
            s.Card.Visibility=book==null?Visibility.Collapsed:Visibility.Visible;
            if(s.Card.DataContext!=book)s.Card.DataContext=book;
            if(book==null)s.Art.Source=null;
            else if(cache.TryGetValue(book,out var entry))s.Art.Source=entry.Image;
        }
        statusUntil=Environment.TickCount64+15000;
        CheckSlots();
        if(colors.TryGetValue(Offered,out var color))TintFlow(color);
        else{
            if(!same || !MotionEnabled)Halo.Visibility=Visibility.Collapsed;
            if(CentralImage?.Source!=null)_=CachedHalo(Offered,CentralImage);
        }
        if(same && MotionEnabled)Appear(OfferText,.42f,175);
        SettleFlow();
    }
    void PoseFlow(){
        if(flowDeck==null)return;
        var center=new Vector3((float)coverWidth/2,(float)slots[0].Card.Height/2,0);
        var perspective=Matrix4x4.Identity;
        perspective.M34=-1f/(float)(slots[0].Card.Height*3.2);
        for(int d=-2;d<=2;d++){
            var s=slots[(focusIndex+d+5)%5];
            var x=d+offsetFlow;
            var side=(float)Math.Min(1,Math.Abs(x));
            s.Face.TransformMatrix=Matrix4x4.CreateTranslation(-center)
                *Matrix4x4.CreateScale(1-.15f*side)
                *Matrix4x4.CreateRotationY((float)(-Math.Sign(x)*side*angleFlow*Math.PI/180))
                *perspective*Matrix4x4.CreateTranslation(center+new Vector3((float)(flowGap*x),0,0));
            s.Face.Opacity=(float)Math.Clamp((1.65-Math.Abs(x))/.65,0,1);
            s.Dim.Opacity=.24f*side;
            s.Card.Translation=new(0,0,28-18*side);
        }
    }
    void StopFlow(){
        if(flowing)CompositionTarget.Rendering-=FlowTick;
        flowing=false;
    }
    void SnapFlow(){StopFlow();offsetFlow=0;PoseFlow();}
    void SettleFlow(){
        if(!MotionEnabled || Math.Abs(offsetFlow)<.002){SnapFlow();return;}
        PoseFlow();
        flowTime=FlowMilliseconds;
        interaction.Pulse();
        if(!flowing)CompositionTarget.Rendering+=FlowTick;
        flowing=true;
    }
    void FlowTick(object sender,object args){
        double now=FlowMilliseconds;
        offsetFlow*=Math.Exp(-(now-flowTime)/56d);
        flowTime=now;
        if(Math.Abs(offsetFlow)<.004)SnapFlow();else PoseFlow();
    }
    void CancelDrag(object sender,PointerRoutedEventArgs e){
        if(!dragFlow || e.Pointer.PointerId!=dragId)return;
        dragFlow=false;SettleFlow();
    }
    void FlowDown(object sender,PointerRoutedEventArgs e){
        var p=e.GetCurrentPoint(Offer);
        if(flowDeck==null || flowGap<=0 || !p.Properties.IsLeftButtonPressed || dragFlow || !Offer.CapturePointer(e.Pointer))return;
        StopFlow();dragFlow=true;dragId=e.Pointer.PointerId;downOffset=offsetFlow;
        downX=lastX=p.Position.X;downY=p.Position.Y;travel=0;
        interaction.Pulse();dragTime=FlowMilliseconds;velocity=0;e.Handled=true;
    }
    void FlowMove(object sender,PointerRoutedEventArgs e){
        if(!dragFlow || dragId!=e.Pointer.PointerId)return;
        var pos=e.GetCurrentPoint(Offer).Position;
        double x=pos.X;
        travel=Math.Max(travel,Math.Max(Math.Abs(x-downX),Math.Abs(pos.Y-downY)));
        double now=FlowMilliseconds;
        double speed=(x-lastX)/Math.Max(1,now-dragTime);
        velocity=speed*velocity<0 || now-dragTime>90?speed:.55*velocity+.45*speed;
        lastX=x;dragTime=now;
        offsetFlow=Math.Clamp(downOffset+(x-downX)/flowGap,-1,1);
        if(!CanSlide(-Math.Sign(offsetFlow)))offsetFlow*=.16;
        PoseFlow();e.Handled=true;
    }
    async void FlowUp(object sender,PointerRoutedEventArgs e){
        if(!dragFlow || dragId!=e.Pointer.PointerId)return;
        dragFlow=false;Offer.ReleasePointerCapture(e.Pointer);e.Handled=true;
        var pos=e.GetCurrentPoint(Offer).Position;
        double dx=pos.X-downX;
        int step=0;
        if(travel<6 && Math.Abs(dx)<6 && Math.Abs(pos.Y-downY)<6){
            double slot=(pos.X-Offer.ActualWidth/2)/flowGap-offsetFlow;
            int hit=(int)Math.Round(slot);
            if(Math.Abs(hit)<=1 && Math.Abs(slot-hit)*flowGap<coverWidth*(hit==0?.5:.40)
                && Math.Abs(pos.Y-Offer.ActualHeight/2)<slots[0].Card.Height*(hit==0?.5:.425)){
                if(hit==0){OfferDetail(null,null);return;}
                if(focusIndex+hit<results.Count)step=hit;
            }
        }else if(Math.Abs(dx)>Math.Abs(pos.Y-downY)){
            bool fling=FlowMilliseconds-dragTime<85 && Math.Abs(velocity)>.45;
            if(fling && dx*velocity<0)step=0;
            else if(fling || Math.Abs(dx)>flowGap*.23)step=-Math.Sign(dx);
        }
        if(step!=0 && CanSlide(step))await MoveOffer(step);
        if(!flowing && !dragFlow && flowDeck!=null)SettleFlow();
    }
    async Task CachedHalo(Book book,Image image){
        await Task.Yield();
        bool detail=image==Poster;
        if((detail?current:Offered)!=book || image.DataContext!=book || !image.IsLoaded || colors.ContainsKey(book))return;
        try{
            var bitmap=new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
            await bitmap.RenderAsync(image,6,6);
            using var reader=Windows.Storage.Streams.DataReader.FromBuffer(await bitmap.GetPixelsAsync());
            int r=0,g=0,b=0,n=0;
            while(reader.UnconsumedBufferLength>=4){
                var blue=reader.ReadByte();var green=reader.ReadByte();var red=reader.ReadByte();
                if(reader.ReadByte()<128)continue;
                r+=red;g+=green;b+=blue;n++;
            }
            if(n>0 && (detail?current:Offered)==book && image.DataContext==book){
                if(colors.Count>=96)colors.Remove(colors.Keys.First());
                colors[book]=Color.FromArgb(255,(byte)(r/n),(byte)(g/n),(byte)(b/n));
                if(detail)PaintDetail();else TintFlow(colors[book]);
            }
        }catch(System.Runtime.InteropServices.COMException){}
    }
    async Task SampleHalo(Book book,byte[] data){
        if(colors.ContainsKey(book) || flowDeck==null || !slots.Any(s=>s.Card.DataContext==book))return;
        try{
            using var stream=new MemoryStream(data).AsRandomAccessStream();
            var decoder=await BitmapDecoder.CreateAsync(stream);
            var pixels=(await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8,BitmapAlphaMode.Straight,
                new BitmapTransform{ScaledWidth=6,ScaledHeight=6},ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage)).DetachPixelData();
            int r=0,g=0,b=0,n=0;
            for(int i=0;i<pixels.Length;i+=4){
                if(pixels[i+3]<128)continue;
                r+=pixels[i];g+=pixels[i+1];b+=pixels[i+2];n++;
            }
            if(n==0)return;
            var tint=Color.FromArgb(255,(byte)(r/n),(byte)(g/n),(byte)(b/n));
            if(flowDeck==null || !slots.Any(s=>s.Card.DataContext==book))return;
            if(colors.Count>=96)colors.Remove(colors.Keys.First());
            colors[book]=tint;
            if(book==Offered)TintFlow(tint);
        }catch(Exception ex) when(ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException){}
    }
    // Keep the falloff fixed. Animate color on the compositor without rebuilding
    // a bitmap or fading the entire light to transparent between adjacent covers.
    void CreateGlow(){
        var compositor=Layer(Halo).Compositor;
        var brush=compositor.CreateRadialGradientBrush();
        brush.EllipseCenter=brush.EllipseRadius=new(.5f,.5f);
        foreach(float radius in new[]{0f,.5f,.6f,.7f,.8f,.9f,1f}){
            double t=Math.Clamp((1-radius*radius)*1.4,0,1);
            byte alpha=(byte)(255*t*t*(3-2*t));
            var stop=compositor.CreateColorGradientStop(radius,default);
            brush.ColorStops.Add(stop);
            glow.Add((stop,alpha));
        }
        var sprite=compositor.CreateSpriteVisual();
        sprite.RelativeSizeAdjustment=Vector2.One;
        sprite.Brush=brush;
        ElementCompositionPreview.SetElementChildVisual(Halo,sprite);
    }
    void TintFlow(Color tint){
        bool blend=MotionEnabled && lastTint.A!=0 && Halo.Visibility==Visibility.Visible;
        Halo.Visibility=Visibility.Visible;
        if(tint.Equals(lastTint))return;
        lastTint=tint;
        double avg=(tint.R+tint.G+tint.B)/3d;
        byte Boost(byte c)=>(byte)Math.Clamp(132+(c-avg)*2.6,16,242);
        var color=Color.FromArgb(255,Boost(tint.R),Boost(tint.G),Boost(tint.B));
        foreach(var (stop,alpha) in glow){
            color.A=alpha;
            if(blend){
                var change=stop.Compositor.CreateColorKeyFrameAnimation();
                change.Duration=TimeSpan.FromMilliseconds(180);
                change.InsertKeyFrame(1,color);
                stop.StartAnimation("Color",change);
            }else stop.Color=color;
        }
    }
}
