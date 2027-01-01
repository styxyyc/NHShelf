using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Windows.ApplicationModel.DataTransfer;
namespace Shelf;

public sealed partial class Main
{
    readonly Windows.UI.ViewManagement.AccessibilitySettings contrast=new();
    // Furthest is lifetime history. A reread can already be halfway through.
    bool Finished=>current.Finished;
    enum BackdropStyle { Light, Blur, Plain }
    BackdropStyle backdropStyle=BackdropStyle.Light;
    void PosterReady(object sender,RoutedEventArgs e){
        if(current!=null && Poster.Source!=null)_=CachedHalo(current,Poster);
    }
    void PaintDetail(){
        bool dark=Root.ActualTheme==ElementTheme.Dark;
        Landscape.Visibility=contrast.HighContrast?Visibility.Collapsed:Visibility.Visible;
        Art.Opacity=backdropStyle==BackdropStyle.Blur?.23:0;
        colors.TryGetValue(current,out var c);
        double avg=(c.R+c.G+c.B)/3d;
        byte Tone(byte channel)=>(byte)Math.Clamp((dark?96:158)+(channel-avg)*1.65,22,228);
        byte alpha=c.A==0?(byte)0:backdropStyle==BackdropStyle.Plain?(byte)9:dark?(byte)59:(byte)66;
        Glow.Color=Color.FromArgb(alpha,Tone(c.R),Tone(c.G),Tone(c.B));
        GlowEnd.Color=Color.FromArgb(0,Tone(c.R),Tone(c.G),Tone(c.B));
    }
#if SHELF_CHECKS
    async Task BlurPrototype(){
        // Downsample the displayed cover, then convolve the small surface before interpolation.
        var bitmap=new RenderTargetBitmap();
        await bitmap.RenderAsync(Poster,32,46);
        var buffer=await bitmap.GetPixelsAsync();
        using var reader=Windows.Storage.Streams.DataReader.FromBuffer(buffer);
        var src=new byte[buffer.Length];reader.ReadBytes(src);
        int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
        var dst=new byte[src.Length];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            double fade=Math.Min(1,x/14d)*Math.Min(1,(h-1-y)/15d);
            for(int k=0;k<4;k++){
                int sum=0,n=0;
                for(int j=Math.Max(0,y-3);j<=Math.Min(h-1,y+3);j++)
                    for(int i=Math.Max(0,x-3);i<=Math.Min(w-1,x+3);i++){sum+=src[(j*w+i)*4+k];n++;}
                dst[(y*w+x)*4+k]=(byte)(fade*sum/n);
            }
        }
        var blurred=new WriteableBitmap(w,h);
        using(var stream=blurred.PixelBuffer.AsStream())stream.Write(dst);
        blurred.Invalidate();Art.ImageSource=blurred;
    }
