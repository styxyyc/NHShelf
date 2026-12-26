namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    enum Work { Sync, Download, Prepare, Search, Labels, Verify }
    readonly Dictionary<Work,CancellationTokenSource> jobs = [];
    internal bool Busy => jobs.Count!=0;
    bool Running(Work kind) => jobs.ContainsKey(kind);
    internal bool Syncing => Running(Work.Sync);
    internal bool PreparingNames => Running(Work.Prepare);
    internal bool Downloading => Running(Work.Download);
    internal bool QueueBusy => Downloading || PreparingNames;
    internal bool FolderInUse => QueueBusy || Running(Work.Verify);
    internal bool AccountInUse => Syncing || Downloading || EditingFavorites;

    // The user can stay in this form while a job settles. Only the conflicting
    // controls change state. A render here would discard unfinished input.
    Action? refreshManagement;
    void GuardManagement(Control control,Func<bool> available,string explanation)
    {
        var normal=control.ToolTip;
        ToolTipService.SetShowOnDisabled(control,true);
        void Refresh()
        {
            bool enabled=available();
            control.IsEnabled=enabled;
            control.ToolTip=enabled?normal:explanation;
        }
        refreshManagement+=Refresh;
        Refresh();
    }
    void Stop(Work kind) => jobs.GetValueOrDefault(kind)?.Cancel();
    internal void PauseSync() => Stop(Work.Sync);
    internal void PauseQueue() => Stop(PreparingNames ? Work.Prepare : Work.Download);
    internal void NetworkChanged(Feature feature,bool enabled)
    {
        rates.Network.Disabled = Settings.DisabledNetwork;
        if (feature is Feature.Metadata or Feature.Pictures)
        {
            signature="";
            cacheStop?.Cancel();
            if (feature==Feature.Pictures && !enabled) StopOfferCovers();
            KickCache();
        }
        if (enabled) return;
        switch(feature)
        {
            case Feature.Sync: PauseSync(); break;
            case Feature.LiveFavorites: if(automaticFavorites)PauseSync();CancelProjection();break;
            case Feature.Download: Stop(Work.Download); break;
            case Feature.Package:
            case Feature.Pages:
                if (protocol==feature || protocol==Feature.None && Downloading &&
                    (feature==Feature.Pages)==(db.ResumeMode is "pages" or "one-pagewise")) Stop(Work.Download);
                break;
            case Feature.Metadata: Stop(Work.Prepare); Stop(Work.Labels); break;
            case Feature.Browse:
            case Feature.Search: if (searchPurpose==feature) Stop(Work.Search); break;
            case Feature.Explore: StopExplore(); break;
        }
    }
    internal void PauseNetwork()
    {
        CancelProjection();
        foreach(var kind in jobs.Keys.Where(k=>k!=Work.Verify).ToArray())Stop(kind);
        cacheStop?.Cancel(); StopOfferCovers(); StopExplore();
    }
    internal void ResumeNetwork(){ signature="";KickCache(); }
    internal void SetAutomaticCache(bool value)
    {
        db.AutoCache=value;
        if (!value){cacheStop?.Cancel();if (offerBackground) StopOfferCovers();if(cacheStop==null)KickCache();}
        else ResumeNetwork();
        SaveChanges();
    }
    void StopAll()
    {
        foreach (var job in jobs.Values.ToArray()) job.Cancel();
    }

    // Status and command updates belong to the originating page. Finishing a
    // download while a different page is open never calls Render on that page.
    void WorkChanged(Work kind, string message)
    {
        Nav();
        if (away) return;
        bool visible = view switch
        {
            0 => kind==Work.Search, 1 => kind is Work.Sync or Work.Labels,
            4 => kind is Work.Download or Work.Prepare, 5 => kind==Work.Verify,
            _ => false
        };
        if (visible)
        {
            if (nativeList!=null)
            {
                nativeList.UpdateCommands();
                if (!Running(kind) || kind==Work.Sync) nativeList.Request(false);
            }
            else if (queueSurface!=null) queueSurface.Update(!QueueBusy || kind==Work.Prepare);
            else Render();
            Note(message);
        }
        else if (kind==Work.Download && !Downloading && nativeList!=null)
        {
            if (view==5 || view==1 && filter is 1 or 2 or 3) nativeList.Request(false);
        }
        refreshDetail?.Invoke();
    }

    async Task Run(Work kind, Func<CancellationToken, Task<string>> action)
    {
        if (shutting || Running(kind)) return;
        if (kind==Work.Labels && OfflineTask(Feature.Metadata)) return;
        using var job = new CancellationTokenSource();
        jobs.Add(kind,job);
        string message = kind switch
        {
            Work.Sync=>"正在核对收藏…", Work.Download=>"正在准备下载…", Work.Search=>"正在搜索…",
            Work.Verify=>"正在校验文件…", _=>"正在补全资料…"
        };
        try
        {
            if (InDrawer && kind is Work.Sync or Work.Download) ClosePane();
            WorkChanged(kind,message);
            using var use = NetworkScope.Enter(kind switch
            {
                Work.Sync=>Feature.Sync, Work.Download=>Feature.Download, Work.Search=>Feature.Search,
                Work.Prepare or Work.Labels=>Feature.Metadata, _=>Feature.None
            });
            message=await action(job.Token);
        }
        catch (OperationCanceledException)
        {
            message=kind switch
            {
                Work.Sync=>"收藏同步已暂停，可从「我的收藏」恢复。",
                Work.Download when protocol==Feature.Package=>"整包下载已暂停，任务保留在队列。继续时会重新申请整包。",
                Work.Download when protocol==Feature.Pages=>"下载已暂停，已保存完整缓存页。",
                Work.Download=>"下载已暂停，任务保留在队列。",
                Work.Search=>"已停止搜索。", Work.Verify=>"已停止校验。", _=>"已停止补全资料。"
            };
        }
        catch (Exception ex)
        {
            message=ex.Message;
            if (kind==Work.Download && active>0) db.Errors[active]=message;
        }
        finally
        {
            bool liveCheck=kind==Work.Sync && automaticFavorites;
            jobs.Remove(kind);
            recentWork[kind]=Mobile.MobileHost.SafeMessage(message);
            if (kind==Work.Sync)
            {
                liveIds=null; replacingAccount=false; syncEdits.Clear();
                if (!shutting)
                {
                    if(automaticFavorites)
                    {
                        if(syncComplete)
                        {
                            checkedFavorites=DateTimeOffset.UtcNow;
                            checkMessage=message+" · "+DateTime.Now.ToString("HH:mm");
                        }
                        else
                        {
                            if(db.CursorState?.Next<=1)db.CursorState=null;
                            checkMessage=(Paused?"已暂停 · ":"本机记录 · ")+message;
                        }
                    }
                    else
                    {
                        if(syncComplete)checkedFavorites=DateTimeOffset.UtcNow;
                        checkMessage=message;
                    }
                    db.LastSync=DateTime.Now.ToString("MM-dd HH:mm:ss")+"   "+message;
                    if (away && !automaticFavorites) host?.Notice(syncComplete?$"已核对 {updates} 本收藏":"同步未完成，可到我的收藏查看进度。");
                    if (syncComplete) InvalidateFavorites();
                    else if(liveCheck)host?.FavoriteEvidenceUpdated();
                }
                automaticFavorites=false;
            }
            if (kind is Work.Download or Work.Prepare) { active=0; progress=""; }
            if (!shutting)
            {
                if(liveCheck)SaveChanges();else Save();
                WorkChanged(kind,message);
                if (kind==Work.Sync) KickCache();
            }
        }
    }
}
