using NativeShelf.Mobile;

namespace NativeShelf.UI;

public partial class Shell
{
    void MobileNetwork(Feature feature,bool enabled)
    {
        switch(feature)
        {
            case Feature.None:throw new UserError("不支持此设置。");
            case Feature.AutoAuthors:AutomaticChecks(Area.Following,enabled);return;
            case Feature.AutoSeries:AutomaticChecks(Area.Completion,enabled);return;
            case Feature.Cache:Desk.SetAutomaticCache(enabled);return;
            case Feature.Hover:Track.Hover=enabled;Desk.SaveTracking();return;
            case Feature.Preload:Pref.Preload=enabled;return;
            case Feature.Favorite when !enabled&&(Desk.EditingFavorites||changing.Count>0):
                throw new UserError("正在确认收藏结果，请稍后再关闭。");
            default:SetNetwork(feature,enabled);return;
        }
    }
    bool MobileEnabled(Feature feature)=>feature switch
    {
        Feature.AutoAuthors=>AutomaticFor(Area.Following),Feature.AutoSeries=>AutomaticFor(Area.Completion),
        Feature.Cache=>Desk.Books.AutoCache,Feature.Hover=>Track.Hover,Feature.Preload=>Pref.Preload,
        _=>!Desk.Disabled(feature)
    };
    async Task<object> MobileSettings(MobileRequest r,CancellationToken ct)
    {
        var db=Desk.Books;
        if(r.Op=="setting")
        {
            switch(r.View)
            {
                case "network":
                    if(!Enum.TryParse<Feature>(r.Name,false,out var feature)||!Enum.IsDefined(feature)||r.Name!=feature.ToString())
                        throw new UserError("没有这个联网开关。");
                    MobileNetwork(feature,r.On);break;
                case "offline":
                    if(Desk.EditingFavorites||changing.Count>0)throw new UserError("正在确认收藏，请稍后切换联网状态。");
                    Pref.Offline=Api.Http.Offline=r.On;
                    if(r.On){Desk.PauseNetwork();CancelPublicTasks();}
                    else {Desk.ResumeNetwork();ScheduleTracking(8);}
                    ClearViews(keepPosition:true);DrawNav();break;
                case "resume":Pref.ResumeShelf=r.On;break;
                case "autoLoad":Pref.AutoLoad=r.On;break;
                case "disk" when r.Level is 128 or 256 or 512 or 1024 or 2048 or 4096 or 8192:
                    Artwork.DiskMB=Pref.DiskMB=r.Level;
                    _=Task.Run(Artwork.Prune);
                    break;
                case "clear":
                    r.Confirmed();ClearViews();Store.ClearCache();
                    await Task.Run(Artwork.Clear,ct);ct.ThrowIfCancellationRequested();
                    break;
                case "autoResume":db.AutoResume=r.On;break;
                case "covers":db.Covers=r.On;break;
                case "cacheSamples":db.CacheSamples=r.On;break;
                case "interval":Desk.MobileInterval(r.Level,r.Index);break;
                default:throw new UserError("设置项目或参数无效。");
            }
            Store.SaveSettings();Desk.MobileSaveOptions();
            if(Route.Area==Area.Settings){Snapshot();Start();}
            return new {ok=true};
        }
        long usage=-1;
        try{usage=await Task.Run(Artwork.Size,ct);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){ }
        ct.ThrowIfCancellationRequested();
        return new
        {
            connected=Api.Authorized,demo=IsPreview,Pref.Offline,Pref.ResumeShelf,Pref.AutoLoad,Pref.DiskMB,
            db.AutoResume,db.Covers,db.CacheSamples,db.Gap,db.Between,usage,
            network=Enum.GetValues<Feature>().Where(f=>f!=Feature.None)
                .Select(f=>new {name=f.ToString(),title=NetworkScope.Label(f),on=MobileEnabled(f)}).ToArray()
        };
    }
}
