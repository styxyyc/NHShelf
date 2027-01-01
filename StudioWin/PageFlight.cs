using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Shelf.Reading;
using Windows.Foundation;

namespace Shelf;

public sealed partial class Main
{
    PageTransition pageTransition;

    Image PreviewAt(int number)
    {
        Rect PageRect(FrameworkElement element)=>PageTransition.Bounds(element,Root);
        int index=number-stripStart;
        var tile=AllPages.Visibility==Visibility.Visible?AllPages.TryGetElement(number-1) as Button:
            index>=0 && index<Pages.Children.Count?Pages.Children[index] as Button:null;
        if(tile?.Content is not Grid grid || grid.Children[0] is not Image {IsLoaded:true,Source:BitmapImage} image ||
            tile.Visibility!=Visibility.Visible || image.ActualHeight<=0)return null;
        var r=PageRect(image);
        var viewport=PageRect(Detail);
        if(PreviewScroll.Visibility==Visibility.Visible)viewport.Intersect(PageRect(PreviewScroll));
        if(Mini.Visibility==Visibility.Visible)viewport.Intersect(new Rect(0,PageRect(Mini).Bottom,Root.ActualWidth,Root.ActualHeight));
        return viewport.Contains(new(r.X+r.Width/2,r.Y+r.Height/2))?image:null;
    }

    void EnterPage(ReaderView view,Image thumb,int number)
    {
        var size=AppWindow.ClientSize;
        double dpi=Root.XamlRoot.RasterizationScale;
        pageTransition=new(view,Root,Detail,Nav,Bar,number);
        pageTransition.Start(thumb,size.Width/dpi,size.Height/dpi);
    }

    void ReturnPage()
    {
        if(readingView==null || pageTransition?.Returning==true)return;
        if(pageTransition==null || !MotionEnabled){CloseReader();return;}
        ExtendsContentIntoTitleBar=true;
        SetTitleBar(Bar);
        Details();
        pageTransition.Return(PreviewAt,CloseReader);
    }
}

