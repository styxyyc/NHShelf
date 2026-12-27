using System.Windows.Automation;
using System.Windows.Media.Effects;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    // Both the glass stand and print inspector consume the same thumbnails as
    // the visible collection. No network traffic, hover timer or extra decoder.
    sealed class DisplayStand
    {
        readonly Shell owner;
        readonly Place place;
        readonly bool glass;
        readonly Image art=new(){Stretch=Stretch.Uniform};
        readonly TextBlock title,serial,details,position,caption;
        readonly Border cover;
        readonly Button open,read,left,right;
        readonly Button? pin;
        readonly Border[] stops;
        Card[] items=[];
        int index;
        bool frozen;
        internal readonly Grid Panel=new();
        internal Card? Current => index>=0 && index<items.Length ? items[index] : null;
        string PathFor(Card card) => LocalBooks.Independent(card.Id)||owner.Route.Area==Area.Downloads||
            owner.Pref.Offline&&owner.Store.Find(card.Id)?.File!=null ? Packages.LocalPath(card.Id,1) : card.Thumbnail;
        internal DisplayStand(Shell host, Place entry, bool sea)
        {
            owner=host; place=entry; glass=sea;
            AutomationProperties.SetName(Panel,glass?"首页横幅":"作品检视栏");
            if (glass)
            {
                Panel.Margin=new(20,16,0,9);
                Frost(Panel,owner.Seascape,29);
            }
            else
            {
                Panel.Put(new Border{Background=Paint(Surface),BorderThickness=new(1,0,0,0),BorderBrush=Paint(Ink)});
            }
            var frame=Panel.Put(new DockPanel().Gap(glass?23:17,glass?21:14,glass?23:17,glass?21:16));
            var head=frame.Docked(Columns(-1,0),Dock.Top);
            if(glass)
            {
                var label=head.Put(Row());
                label.Put(Icon("book",Primary,18).Gap(right:8));
                caption=label.Put(Label("本期上新",15,Ink,true));
                position=head.Put(Label("",13,Primary,true),1);
                position.FontFamily=Design.Mono;
            }
            else
            {
                caption=head.Put(Label("作品检视",16,Ink,true));
                pin=head.Put(Tool("save","锁定当前作品",()=>Lock(!frozen),Ink,16),1);
                position=frame.Docked(Label("",11,Muted).Gap(0,6,0,10),Dock.Top);
                position.FontFamily=Design.Mono;
                frame.Docked(Rule(),Dock.Top);
            }
            var bottom=frame.Docked(new StackPanel(),Dock.Bottom);
            var picture=frame.Put(new Grid().Gap(3,glass?23:14,3,glass?19:14));
            var holder=picture.Put(new Grid { MaxHeight=glass?335:322,MaxWidth=glass?246:231 });
            if(glass)picture.SizeChanged+=(_,_)=>holder.VerticalAlignment=picture.ActualHeight>370?
                VerticalAlignment.Top:VerticalAlignment.Center;
            var placeholder=holder.Put(Icon("book",Muted,45));
            cover=holder.Put(new Border{Child=art,IsHitTestVisible=false,Padding=new(0)});
            // Keep the actual art's aspect ratio, including unusual local book sizes.
            if(glass && (RenderCapability.Tier>>16)>=2)
                cover.Effect=new DropShadowEffect{Color=Design.Color("#082937"),BlurRadius=24,Opacity=.30,ShadowDepth=7};
            RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);
            art.SizeChanged+=(_,_)=>placeholder.Visible(art.Source==null);
            void Select(bool start)
            {
                if(Current!=null) owner.Open(Current,start);
            }
            var photo=picture.Put(Control("",()=>Select(false),glass?"展台封面 · 查看详情":"检视封面 · 查看详情"));
            photo.HorizontalAlignment=HorizontalAlignment.Stretch;photo.VerticalAlignment=VerticalAlignment.Stretch;
            photo.Padding=new(0);
            if(glass)Motion.Lens(photo,holder);
            serial=bottom.Put(Label("",12,Primary,true));
            serial.FontFamily=Design.Mono;
            title=bottom.Put(Label("",glass?22:18,Ink,true,true).Gap(top:7));
            title.LineHeight=glass?31:26; title.MaxHeight=title.LineHeight*2;
            details=bottom.Put(Label("",12,Muted).Gap(top:8));
            if(!sea) bottom.Put(Rule().Gap(0,14,0,0));
            var actions=bottom.Put(Columns(-1,-1).Gap(0,18,0,0));
            read=actions.Put(ActionButton("阅读",()=>Select(true),"book",main:true).Gap(right:4));
            open=actions.Put(ActionButton("详情",()=>Select(false),"layers",outline:true).Gap(4),1);
            foreach(var b in new[]{open,read})
            {
                b.Padding=new(4,8,4,8);
                b.HorizontalAlignment=HorizontalAlignment.Stretch;
                AutomationProperties.SetName(b,(glass?"横幅 · ":"检视 · ")+(b==read?"阅读":"查看详情"));
            }
            var arrows=bottom.Put(Columns(0,-1,0).Gap(0,glass?14:10,0,0));
            left=arrows.Put(Tool("left",glass?"横幅上一部":"检视上一篇",()=>Move(-1),Ink));
            right=arrows.Put(Tool("right",glass?"横幅下一部":"检视下一篇",()=>Move(1),Ink),2);
            var row=arrows.Put(Row(),1); row.HorizontalAlignment=HorizontalAlignment.Center;
            stops=new Border[glass?5:0];
            if(glass)
            {
                for(int i=0;i<5;i++)
                {
                    int slot=i;
                    var mark=stops[i]=new Border{Height=5,CornerRadius=new(3)};
                    var b=row.Put(Control(mark,()=>{index=slot;Update();},"展台作品 "+(slot+1)));
                    b.Padding=new(4,10,4,10);
                }
            }
            else row.Put(Label("逐本查看",12,Muted));
            Panel.Loaded+=(_,_)=>{owner.coverDecoded-=Decoded;owner.coverDecoded+=Decoded;Update(false);};
            Panel.Unloaded+=(_,_)=>{owner.coverDecoded-=Decoded;art.Source=null;};
            Panel.IsVisibleChanged+=(_,_)=>{if(Panel.IsVisible)Update(false);else art.Source=null;};
        }
        void Lock(bool value)
        {
            if(pin==null)return;
            frozen=value;
            pin.Content=Icon(value?"check":"save",value?White:Ink,16);
            pin.Background=Paint(value?Brand:Pale);
            pin.ToolTip=value?"解除检视锁定":"锁定当前作品";
            AutomationProperties.SetName(pin,(string)pin.ToolTip);
            caption.Text=frozen?"检视已锁定":"作品检视";
        }
        internal void Set(Card[] data)
        {
            int? prior=Current?.Id;
            items=glass?data.Take(5).ToArray():data;
            int found=prior.HasValue ? Array.FindIndex(items,c=>c.Id==prior) : -1;
            if(found<0)Lock(false);
            index=glass?Math.Clamp(place.Featured,0,Math.Max(0,items.Length-1)):Math.Max(0,found);
            if(items.Length==0){art.Source=null;return;}
            Update(false);
        }
        internal void Inspect(Card item)
        {
            if(glass || frozen || !Panel.IsVisible || Current?.Id==item.Id)return;
            int found=Array.IndexOf(items,item);
            if(found<0)return;
            index=found; Update();
        }
        void Move(int direction)
        {
            if(items.Length<2)return;
            index=(index+direction+items.Length)%items.Length;
            Update();
            if(!glass && owner.activeTiles is {} grid && owner.scroll is {} viewer)
            {
                double y=grid.RowTop(index);
                if(y<viewer.VerticalOffset || y+grid.RowHeight>viewer.VerticalOffset+viewer.ViewportHeight)
                    viewer.ScrollToVerticalOffset(y);
            }
        }
        void Decoded(string key,BitmapSource value)
        {
            if (Current is {} card && key==PathFor(card) && Panel.IsVisible)art.Source=value;
        }
        void Update(bool animate=true)
        {
            if(Current is not {} card)return;
            if(glass)place.Featured=index;
            position.Text=glass ? $"{index+1:00}  /  {items.Length:00}" : $"NO. {index+1:000}    /    {items.Length:000}";
            title.Text=card.Title;title.ToolTip=card.Title;
            serial.Text=LocalBooks.Independent(card.Id)?"本地书架":"#"+card.Id;
            details.Text=owner.LanguageFor(card)+"   ·   "+card.NumPages+" 页"+(card.NumFavorites>0?"   ·   "+Count(card.NumFavorites)+" 收藏":"");
            details.ToolTip=details.Text;
            open.ToolTip="查看详情 · "+card.Title;
            read.ToolTip="阅读 · "+card.Title;
            left.IsEnabled=right.IsEnabled=items.Length>1;
            art.Source=owner.session.Pictures.Thumbnail(PathFor(card));
            for(int i=0;i<stops.Length;i++)
            {
                var mark=stops[i];
                if (mark.Parent is Button b)b.Visible(i<items.Length);
                mark.Width=i==index?21:6;mark.Background=Paint(i==index?Primary:Quiet);
            }
            if (animate)
            {
                Motion.Fade(art,.48); Motion.Fade(title,.48);
                if (glass && Design.Strength>=2)Motion.Pop(cover);
            }
        }
    }
}
