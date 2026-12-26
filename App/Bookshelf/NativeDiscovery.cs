using NativeShelf.UI;
using E = NativeShelf.UI.Elements;
using static NativeShelf.UI.Elements;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    // Keep the trail and its cancellation lifetime in ExploreFlow. The
    // containing shell supplies the same visual language and reader tab.
    Button DiscoveryButton(string text, Action? run, string icon="", bool primary=false,
        bool selected=false, bool outline=false)
    {
        var b = ActionButton(text, run, icon, primary, selected, outline);
        b.Style = (Style)host!.FindResource(typeof(Button));
        return b;
    }
    void NativeExploreHeader(Feed feed, Trail? trail, bool refresh)
    {
        if(Filling && trail!=null)
        {
            var stop=tools.Put(DiscoveryButton("停止补充",()=>{
                trail.Preliminary=false;StopExplore();db.SaveExplore(home);Note("");Render();
            }, "close").Gap(right:6));
            stop.ToolTip="保留当前推荐和浏览进度";
        }
        if(!Reviewing && trail is {Done:false} && !refresh)
        {
            var shuffle=tools.Put(DiscoveryButton("换一批",NewTrail,"shuffle",outline:true).Gap(right:7));
            shuffle.IsEnabled=!LoadingTrail;
        }
        tools.Put(DiscoveryButton("探索记录",()=>ExploreHistory(),"time",outline:true).Gap(right:7));
        tools.Put(DiscoveryButton("推荐偏好",ExploreSettings,"gear",outline:true));
        var line=filters.Put(Columns(-1,0).Gap(bottom:10));
        var modes=E.Row();
        var group=line.Put(E.Box(modes,Pale,10,4));
        group.HorizontalAlignment=HorizontalAlignment.Left;
        foreach (var f in Enum.GetValues<Feed>())
        {
            var icon=f==Feed.Daily?"fire":f==Feed.Favorites?"heart":"book";
            var option=modes.Put(DiscoveryButton(feedNames[(int)f],()=>SelectFeed(f),icon,selected:f==feed));
            option.Background=f==feed?Paint(Surface):Brushes.Transparent;
            option.Padding=new(16,7,16,7);
        }
        var swap=line.Put(E.Row(),1);
        if(feed==Feed.Similar&&!Reviewing)swap.Put(DiscoveryButton("更换作品",ChooseSource,"shuffle",outline:true).Gap(right:6));
        if(Prior!=null)
        {
            var previous=swap.Put(DiscoveryButton(Reviewing?"返回当前队列":"上一队列",TogglePrevious,Reviewing?"forward":"back",selected:Reviewing));
            previous.IsEnabled=!refresh;
        }
    }
    void DrawDiscovery(Trail trail)
    {
        var offer=trail.List[trail.Position];
        var book=db.Item(offer.Id);
        int id=book.Id;
        bool saved=IsSaved(id);
        var layout=body.Put(Columns(0,-1).Gap(0,4,0,12));
        var art=layout.Put(new Grid{Background=Paint(Pale),Cursor=Cursors.Hand,ToolTip="预览内页",VerticalAlignment=VerticalAlignment.Center}.ClipCorners(12));
        art.MouseLeftButtonUp+=(_,_)=>ShowBook(book);
        var placeholder=art.Put(Label(db.Covers?"正在读取封面…":"已关闭封面",13,Muted));
        placeholder.HorizontalAlignment=HorizontalAlignment.Center;
        var image=exploreCover=art.Put(new Image{Height=346,Stretch=Stretch.Uniform});
        var coverHeart=art.Put(host!.CoverHeart(CardFor(id)));
        coverHeart.Margin=new Thickness(0,10,10,0);
        FitExploreCover();
        var info=layout.Put(new StackPanel{VerticalAlignment=VerticalAlignment.Center}.Gap(29,0,6),1);
        var meta=info.Put(Columns(-1,0).Gap(bottom:10));
        string language=host!.LanguageFor(CardFor(book.Id));
        var specs=new List<string>{"#"+id};
        if(book.Pages>0)specs.Add(book.Pages+" 页");
        if(language.Length>0)specs.Add(language);
        if(book.Likes>0)specs.Add(E.Count(book.Likes)+" 收藏");
        meta.Put(SelectableLabel(string.Join("    ·    ",specs),13,Muted));
        meta.Put(Badge($"{trail.Position+1:00}   /   {trail.List.Count:00}",Primary,Tint),1);
        var title=info.Put(SelectableLabel(book.Name(),23,Ink,true,true));
        title.ToolTip=title.Text;title.MaxHeight=title.LineHeight*3;
        var by=new[]{("artist","作者"),("group","社团"),("parody","原作")};
        string credits=string.Join("    ·    ",by.Where(p=>book.Tag(p.Item1).Length>0).Select(p=>p.Item2+"  "+book.Tag(p.Item1)));
        if(credits.Length>0)info.Put(SelectableLabel(credits,13,Muted).Gap(top:7)).ToolTip=credits;
        var topics=info.Put(new WrapPanel{MaxHeight=66,ClipToBounds=true}.Gap(0,13,0,4));
        foreach(string kind in new[]{"character","tag"})
        foreach(string tag in book.Tags.GetValueOrDefault(kind,[]).Take(kind=="tag"?6:2))
        {
            var t=DiscoveryButton(tag,()=>{
                int tagId=db.Labels.FirstOrDefault(p=>p.Value.Type==kind&&p.Value.Name==tag).Key;
                host!.OpenFromQueue(tagId>0?new Route(Area.Tag,Id:tagId,Caption:tag):new Route(Area.Search,kind+":\""+tag+"\""));
            });
            t.Content=SelectableLabel(tag,12,Muted,true);t.Background=Paint(Pale);
            t.ToolTip="按标签浏览 · "+tag;t.MaxWidth=180;t.Padding=new(10,4,10,4);
            topics.Put(t.Gap(0,0,6,6));
        }
        var reason=new StackPanel();
        var head=reason.Put(Columns(-1,0));
        var intro=head.Put(E.Row());
        intro.Put(Icon("compass",Primary,15));intro.Put(Label("推荐理由",13,Primary,true).Gap(7));
        EditionSkip? suggestion=null;
        var compare=head.Put(DiscoveryButton("与收藏对照",()=>{if(suggestion!=null)CompareEdition(suggestion,-1);},selected:true),1);
        compare.Padding=new(8,3,8,3);compare.Visible(false);
        var why=reason.Put(Label(string.Join("     /     ",offer.Why),13,Ink,false,true).Gap(top:5));
        why.ToolTip=why.Text;why.MaxHeight=why.LineHeight*2;
        info.Put(E.Box(reason,Pale,11,15).Gap(0,3,0,16));
        var actions=info.Put(new WrapPanel());
        actions.Put(DiscoveryButton(LastRead(id)>0?"继续阅读":"在线阅读",()=>OpenOnline(id,true),"book",true));
        actions.Put(DiscoveryButton("查看详情",()=>OpenOnline(id),"grid",outline:true));
        bool picked=IsSelected(id);
        var pick=actions.Put(DiscoveryButton(picked?"移出已选":"加入已选",()=>{Toggle(id);Render();},picked?"check":"plus",selected:picked,outline:!picked));
        pick.IsEnabled=Free(id);
        var heart=actions.Put(DiscoveryButton(saved?"已收藏":"收藏到官网",()=>SetFavorite(id,!saved),"heart",selected:saved,outline:!saved));
        heart.IsEnabled=!EditingFavorite(id)&&key!=""&&FavoriteUnavailable==null;
        offerHeart=heart;
        heart.ToolTip=FavoriteUnavailable??(key==""?"请先在设置中连接账号":saved?"取消官网收藏":"保存到官网并标记为喜欢");
        ToolTipService.SetShowOnDisabled(heart,true);
        foreach(Button b in actions.Children) { b.Padding=new(11,8,11,8);b.Margin=new(0,0,7,6); }
        DiscoveryStatus(trail);
        DiscoveryActions(trail, saved);
        paint=new();
        if(db.Covers&&!InDrawer)front=ExploreCovers(trail,image,placeholder,paint.Token,match=>{
            suggestion=match;compare.ToolTip=match.Reason;compare.Visible(true);
        });
    }
    void DiscoveryStatus(Trail trail)
    {
        var line=body.Put(Columns(-1,0));
        var meter=line.Put(new UniformGrid{Rows=1,Columns=trail.List.Count,Height=22});
        for(int i=0;i<trail.List.Count;i++)
        {
            int n=i;
            bool open=(Reviewing||i<=trail.Furthest)&&!Unavailable(trail,i);
            var step=new Border{Background=Paint(i==trail.Position?Primary:i<=trail.Furthest?"#DC91A2":Line),
                Height=5,CornerRadius=new(2.5),Margin=new(0,0,4,0)};
            var hit=meter.Put(Control(step,()=>{trail.Position=n;db.SaveExplore(home);Render();},"回看第 "+(i+1)+" 本"));
            hit.Style=(Style)host!.FindResource(typeof(Button));hit.Height=21;hit.Padding=new(0);
            hit.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            hit.Focusable=hit.IsHitTestVisible=open;
        }
        line.Put(Label($"第 {trail.Round+1} 轮",12,Muted).Gap(13),1);
        string text=Reviewing?"回看时可点击进度条，当前队列的位置会保留":$"从 {trail.Pool} 本候选中推荐";
        if(!Reviewing&&trail.FilteredEditions>0)text+=$"    ·    已跳过 {trail.FilteredEditions} 本同作";
        if(Filling)text+="    ·    正在补充推荐，已看顺序不变";
        if(trail.Status!="")text+="    ·    "+trail.Status;
        if(db.WebChanged||db.CursorState!=null)text+="    ·    收藏正在更新或已暂停";
        else if(db.Favorites.Count==0&&!trail.Status.Contains("暂无收藏"))text+="    ·    打开我的收藏后可过滤已收藏作品";
        var caption=body.Put(Label(text,12,Muted).Gap(top:2));
        caption.ToolTip=text;
        metaSpacer = caption;
        line.ToolTip=text;
        FitExploreCover();
        if(!Reviewing&&trail.FilteredEditions>0)
        {
            caption.Cursor=Cursors.Hand;caption.ToolTip=text+"\n点击查看自动去重记录";
            caption.MouseLeftButtonUp+=(_,_)=>ExploreHistory(4);
        }
    }
    void DiscoveryActions(Trail trail, bool saved)
    {
        int id=trail.Current;
        bool final=trail.Position==trail.List.Count-1&&(!Filling||trail.List.Count>=Picks.Size);
        var next=DiscoveryButton(final?(Reviewing?"完成回看":"完成探索"):"下一本",()=>MoveOffer(1),final?"check":"right",true);
        next.MinWidth=112;next.ToolTip="下一本，不改变偏好    →";Right(bar,next);
        var before=bar.Put(DiscoveryButton("上一本",()=>MoveOffer(-1),"left",outline:true));
        before.IsEnabled=BackIndex(trail)>=0;
        var feedback=bar.Put(E.Row());feedback.HorizontalAlignment=HorizontalAlignment.Center;
        bool liked=Picks.Votes.GetValueOrDefault(id)?.Value==1;
        var like=feedback.Put(DiscoveryButton(liked?"已喜欢":"多推这类",()=>Vote(1),liked?"check":"heart",selected:liked));
        like.ToolTip="仅用于本机推荐，再次点击撤回";
        bool alternate=Picks.OtherEditions.ContainsKey(id);
        if(!saved||alternate)
        {
            var other=feedback.Put(DiscoveryButton(alternate?"已藏同作":"已收藏其他版本",()=>ToggleEdition(id),"layers",selected:alternate));
            other.ToolTip=alternate?"撤销同作标记，保留此前手动点过的喜欢":"联动喜欢并跳过此版本，不改动官网收藏";
        }
        feedback.Put(DiscoveryButton("不感兴趣",()=>Vote(-1),"minus")).ToolTip="减少相似作品，可在探索记录中恢复";
        if(trail.Position>0&&Picks.Hidden(trail.List[trail.Position-1].Id))
        {
            int previous=trail.List[trail.Position-1].Id;
            feedback.Put(DiscoveryButton("撤销",()=>{UndoVote(previous);MoveOffer(-1);},"back",selected:true));
        }
        foreach (Button action in feedback.Children) action.Padding=new(9,7,9,7);
    }
}
