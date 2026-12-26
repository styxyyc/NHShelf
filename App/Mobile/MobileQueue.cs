using NativeShelf.Mobile;
using CoreCard=NativeShelf.Core.Card;

namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    void StartMobileDownload(int? id,bool retry,bool pages)
    {
        if(QueueBusy||shutting||replacingAccount)throw new UserError("当前任务正在运行，请稍后重试。");
        if(Settings.Offline)throw new UserError("电脑处于离线模式。");
        if(CannotDownload||pages&&Disabled(Feature.Pages))throw new UserError(DownloadHint);
        if(id==null&&!db.Queue.Any(n=>!retry||db.Errors.ContainsKey(n)))throw new UserError("没有符合条件的下载任务。");
        if(!pages&&!PageOnly&&key=="")throw new UserError("请在电脑端连接官网账号，或选择逐页续传。");
        retryFailed=retry;
        DownloadBooks(id,pages||PageOnly?"":key,fromMobile:true);
    }
    void EditMobileName(MobileRequest r)
    {
        if(QueueBusy)throw new UserError("请先暂停任务。");
        int id=r.SiteId();
        if(!db.Queue.Contains(id))throw new UserError("该任务已不在队列中。");
        if(!r.On)db.Naming.Edits.Remove(id);
        else
        {
            var edit=r.Edit??throw new UserError("缺少文件名。");
            string a=QueueTitle.Clean(edit.Author),s=QueueTitle.Clean(edit.Series);
            string p=QueueTitle.Clean(edit.Part),w=QueueTitle.Clean(edit.Work);
            var issue=QueueTitle.ManualIssue(p);
            if(a.Length==0||s.Length==0&&w.Length==0)throw new UserError("请填写作者和作品名。");
            if((p.Length==0)!=(s.Length==0)||p.Length>0&&issue==null)
                throw new UserError("系列名和集数需一起填写。集数可用 1、2.5 或番外篇。");
            var prior=db.Naming.Edits.GetValueOrDefault(id);
            var current=db.NameFor(id);
            bool same=(prior?.AutomaticSeries??true)&&s==current.Series&&(issue?.Label??"")== (current.Part?.Label??"");
            var value=new QueueEdit(a,s,p,w,(prior?.AutomaticAuthor??true)&&a==current.Author,same,
                same&&(prior?.AutomaticWork??true)&&w==current.Work);
            if(!value.AutomaticAuthor||!value.AutomaticSeries||!value.AutomaticWork)db.Naming.Edits[id]=value;
        }
        db.PlanQueue();UpdateMobileLibrary();
    }
    void ChangeMobileNames(NameOptions value)
    {
        if(QueueBusy)throw new UserError("请先暂停任务。");
        Dictionary<string,string> map=[];
        HashSet<string> seen=[];
        foreach(var line in value.Aliases.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            var parts=line.Replace('＝','=').Split('=').Select(QueueTitle.Clean).ToArray();
            if(parts.Length!=2||parts.Any(p=>p.Length>100||!QueueTitle.IsCredit(p))||!seen.Add(QueueTitle.Fold(parts[0])))
                throw new UserError("请按「原署名 = 统一名」填写，每行一个，不能重复。");
            map.Add(parts[0],parts[1]);
        }
        if(value.Pattern.Any(char.IsControl)||value.Pattern.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new UserError("模板不能包含路径或无效文件名字符。");
        db.FilenamePattern=string.IsNullOrWhiteSpace(value.Pattern)?"{id} - {title}":value.Pattern.Trim();
        var names=db.Naming;
        names.Smart=value.Smart;names.Sort=value.Sort;names.ChineseFirst=value.ChineseFirst;
        names.ManualOrder=false;names.Aliases=map;
        db.PlanQueue();UpdateMobileLibrary();
    }

    void ChangeMobileQueue(MobileRequest r)
    {
        if(r.View=="pause"){PauseQueue();return;}
        if(r.View=="recover")
        {
            if(engine.Transfers.LastOrDefault()?.RequestRecovery()!=true)throw new UserError("当前连接暂不能续传。");
            return;
        }
        if(r.View=="endWait")
        {
            if(!engine.ResumeDelay())throw new UserError("服务器指定的等待时间尚未结束，或当前无需等待。");
            return;
        }
        if(r.View=="first")
        {
            if(!db.Queue.Contains(r.Id)||r.Id==active)throw new UserError("无法移动该任务。");
            PrioritizeWaiting(r.Id);return;
        }
        if(QueueBusy)throw new UserError("请先暂停下载或补全资料。");
        switch(r.View)
        {
            case "start":case "retry":case "pages":
                r.Confirmed();StartMobileDownload(null,r.View=="retry",r.View=="pages");return;
            case "clear":
                r.Confirmed();db.Queue.Clear();db.Errors.Clear();db.ResumeMode="";break;
            case "remove":
                r.Confirmed();db.Queue.Remove(r.Id);db.Errors.Remove(r.Id);break;
            case "position":
                if(!db.Queue.Contains(r.Id))throw new UserError("该任务已不在队列中。");
                db.MoveInQueue(r.Id,r.Index);break;
            case "automatic":
                db.Naming.Sort=true;db.Naming.ManualOrder=false;db.PlanQueue();break;
            case "prepare":
                if(Settings.Offline||Disabled(Feature.Metadata))throw new UserError("请先开启补全资料与标签。");
                PreviewQueueNames();return;
            default: throw new UserError("不支持此下载操作。");
        }
        UpdateMobileLibrary();
    }
    internal object MobileQueue(MobileRequest r,Func<CoreCard,MobileCard> card)
    {
        const int size=30;
        switch(r.Op)
        {
            case "transfer":ChangeMobileQueue(r);return new {ok=true};
            case "diagnostics":
                var meters=engine.Transfers.Reverse().ToArray();
                return new {items=meters.Select(m=>m.Description()).ToArray(),hint=meters.FirstOrDefault()?.Hint(),
                    recover=meters.FirstOrDefault()?.CanRequestRecovery??false};
            case "naming":
                if(r.Naming!=null)ChangeMobileNames(r.Naming);
                return new NameOptions(db.SmartNames,db.Naming.Sort??db.SmartNames,db.Naming.ChineseFirst,
                    string.Join("\n",db.Naming.Aliases.Select(p=>p.Key+" = "+p.Value)),db.FilenamePattern);
            case "rename":EditMobileName(r);return new {ok=true};
            case "downloadLog":
            {
                IEnumerable<CompletedBook> rows=CompletedRows();
                rows=r.Order=="name"?rows.OrderBy(b=>Path.GetFileName(b.Filename),QueueNames.Natural):rows.OrderByDescending(b=>b.Time);
                var found=rows.Where(h=>r.Query==""||db.Item(h.Id).Match(r.Query)||
                    Path.GetFileName(h.Filename).Contains(r.Query,StringComparison.OrdinalIgnoreCase)).ToArray();
                return new {items=found.Skip((r.Page-1)*size).Take(size).Select(h=>new
                    {item=card(CardFor(h.Id)),filename=Path.GetFileName(h.Filename),h.Mode,h.Time,h.Bytes}).ToArray(),
                    total=found.Length,pages=(found.Length+size-1)/size,page=r.Page};
            }
        }
        int total=db.Queue.Count;
        int page=Math.Min(r.Page,Math.Max(1,(total+size-1)/size));
        if(!QueueBusy&&db.PlanQueue())SaveChanges();
        var items=db.Queue.Skip((page-1)*size).Take(size).Select((id,i)=>{
            var info=db.Item(id);var name=db.NameFor(id);
            return new {index=(page-1)*size+i,item=card(ToCard(info)),
                edit=new NameEdit(name.Author,name.Series,name.Part?.Label??"",name.Work),
                custom=db.Naming.Edits.ContainsKey(id),filename=Path.GetFileName(Engine.Filename(db,id,info.Name())),
                error=MobileHost.SafeMessage(db.Errors.GetValueOrDefault(id))};
        }).ToArray();
        return new
        {
            items,total,pages=(total+size-1)/size,page,active,progress=MobileHost.SafeMessage(progress),eta,
            waiting=db.Until>DateTimeOffset.UtcNow && engine.ServerUntil<=DateTimeOffset.UtcNow,
            errors=db.Queue.Count(db.Errors.ContainsKey),QueueBusy,PreparingNames,PageOnly,CannotDownload,
            db.AutoOrder,db.SmartNames,DownloadHint,selected=SelectedCount,
            message=recentWork.GetValueOrDefault(Work.Download),prepared=recentWork.GetValueOrDefault(Work.Prepare)
        };
    }
}
