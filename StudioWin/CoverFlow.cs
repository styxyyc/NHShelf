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
    sealed record Slot(Grid Card,Image Art,Border Shade);
    readonly List<Slot> slots=[];
    Image CentralImage=>slots.FirstOrDefault(s=>s.Art.DataContext==Offered)?.Art;
    ExploreDeck flowDeck;
    double offsetFlow,flowGap,coverWidth,angleFlow=22,gapFactor=1.04;
    bool flowing,dragFlow;
    long flowTime,wheelTime,dragTime;
    double downX,lastX,velocity,downOffset,wheelSum;
    readonly Dictionary<Book,Color> colors=[];
    readonly GradientStop glow=new(){Offset=0};
    readonly GradientStop rim=new(){Offset=1};

    void WireFlow(){
        var wash=new RadialGradientBrush{RadiusX=.5,RadiusY=.5,Center=new(.5,.5),GradientOrigin=new(.5,.5)};
        wash.GradientStops.Add(glow);wash.GradientStops.Add(rim);Halo.Background=wash;
        for(int i=0;i<5;i++){
            var card=new Grid{CornerRadius=new(12),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                Background=new SolidColorBrush(Color.FromArgb(24,128,128,128)),IsHitTestVisible=false,Shadow=new ThemeShadow()};
            var art=new Image{Stretch=Stretch.UniformToFill};
            art.Loaded+=Mount;art.Unloaded+=Unmount;art.DataContextChanged+=Rebind;
            var shade=new Border{Background=new SolidColorBrush(Microsoft.UI.Colors.Black)};
            card.Children.Add(new TextBlock{Text="正在加载",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Opacity=.65});
            card.Children.Add(art);card.Children.Add(shade);
            Offer.Children.Add(card);
            slots.Add(new(card,art,shade));
        }
        Offer.PointerPressed+=FlowDown;
        Offer.PointerMoved+=FlowMove;
        Offer.PointerReleased+=FlowUp;
        Offer.PointerCaptureLost+=(_,_)=>{if(dragFlow){dragFlow=false;SettleFlow();}};
        Offer.PointerWheelChanged+=(_,e)=>{
            var p=e.GetCurrentPoint(Offer).Properties;
            if(Down(Windows.System.VirtualKey.Control))return;
            e.Handled=true;
            var now=Environment.TickCount64;
            if(now-wheelTime>240)wheelSum=0;
            wheelSum+=p.MouseWheelDelta*(p.IsHorizontalMouseWheel?1:-1);
            if(Math.Abs(wheelSum)<80 || now-wheelTime<115)return;
            wheelTime=now;
            _=MoveOffer(Math.Sign(wheelSum));wheelSum=0;
        };
    }
    void SizeFlow(){
        double width=Math.Max(240,Scroll.ActualWidth-56);
        double height=Math.Clamp(Math.Min(Scroll.ActualHeight-338,width*.79),162,475);
        Offer.Height=height+46;
        coverWidth=height*.707;
        flowGap=Math.Min(coverWidth*gapFactor,(width-coverWidth*.32)/2);
        foreach(var s in slots){s.Card.Width=coverWidth;s.Card.Height=height;}
        PoseFlow();
    }
    void ClearFlow(){
        StopFlow();flowDeck=null;dragFlow=false;
        foreach(var s in slots){s.Card.DataContext=null;s.Card.Visibility=Visibility.Collapsed;}
    }
    int focusIndex;
    void BindFlow(){
        if(Offered==null){ClearFlow();return;}
        var deck=feed.Deck;
        bool same=flowDeck==deck;
        offsetFlow=same?Math.Clamp(offsetFlow+deck.Position-focusIndex,-1.5,1.5):0;
        focusIndex=deck.Position;
        flowDeck=deck;
        for(int d=-2;d<=2;d++){
            int i=focusIndex+d;
            var s=slots[(i+5)%5];
            var book=i>=0 && i<results.Count?results[i]:null;
            s.Card.Visibility=book==null?Visibility.Collapsed:Visibility.Visible;
            s.Card.DataContext=book;
            if(book!=null)s.Art.Source=cache.GetValueOrDefault(book)?.Image;
        }
        if(colors.TryGetValue(Offered,out var color))TintFlow(color);
        else if(CentralImage?.Source!=null)_=CachedHalo(Offered,CentralImage);
        if(same && preferences.AnimationsEnabled)Appear(OfferText,.42f,175);
        SettleFlow();
    }
    void PoseFlow(){
        if(flowDeck==null)return;
        for(int d=-2;d<=2;d++){
            var s=slots[(focusIndex+d+5)%5];
            var x=d+offsetFlow;
            var side=(float)Math.Min(1,Math.Abs(x));
            var v=Layer(s.Card);
            var center=new Vector3((float)coverWidth/2,(float)s.Card.Height/2,0);
            var perspective=Matrix4x4.Identity;
            perspective.M34=-1f/(float)(s.Card.Height*3.2);
            v.TransformMatrix=Matrix4x4.CreateTranslation(-center)
                *Matrix4x4.CreateScale(1-.145f*side)
                *Matrix4x4.CreateRotationY((float)(-Math.Sign(x)*side*angleFlow*Math.PI/180))
                *perspective*Matrix4x4.CreateTranslation(center+new Vector3((float)(flowGap*x),0,0));
            v.Opacity=(float)Math.Clamp((1.65-Math.Abs(x))/.65,0,1);
            Layer(s.Shade).Opacity=.24f*side;
            s.Card.Translation=new(0,0,28-18*side);
        }
    }
    void StopFlow(){
        if(flowing)CompositionTarget.Rendering-=FlowTick;
        flowing=false;
    }
    void SnapFlow(){StopFlow();offsetFlow=0;PoseFlow();}
    void SettleFlow(){
        if(!preferences.AnimationsEnabled || Math.Abs(offsetFlow)<.002){SnapFlow();return;}
        PoseFlow();
        flowTime=Environment.TickCount64;
        if(!flowing)CompositionTarget.Rendering+=FlowTick;
        flowing=true;
    }
    void FlowTick(object sender,object args){
        long now=Environment.TickCount64;
        offsetFlow*=Math.Exp(-(now-flowTime)/66d);
        flowTime=now;
        if(Math.Abs(offsetFlow)<.004)SnapFlow();else PoseFlow();
    }
    void FlowDown(object sender,PointerRoutedEventArgs e){
        var p=e.GetCurrentPoint(Offer);
        if(!p.Properties.IsLeftButtonPressed || dragFlow || !Offer.CapturePointer(e.Pointer))return;
        StopFlow();dragFlow=true;downOffset=offsetFlow;
        downX=lastX=p.Position.X;dragTime=Environment.TickCount64;velocity=0;e.Handled=true;
    }
    void FlowMove(object sender,PointerRoutedEventArgs e){
        if(!dragFlow)return;
        double x=e.GetCurrentPoint(Offer).Position.X;
        long now=Environment.TickCount64;
        velocity=.55*velocity+.45*(x-lastX)/Math.Max(1,now-dragTime);
        lastX=x;dragTime=now;
        offsetFlow=Math.Clamp(downOffset+(x-downX)/flowGap,-1,1);
        if(focusIndex==0 && offsetFlow>0)offsetFlow*=.18;
        PoseFlow();e.Handled=true;
    }
    async void FlowUp(object sender,PointerRoutedEventArgs e){
        if(!dragFlow)return;
        dragFlow=false;Offer.ReleasePointerCapture(e.Pointer);e.Handled=true;
        var x=e.GetCurrentPoint(Offer).Position.X;
        var dx=x-downX;
        int step=0;
        if(Math.Abs(dx)<6){
            double slot=(x-Offer.ActualWidth/2)/flowGap-offsetFlow;
            if(Math.Abs(slot)<.48){OfferDetail(null,null);return;}
            if(Math.Abs(slot)<1.45 && focusIndex+Math.Sign(slot)>=0 && focusIndex+Math.Sign(slot)<results.Count)step=Math.Sign(slot);
        }else if(Math.Abs(dx)>flowGap*.24 || Environment.TickCount64-dragTime<95 && Math.Abs(velocity)>.42)
            step=-Math.Sign(dx);
        if(step!=0)await MoveOffer(step);
        if(!flowing)SettleFlow();
    }
    async Task CachedHalo(Book book,Image image){
        await Task.Yield();
        if(Offered!=book || image.DataContext!=book || !image.IsLoaded)return;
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
            if(n>0 && Offered==book){
                if(colors.Count>96)colors.Clear();
                TintFlow(colors[book]=Color.FromArgb(255,(byte)(r/n),(byte)(g/n),(byte)(b/n)));
            }
        }catch(System.Runtime.InteropServices.COMException){}
    }
    async Task SampleHalo(Book book,byte[] data){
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
            if(colors.Count>96)colors.Clear();
            colors[book]=tint;
            if(book==Offered)TintFlow(tint);
        }catch(Exception ex) when(ex is IOException or ArgumentException or System.Runtime.InteropServices.COMException){}
    }
    void TintFlow(Color tint){
        rim.Color=Color.FromArgb(0,tint.R,tint.G,tint.B);
        if(!preferences.AnimationsEnabled){glow.Color=tint;return;}
        var change=new Microsoft.UI.Xaml.Media.Animation.ColorAnimation{To=tint,Duration=new Duration(TimeSpan.FromMilliseconds(275)),EnableDependentAnimation=true};
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTarget(change,glow);
        Microsoft.UI.Xaml.Media.Animation.Storyboard.SetTargetProperty(change,"Color");
        var story=new Microsoft.UI.Xaml.Media.Animation.Storyboard();
        story.Children.Add(change);story.Begin();
    }
}
