using NativeShelf.Mobile;
using CoreCard=NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    internal object MobileExplore(MobileRequest r,Func<CoreCard,MobileCard> card)
    {
        if(r.Op=="exclusions")
        {
            const int size=48;
            var terms=ExclusionTerms(Picks.ExclusionSet());
            var choices=terms.Where(e=>e.Key.Length<=256&&(r.View==""||r.View==e.Value.type)&&
                e.Value.name.Contains(r.Query.Trim(),StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e=>e.Value.count).ThenBy(e=>e.Value.name,StringComparer.OrdinalIgnoreCase).ToArray();
            return new {page=r.Page,pages=(choices.Length+size-1)/size,total=choices.Length,
                items=choices.Skip((r.Page-1)*size).Take(size)
                    .Select(e=>new {e.Key,e.Value.name,e.Value.type,e.Value.count}).ToArray()};
        }
        if(r.Op=="taste")
        {
            if(r.Taste is {} options)
            {
                var excluded=options.Exclude.Select(s=>s.Trim()).Where(s=>s!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(Picks.Size!=options.Size||Picks.Language!=options.Language||Picks.Variety!=options.Variety||
                    Picks.FilterEditions!=options.FilterEditions||Picks.UseReading!=options.UseReading||!Picks.ExclusionSet().SetEquals(excluded))
                {
                    StopExplore();Picks.Size=options.Size;Picks.Language=options.Language;Picks.Variety=options.Variety;
                    Picks.FilterEditions=options.FilterEditions;Picks.UseReading=options.UseReading;
                    Picks.SetExclusions(excluded);Picks.ChangePreferences();reviewPrevious=false;exploreError="";
                    db.SaveExplore(home);
                    if(ActivePreview)Render();
                }
            }
            return new ExploreOptions(Picks.Size,Picks.Language,Picks.Variety,Picks.FilterEditions,Picks.UseReading,[..Picks.ExclusionSet()]);
        }
        if(r.Op=="exploreHistory")return MobileExploreHistory(r,card);
        if(r.Op=="feedback")
        {
            if(r.View=="undo"){UndoVote(r.SiteId());return new {ok=true};}
            if(r.View=="unmark"){ToggleEdition(r.SiteId(),true);return new {ok=true};}
            if(r.View=="restore"&&Picks.EditionLog.TryGetValue(r.SiteId(),out var skip))
            {
                if(r.On!=Picks.KeepSeparate.Contains(r.Id))KeepEdition(skip);
                return new {ok=true};
            }
            if(r.View=="stop")
            {
                if(preliminary!=null)preliminary.Preliminary=false;
                StopExplore();db.SaveExplore(home);
                if(Journey==null)exploreError="已停止生成。";
            }
            else if(r.View=="previous")
            {
                if(!Reviewing&&Prior==null)throw new UserError("还没有上一队列。");
                StopExplore();replaceTrail=false;exploreError="";reviewPrevious=!Reviewing;
                if(Reviewing&&Prior.Done){Prior.Position=0;db.SaveExplore(home);}
                if(ActivePreview)Render();
            }
            else
            {
                if(LoadingTrail||Journey==null||Journey.Current!=r.Id)throw new UserError("推荐已更新，请重新打开探索页。");
                switch(r.View)
                {
                    case "next":MoveOffer(1);break;
                    case "back":MoveOffer(-1);break;
                    case "like":Vote(1);break;
                    case "dislike":Vote(-1);break;
                    case "edition":ToggleEdition(r.Id);break;
                    default:throw new UserError("不支持此反馈。");
                }
            }
        }
        if(r.Op=="explore"&&r.View!="")
        {
            var feed=r.View switch
            {
                "daily"=>Feed.Daily,"favorites"=>Feed.Favorites,"similar"=>Feed.Similar,
                _=>throw new UserError("推荐类型无效。")
            };
            int seed=feed==Feed.Similar?(r.Id>0?r.SiteId():Picks.Source>0?Picks.Source:RecentSource()):Picks.Source;
            if(feed!=Picks.Mode||seed!=Picks.Source||Reviewing)
            {
                StopExplore();Picks.Mode=feed;Picks.Source=seed;
                reviewPrevious=replaceTrail=false;exploreError="";db.SaveExplore(home);
            }
        }
        string note=Picks.Mode switch
        {
            Feed.Favorites when db.Favorites.Count==0=>"请先打开「我的收藏」，读取你的收藏后再试。",
            Feed.Similar when Picks.Source<1=>"请从详情页选择一本作为推荐起点。",
            _=>""
        };
        if(r.Refresh){StopExplore();reviewPrevious=false;exploreError="";}
        var trail=Journey;
        if(note==""&&!Reviewing&&exploring==null&&exploreError==""&&r.Op=="explore"&&
            (r.Refresh||trail==null||trail.Preliminary&&trail.List.Count<Picks.Size))
        {
            var resume=r.Refresh?null:trail;
            var source=exploring=new();preliminary=resume;
            front=GenerateTrail(null!,resume?.Round??(trail?.Round??-1)+1,source,resume,mobile:true);
        }
        if(trail!=null&&!LoadingTrail)PrepareOffer(trail);
        int id=trail?.Current??0;
        var offer=trail?.List.ElementAtOrDefault(trail.Position);
        return new
        {
            mode=(int)Picks.Mode,source=Picks.Source,reviewing=Reviewing,previous=Prior!=null,busy=exploring!=null,loading=LoadingTrail,
            message=note!=""?note:MobileHost.SafeMessage(exploreError),status=MobileHost.SafeMessage(trail?.Status),
            item=id>0?card(CardFor(id)):null,tags=id>0?LocalTags(id).Take(24).ToArray():[],
            why=offer?.Why??[],liked=Picks.Votes.GetValueOrDefault(id)?.Value==1,edition=Picks.OtherEditions.ContainsKey(id),
            back=trail!=null&&BackIndex(trail)>=0,position=trail?.Position??0,total=trail?.List.Count??0,
            done=trail?.Done==true,round=(trail?.Round??0)+1,filtered=trail?.FilteredEditions??0
        };
    }
    object MobileExploreHistory(MobileRequest r,Func<CoreCard,MobileCard> card)
    {
        const int size=30;
        IEnumerable<int> source=r.View switch
        {
            "restore"=>Picks.EditionLog.OrderByDescending(x=>x.Value.At).Select(x=>x.Key),
            "edition"=>Picks.OtherEditions.OrderByDescending(x=>x.Value.At).Select(x=>x.Key),
            "like" or "dislike"=>Picks.Votes.Where(x=>x.Value.Value==(r.View=="like"?1:-1)).OrderByDescending(x=>x.Value.At).Select(x=>x.Key),
            _=>Picks.Seen.Reverse().Where(x=>Today.DayNumber-x.Value.DayNumber<14&&!Picks.Hidden(x.Key)).OrderByDescending(x=>x.Value).Select(x=>x.Key)
        };
        var ids=source.ToArray();
        var items=ids.Skip((r.Page-1)*size).Take(size).Select(id=>{
            var skipped=Picks.EditionLog.GetValueOrDefault(id);
            return new {item=card(ToCard(db.Items.GetValueOrDefault(id)??skipped?.Candidate??new Manga{Id=id})),
                restored=Picks.KeepSeparate.Contains(id),reason=skipped?.Reason,reference=skipped?.Reference,title=skipped?.ReferenceTitle};
        }).ToArray();
        return new {items,total=ids.Length,pages=(ids.Length+size-1)/size,page=r.Page};
    }
}
