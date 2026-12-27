using NativeShelf.Bookshelf;
using static NativeShelf.UI.Elements;

namespace NativeShelf.UI;

public partial class Shell
{
    internal sealed record SeriesRow(SeriesHit Hit,SeriesHit[] Versions,bool Child=false,bool Expanded=false);
    internal static SeriesRow[] GroupSeries(SeriesPage page,Place at)
    {
        List<SeriesRow> rows=[];
        foreach(var group in page.Items.GroupBy(h=>h.Group))
        {
            var shown=group.Where(h=>!h.Hidden).OrderByDescending(h=>h.Kind==Relation.Source)
                .ThenByDescending(h=>h.Saved).ThenByDescending(h=>h.Suggest).ThenByDescending(h=>h.Preferred).ToArray();
            if(at.Section is "全部" or "待补")
            {
                if(shown.Length==0)continue;
                var head=shown[0];
                if(at.Section=="待补"&&!head.Suggest)continue;
                bool open=at.ExpandedParts.Contains(head.Group);
                rows.Add(new(head,shown,Expanded:open));
                // Keep the source and every saved gallery visible, even when
                // multiple translations of one installment are collapsed.
                foreach(var item in shown.Skip(1))
                    if(open||at.Section=="全部"&&item.Saved)rows.Add(new(item,shown,true));
            }
            else
            {
                foreach(var item in group.Where(h=>at.Section switch
                {
                    "已收藏"=>h.Saved,
                    "已忽略"=>h.Hidden,
                    "其他版本"=>h.Alternative,
                    "合集"=>!h.Hidden&&h.Kind==Relation.Collection,
                    "待核对"=>!h.Hidden&&h.Kind==Relation.Possible,
                    _=>false
                }))rows.Add(new(item,shown));
            }
        }
        return [..rows];
    }
    // These controls affect only the local grouping and suggestion. All
    // writes to favorites and the download queue have separate entry points.
    void ChangeSeries(Action<SeriesChoices> edit,string message,CancellationToken ct)
    {
        if(ct.IsCancellationRequested||Route.Area!=Area.Series)return;
        var state=Track;
        var old=state.Choices;
        var next=old.Capture();edit(next);state.Choices=next;
        try{Desk.SaveTracking();}
        catch(Exception error){state.Choices=old;Note(UserError.Explain(error));return;}
        revision++;
        RefreshSeriesChoices();
        Note(message);
    }
    void RefreshSeriesChoices()
    {
        if(refreshSeriesMarks!=null)Ready=refreshSeriesMarks();
        _=LocalOverview();
    }
    void SeriesOptions(Panel tools,SeriesRow row,SeriesPage page,Place at,CancellationToken ct,Action refresh,bool loading)
    {
        var hit=row.Hit;
        if(hit.Hidden)return;
        if(row.Versions.Length>1)
        {
            if(!row.Child && at.Section is ("全部" or "待补") && row.Versions.Skip(1).Any(h=>!h.Saved))
            {
                var versions=tools.Put(ActionButton(row.Expanded?"收起版本":$"共 {row.Versions.Length} 版",()=>
                {
                    if(!at.ExpandedParts.Add(hit.Group))at.ExpandedParts.Remove(hit.Group);
                    refresh();
                },row.Expanded?"up":"down",active:row.Expanded).Gap(left:3));
                versions.Padding=new(8,4,8,4);
                versions.ToolTip=row.Expanded?"只保留当前作品和已收藏版本":"展开这一集的其余版本";
            }
            if(!hit.Saved&&!row.Versions.Any(h=>h.Saved||h.Kind==Relation.Source)&&
                (row.Child||at.Section=="其他版本"||hit.Preferred))
            {
                var prefer=tools.Put(ActionButton(hit.Preferred?"取消首选":"设为首选",()=>
                {
                    ChangeSeries(c=>c.Prefer(row.Versions.Select(v=>v.Id),hit.Preferred?0:hit.Id),
                        hit.Preferred?"已恢复自动选择版本":"已记住首选版本，已有队列和已选清单不变",ct);
                },active:hit.Preferred).Gap(left:3));
                prefer.Padding=new(8,4,8,4);
                prefer.ToolTip=hit.Preferred?"恢复自动选择版本":"补全时优先使用此版本";
                prefer.IsEnabled=!loading;
            }
        }
        if(hit.Kind==Relation.Source||hit.Saved||hit.Title.IsSample||hit.Title.Compilation||
            page.Seed.Ambiguous||page.Seed.IsSample||page.Seed.Compilation)return;
        if(hit.Corrected||Track.Choices.Corrections.ContainsKey(hit.Id))
        {
            var undo=tools.Put(ActionButton("撤销修正",()=>ChangeSeries(c=>c.Corrections.Remove(hit.Id),"已恢复自动识别",ct)).Gap(left:4));
            undo.Padding=new(7,4,7,4);
            undo.IsEnabled=!loading;return;
        }
        var correction=tools.Put(ActionButton("纠错",null,"down").Gap(left:4));
        correction.Padding=new(7,4,7,4);
        correction.IsEnabled=!loading;
        correction.ToolTip="修正分集关系，仅保存在本机";
        correction.Click+=(_,_)=>
        {
            void Set(bool edition)
            {
                string group=page.Items.First(h=>h.Kind==Relation.Source).Group;
                if(edition)at.ExpandedParts.Add(group);
                if(at.Section!="全部"){at.Section="全部";at.Offset=0;}
                ChangeSeries(c=>c.Corrections[hit.Id]=new(page.Seed.Id,edition),
                    edition?"已归入当前作品的其他版本，可在展开的版本中撤销":"已单独计为一集，可随时撤销",ct);
            }
            var menu=new ContextMenu{PlacementTarget=correction,Placement=PlacementMode.Bottom,Padding=new Thickness(5)};
            void Add(string name,bool edition)
            {
                var item=new MenuItem{Header=name,Padding=new Thickness(10,7,14,7)};
                item.Click+=(_,_)=>{menu.IsOpen=false;Set(edition);};
                menu.Items.Add(item);
            }
            Add($"与当前作品 #{page.Seed.Id} 是同一集",true);
            Add("单独算一集",false);
            Elements.StyleMenu(menu,correction);
            correction.ContextMenu=menu;menu.IsOpen=true;
        };
    }
}