#endif
    void ToggleTitle(object sender,Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)=>DetailTitle.MaxLines=DetailTitle.MaxLines==2?0:2;
    void DetailTop(object sender,RoutedEventArgs e)=>Detail.ChangeView(null,0,null,!MotionEnabled);
    void UpdateMini(){
        if(current==null || current.Data==null)return;
        double bottom=PrimaryRead.TransformToVisual(Detail).TransformPoint(default).Y+PrimaryRead.ActualHeight;
        if(bottom>8)Mini.Visibility=Visibility.Collapsed;
        else if(bottom<0 && Mini.Visibility!=Visibility.Visible){
            Mini.Visibility=Visibility.Visible;
            if(MotionEnabled)Appear(Mini,0,130);
        }
    }
    void HeartState(){
        if(current==null)return;
        string tip=account==null?"登录后收藏":editingFavorites?"正在更新收藏":current.WebConfirmed?current.Hint:"网站收藏状态未知 · "+current.Hint;
        foreach(var heart in new[]{DetailHeart,MiniHeart}){
            heart.IsEnabled=!editingFavorites;
            ((FontIcon)heart.Content).Glyph=current.WebConfirmed?current.Glyph:"\uEB51";
            heart.Opacity=current.WebConfirmed?1:.62;
            ToolTipService.SetToolTip(heart,tip);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(heart,tip);
        }
    }
    Job DetailJob=>manager?.Find(current.Id);
    void TaskState(){
        if(current.LocalPath!=null)return;
        var job=DetailJob;
        var label=job?.State switch{
            Phase.Completed=>File.Exists(job.File)?"打开本地":"文件不可用",
            Phase.Waiting=>"排队中",Phase.Paused=>"继续下载",Phase.Failed=>"重试",
            Phase.Running when job.Total>0 && job.Done>0=>$"{100d*job.Done/job.Total:0}%",
            Phase.Running=>"下载中",Phase.Removing=>"移除中",_=>"下载"};
        if(DownloadLabel.Text!=label){
            DownloadLabel.Text=label;
            ToolTipService.SetToolTip(DetailDownload,label);
        }
        if(job?.State is Phase.Waiting or Phase.Running or Phase.Removing)downloadClock.Start();
        else if(page!="下载")downloadClock.Stop();
    }
    void DetailTask(object sender,RoutedEventArgs e){
        var job=DetailJob;
        if(job==null){queue.RemoveAll(b=>b.Id==current.Id);Enqueue([current]);return;}
        if(job.State==Phase.Completed && File.Exists(job.File)){
            if(MatchingDownload()==job)_=ReadDownloaded(job.File,current,Finished?1:current.LastPage>0?current.LastPage:null,localOnly:true);
            else OpenOutput(job.File);
            return;
        }
        if(job.State is Phase.Paused or Phase.Failed){
            try{manager.Change(Phase.Waiting,[job],job.State==Phase.Failed);}
            catch(Exception ex){Tip(ex.Message);}
            TaskState();return;
        }
        if(job.State==Phase.Completed){
            var menu=new MenuFlyout();
            var book=current;
            menu.Items.Add(MenuCommand("重新下载（保留原文件）",()=>{
                if(current!=book || DetailJob!=job || File.Exists(job.File))return;
                try{manager.Change(Phase.Removing,[job]);}
                catch(Exception ex){Tip(ex.Message);return;}
                queue.RemoveAll(b=>b.Id==book.Id);Enqueue([book]);
            }));
            menu.Items.Add(MenuCommand("查看下载记录",()=>SelectPage("下载")));
            menu.ShowAt((FrameworkElement)sender);return;
        }
        SelectPage("下载");
    }
    void StyleTag(Button button,string type,string name){
        button.BorderThickness=new Thickness(0);
        button.CornerRadius=new CornerRadius(13);
        uint rgb=type switch{"group"=>0x14A590,"parody"=>0x9266D9,"character"=>0xEB942F,"category"=>0x568FDA,_=>0x838893};
        void Tint(){
            if(contrast.HighContrast){button.ClearValue(Control.BackgroundProperty);return;}
            button.Background=new SolidColorBrush(Color.FromArgb(Root.ActualTheme==ElementTheme.Dark?(byte)53:(byte)31,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        }
        Tint();button.ActualThemeChanged+=(_,_)=>Tint();
        ToolTipService.SetToolTip(button,name);
        var menu=new MenuFlyout();
        menu.Items.Add(MenuCommand("搜索作品",()=>TagClicked(button,null)));
        menu.Items.Add(MenuCommand("复制标签",()=>{var data=new DataPackage();data.SetText(name);Clipboard.SetContent(data);}));
        button.ContextFlyout=menu;
    }
    void FoldTags(TagPanel panel){
        var items=panel.Children.Cast<Button>().ToArray();
        var more=new Button{MinHeight=28,Padding=new Thickness(9,3,9,3),FontSize=13,Visibility=Visibility.Collapsed};
        panel.Children.Add(more);
        bool expanded=false;
        void Layout(){
            double width=panel.ActualWidth;
            if(width<=0)return;
            int count=0,line=1;
            double x=0;
            foreach(var item in items){
                item.Visibility=Visibility.Visible;
                item.Measure(new(width,double.PositiveInfinity));
                var w=item.DesiredSize.Width;
                if(x>0 && x+w>width){
                    if(line>=(Surface.ActualHeight<760?1:2))break;
                    line++;x=0;
                }
                count++;x+=w+6;
            }
            bool overflow=count<items.Length;
            if(overflow)while(count>0 && x+78>width)x-=items[--count].DesiredSize.Width+6;
            for(int i=0;i<items.Length;i++)items[i].Visibility=expanded || i<count?Visibility.Visible:Visibility.Collapsed;
            more.Visibility=overflow?Visibility.Visible:Visibility.Collapsed;
            more.Content=expanded?"收起":$"+{items.Length-count}";
        }
        panel.SizeChanged+=(_,a)=>{if(a.NewSize.Width!=a.PreviousSize.Width)Layout();};
        more.Click+=(_,_)=>{
            expanded=!expanded;
            Layout();
            if(MotionEnabled){
                Appear(panel,.65f,135);
                foreach(var part in new UIElement[]{PageHeading,PreviewScroll,AllPages})
                    if(part.Visibility==Visibility.Visible)Slide(part,0,expanded?-14:14,160);
            }
        };
    }
}