internal sealed class PageTransition(ReaderView view,Grid root,ScrollViewer detail,
    UIElement nav,UIElement bar,int number) : IDisposable
{
    readonly double priorAnchor=detail.VerticalAnchorRatio;
    internal double Offset {get;}=detail.VerticalOffset;
    internal Image Overlay {get;private set;}
    internal Image Thumbnail {get;private set;}
    internal bool Returning {get;private set;}
    bool disposed;
    Action onPresented;

    internal static Rect Bounds(FrameworkElement element,UIElement root)=>element.TransformToVisual(root)
        .TransformBounds(new(0,0,element.ActualWidth,element.ActualHeight));

    void PageZoom(Image image,Rect full,Rect thumb,bool reverse)
    {
        var v=Layer(image);
        var c=v.Compositor;
        float w=(float)full.Width,h=(float)full.Height;
        float scale=Math.Max((float)thumb.Width/w,(float)thumb.Height/h);
        var origin=new Vector3((float)thumb.X+(float)thumb.Width/2,(float)thumb.Y+(float)thumb.Height/2,0);
        var half=new Vector3(w/2,h/2,0);
        var end=new Vector3((float)full.X,(float)full.Y,0);
        var ease=c.CreateCubicBezierEasingFunction(new(.16f,.72f),new(.27f,1));
        var time=TimeSpan.FromMilliseconds(reverse?245:260);
        void Move(string key,Vector3 start,Vector3 pressed,Vector3 finish){
            var animation=c.CreateVector3KeyFrameAnimation();
            if(reverse && v.Clip==null)animation.InsertKeyFrame(0,finish);
            if(!reverse){
                animation.InsertKeyFrame(0,start);
                animation.InsertKeyFrame(60f/260,pressed);
            }
            animation.InsertKeyFrame(1,reverse?start:finish,ease);
            animation.Duration=time;
            v.StartAnimation(key,animation);
        }

        Move("Scale",new(scale,scale,1),new(scale*.97f,scale*.97f,1),Vector3.One);
        Move("Translation",origin-half*scale,origin-half*(scale*.97f),end);
        var shape=(v.Clip as CompositionGeometricClip)?.Geometry as CompositionRoundedRectangleGeometry;
        if(shape==null){
            shape=c.CreateRoundedRectangleGeometry();
            shape.Size=new(w,h);
            v.Clip=c.CreateGeometricClip(shape);
        }
        void Mask(string key,Vector2 cropped,Vector2 open){
            var a=c.CreateVector2KeyFrameAnimation();
            if(!reverse){a.InsertKeyFrame(0,cropped);a.InsertKeyFrame(60f/260,cropped);}
            a.InsertKeyFrame(1,reverse?cropped:open,ease);
            a.Duration=time;
            shape.StartAnimation(key,a);
        }
        var size=new Vector2(w,h);
        var crop=new Vector2((float)thumb.Width,(float)thumb.Height)/scale;
        Mask("Offset",(size-crop)/2,Vector2.Zero);
        Mask("Size",crop,size);
        Mask("CornerRadius",new(5/scale),Vector2.Zero);
    }

    Image FloatPage(ImageSource source,Rect full)
    {
        var image=new Image{Source=source,Width=full.Width,Height=full.Height,Stretch=Stretch.Fill,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};
        Grid.SetRowSpan(image,2);
        ElementCompositionPreview.SetIsTranslationEnabled(image,true);
        root.Children.Add(image);
        Overlay=image;
        return image;
    }

    internal void Start(Image thumb,double width,double height)
    {
        view.Closed+=Dispose;
        detail.VerticalAnchorRatio=double.NaN;
        var bitmap=(BitmapImage)thumb.Source;
        var full=view.OpeningBounds(width,height,(double)bitmap.PixelHeight/bitmap.PixelWidth);
        var image=FloatPage(bitmap,full);
        Thumbnail=thumb;
        thumb.Opacity=0;
        nav.IsHitTestVisible=bar.IsHitTestVisible=false;
        FadePart(view,0,1,100,200);
        foreach(var toolbar in view.Toolbars)FadePart(toolbar,0,1,260,120);
        Layer(view.PageSurface).Opacity=0;
        bool settled=false,ready=false;
        void Reveal(){
            if(!ready || !settled || Returning || image!=Overlay)return;
            var cross=Layer(view).Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            if(view.DisplayedPage is { ActualWidth:>0 } page && view.Current==number){
                var target=Bounds(page,root);
                var visual=Layer(image);
                var move=visual.Compositor.CreateVector3KeyFrameAnimation();
                move.Duration=TimeSpan.FromMilliseconds(90);
                move.InsertKeyFrame(1,new((float)target.X,(float)target.Y,0));
                visual.StartAnimation("Translation",move);
                var scale=visual.Compositor.CreateVector3KeyFrameAnimation();
                scale.Duration=move.Duration;
                scale.InsertKeyFrame(1,new((float)(target.Width/full.Width),(float)(target.Height/full.Height),1));
                visual.StartAnimation("Scale",scale);
            }
            Layer(view.PageSurface).Opacity=1;
            FadePart(image,1,0,0,110);
            cross.Completed+=(_,_)=>{
                if(Returning || image!=Overlay)return;
                RemovePageOverlay();
                bar.Visibility=nav.Visibility=Visibility.Collapsed;
            };
            cross.End();
        }
        void Presented(){
            view.PagePresented-=Presented;
            onPresented=null;
            ready=true;
            Reveal();
        }
        onPresented=Presented;
        view.PagePresented+=onPresented;
        var batch=Layer(view).Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        try{PageZoom(image,full,Bounds(thumb,root),false);}
        catch{batch.End();throw;}
        batch.Completed+=(_,_)=>{settled=true;Reveal();};
        batch.End();
    }

    internal void Return(Func<int,Image> previewAt,Action complete)
    {
        Returning=true;
        view.IsHitTestVisible=false;
        bar.Visibility=nav.Visibility=Visibility.Visible;
        root.UpdateLayout();
        detail.ChangeView(null,Offset,null,true);
        detail.UpdateLayout();
        var actual=view.DisplayedPage;
        if(actual?.ActualHeight<=0)actual=null;
        var thumb=previewAt(actual==null?number:view.Current);
        var visual=Layer(view);
        var c=visual.Compositor;
        var batch=c.CreateScopedBatch(CompositionBatchTypes.Animation);
        if(thumb!=null && (Overlay!=null || actual?.Source!=null)){
            var full=Overlay!=null?new Rect(0,0,Overlay.Width,Overlay.Height):Bounds(actual,root);
            var image=Overlay??FloatPage(actual.Source,full);
            if(Thumbnail!=null && Thumbnail!=thumb)Thumbnail.Opacity=1;
            Thumbnail=thumb;
            thumb.Opacity=0;
            if(actual!=null)actual.Opacity=0;
            Layer(image).StopAnimation("Opacity");
            image.Opacity=1;
            Layer(image).Opacity=1;
            PageZoom(image,full,Bounds(thumb,root),true);
        }else{
            visual.CenterPoint=new(view.ActualSize/2,0);
            var shrink=c.CreateVector3KeyFrameAnimation();
            shrink.InsertKeyFrame(1,new(.96f,.96f,1));
            shrink.Duration=TimeSpan.FromMilliseconds(175);
            visual.StartAnimation("Scale",shrink);
            if(Overlay!=null)FadePart(Overlay,1,0,0,150);
        }
        var fade=c.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1,0);
        fade.Duration=TimeSpan.FromMilliseconds(180);
        visual.StartAnimation("Opacity",fade);
        batch.Completed+=(_,_)=>{if(!disposed)complete();};
        batch.End();
    }
    void RemovePageOverlay()
    {
        if(Thumbnail!=null){Thumbnail.Opacity=1;Thumbnail=null;}
        if(Overlay==null)return;
        root.Children.Remove(Overlay);
        Overlay.Source=null;
        Overlay=null;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        view.Closed-=Dispose;
        if(onPresented!=null)view.PagePresented-=onPresented;
        RemovePageOverlay();
        detail.VerticalAnchorRatio=priorAnchor;
        nav.IsHitTestVisible=bar.IsHitTestVisible=true;
    }
}
