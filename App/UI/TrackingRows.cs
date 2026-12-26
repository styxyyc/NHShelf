using NativeShelf.Bookshelf;
using static NativeShelf.UI.Elements;
using Card=NativeShelf.Core.Card;

namespace NativeShelf.UI;

public partial class Shell
{
    string TrackingImage(Card c)
    {
        if((Pref.Offline||!MediaAddress.ValidPath(c.Thumbnail))&&File.Exists(Store.Find(c.Id)?.File))
            return Packages.LocalPath(c.Id,1);
        return c.Thumbnail;
    }
    FrameworkElement ArtistRow(ArtistWatch watch,CancellationToken ct,Action unread)
    {
        var row=Columns(-1,0);
        var a=watch.Artist;
        var left=Columns(64,-1);
        var newest=watch.Latest.FirstOrDefault();
        if(newest?.Thumbnail is {Length:>0} path)PhotoSlot(left,Photo(TrackingImage(newest),true,156,ct),52,72);
        else left.Put(Box(Icon("user",Primary,22),Tint,22,11)).HorizontalAlignment=HorizontalAlignment.Center;
        var text=left.Put(new StackPanel().Gap(12),1);
        text.VerticalAlignment=VerticalAlignment.Center;
        text.Put(SelectableLabel(a.Name,16,Ink,true));
        text.Put(SelectableLabel(newest==null?watch.Checked==default?"等待首次检查":"暂无公开作品":"最新  ·  "+newest.Title,13,Muted).Gap(top:3));
        text.Put(Label(AsOf(watch.Checked),12,Quiet).Gap(top:2));
        row.Put(NavigationRow(left,()=>Go(TagRoute(a)),"查看 "+a.Name+" 的全部作品"));
        var tools=row.Put(Row().Gap(7,0,4),1);
        if(watch.Unread.Length>0)
            tools.Put(ActionButton(watch.Unread.Length+" 本新作",unread,active:true).Gap(right:6));
        tools.Put(ActionButton("全部作品",()=>Go(TagRoute(a)),"books",outline:true));
        var extra=tools.Put(Tool("more","管理关注").Gap(left:6));
        extra.Click+=(_,_)=>{
            List<(string,Action,bool)> choices=[];
            if(watch.Unread.Length>0)choices.Add(("全部标为已读",()=>ReadArtist(a.Id),false));
            choices.Add(("取消关注",()=>ToggleFollow(a),false));
            Menu(extra,choices);
        };
        return Box(row,Surface,11,6,Line);
    }
    FrameworkElement UpdateRow(ArtistWatch watch,Card card,CancellationToken ct)
    {
        var row=Columns(-1,0);
        var left=Columns(64,-1);
        PhotoSlot(left,Photo(TrackingImage(card),true,156,ct),52,72);
        var text=left.Put(new StackPanel().Gap(12),1);
        text.VerticalAlignment=VerticalAlignment.Center;
        text.Put(SelectableLabel(watch.Artist.Name,12,Primary,true));
        text.Put(SelectableLabel(card.Title,15,Ink,true).Gap(top:2));
        text.Put(SelectableLabel($"#{card.Id}   ·   {LanguageFor(card)}   ·   {card.NumPages} 页",12,Quiet).Gap(top:2));
        row.Put(NavigationRow(left,()=>{ReadArtist(watch.Artist.Id,card.Id);Open(card);},card.Title));
        var tools=row.Put(Row().Gap(6,0,6),1);
        tools.Put(ActionButton("标为已读",()=>ReadArtist(watch.Artist.Id,card.Id),"check",outline:true));
        tools.Put(SelectionControl(card).Gap(left:7));
        return Box(row,Surface,11,6,Line);
    }

    internal void MuteSeries(SeriesPlan plan,bool mute)
    {
        if(mute)Track.Muted.UnionWith(plan.Members);
        else Track.Muted.ExceptWith(plan.Members);
        Desk.SaveTracking();revision++;_=LocalOverview();
        Note(mute?"已忽略这个系列，可在「已忽略」中恢复":"已恢复系列检查");
    }
    FrameworkElement CompletionRow(SeriesPlan plan,SeriesPage? page,string section,CancellationToken ct)
    {
        var row=Columns(-1,0);
        bool ignored=section=="已忽略";
        string target=section switch
        {
            "有其他版本" when page?.Versions>0=>"其他版本",
            "有其他版本"=>"合集",
            "待核对" when page?.Reviews>0=>"待核对",
            _=>"全部"
        };
        var seed=plan.Seed;
        var left=Columns(74,-1);
        var card=seed.Book.Info;
        PhotoSlot(left,Photo(TrackingImage(card),true,172,ct),65,90);
        var text=left.Put(new StackPanel().Gap(13),1);
        text.VerticalAlignment=VerticalAlignment.Center;
        int due=page?.Needed.Length??0;
        text.Put(SelectableLabel(seed.Title,16,Ink,true));
        var line=new List<string>();
        if(seed.Artist.Length!=0)line.Add(seed.Artist);
        line.Add(page is not null&&page.OwnedParts>0&&page.OwnedParts<plan.Members.Length?$"已收藏 {page.OwnedParts} 集（{plan.Members.Length} 本）":$"已收藏 {plan.Members.Length} 本");
        if(page?.Versions>0)line.Add($"其他版本 {page.Versions}");
        if(page?.Collections>0)line.Add($"合集 {page.Collections}");
        if(page?.Reviews>0)line.Add($"待核对 {page.Reviews}");
        text.Put(Label(string.Join("   ·   ",line),13,Muted).Gap(top:3));
        string hint=due>0?"可补  "+string.Join("  /  ",page!.Needed.Take(5).Select(h=>h.Title.PartName))+(due>5?"  …":""):
            page?.Missing.Length>0?page.Missing:page?.Reviews>0?"有待核对的作品":AsOf(plan.Checked)+(plan.Partial?" · 部分结果":"");
        if(section=="待核对"&&page!=null)
            hint=page.Missing.Length!=0?page.Missing:page.Items.FirstOrDefault(x=>!x.Hidden&&x.Kind==Relation.Possible)?.Reason??hint;
        else if(target=="其他版本")hint="点开可比较译本、修订版和页数";
        else if(target=="合集")hint="查看合订范围，确认哪些分集已经收录";
        bool showDue=due>0&&target=="全部"&&section!="待核对"&&!ignored;
        text.Put(Label(ignored?"已停止自动检查":hint,12,showDue?Primary:Quiet).Gap(top:6));
        string action=target switch
        {
            "其他版本"=>"查看版本","合集"=>"查看合集","待核对"=>"去核对",
            _ when section=="待核对"=>"查看缺号",
            _=>showDue?$"待补 {due} 本":"查看系列"
        };
        void OpenSection()=>FindSeries(seed.Book,target);
        row.Put(NavigationRow(left,OpenSection,seed.Title+" · "+action));
        var tools=row.Put(Row().Gap(8,0,6),1);
        if(ignored)tools.Put(ActionButton("恢复检查",()=>MuteSeries(plan,false),"reload",outline:true));
        else
        {
            tools.Put(ActionButton(action,OpenSection,"right",active:showDue,outline:!showDue));
            var extra=tools.Put(Tool("more","系列选项").Gap(left:6));
            extra.Click+=(_,_)=>Menu(extra,[("查看作品详情",()=>Open(card),false),("忽略这个系列",()=>MuteSeries(plan,true),false)]);
        }
        return Box(row,Surface,11,7,Line);
    }
}
