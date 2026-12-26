using NativeShelf.Bookshelf;

namespace NativeShelf.UI;

public partial class Shell
{
    // Author and series checks have independent cancellation and checkpoints.
    async Task RunChecks(Area section,Sweep job)
    {
        var work=job.Stop;
        var ct=work.Token;
        bool automatic=job.Automatic,artists=section==Area.Following,series=section==Area.Completion;
        void Status(string text)=>ChangeTrackingStatus(text,section);
        var state=Track;
        int next=1800,done=0,goal=0,changed=0,skipped=0;
        bool changedBooks=false;
        var lastRefresh=Now;
        var before=Overview.SelectMany(p=>p.Needed).Select(h=>h.Id).ToHashSet();
        var old=state.Artists.Values.SelectMany(w=>w.Unread).ToHashSet();
        var client=new TrackingClient(Api.Http,true,delay=>
        {
            _=Dispatcher.InvokeAsync(()=>
            {
                if(!ct.IsCancellationRequested&&sweeps.GetValueOrDefault(section)==job)
                    Status($"已检查 {done} / {goal} · 为浏览预留请求，约 {Math.Ceiling(delay.TotalSeconds)} 秒后继续");
            });
        });
        bool YieldToReader()=>automatic&&(Desk.ReceivingPackage||Desk.EditingFavorites||Desk.QueueLoading||ReadingBusy||WindowState==WindowState.Minimized);
        void Current()
        {
            ct.ThrowIfCancellationRequested();
            if(state!=Track||Pref.Offline)throw new OperationCanceledException();
        }
        void Saved()
        {
            if(state==Track&&changed>0&&!disposed&&!closing.IsCancellationRequested)
            { Desk.SaveTracking();changed=0; }
        }
        async Task Step()
        {
            ++done;
            if(changed>=6)Saved();
            if(changedBooks&&done<goal&&(done==1||done%6==0||Now-lastRefresh>TimeSpan.FromSeconds(16)))
            {
                await AnalyzeShelf(ct);
                Current();
                changedBooks=false;lastRefresh=Now;
                TrackingUpdate();
            }
            Status($"已检查 {done:N0} / {goal:N0}");
            if(done<goal)await Task.Delay(IsPreview?12:automatic?1150:360,ct);
        }
        try
        {
            Status(series?"正在分析收藏…":"正在读取关注列表…");
            var start=Now;
            if(!automatic)
            {
                if(artists)state.PausedAuthors=default;else state.PausedSeries=default;
                if(artists&&state.ResumeArtists==default)state.ResumeArtists=start;
                if(series&&state.ResumeSeries==default)state.ResumeSeries=start;
                changed++;
            }
            if(series&&(overviewRevision!=revision||!automatic))await AnalyzeShelf(ct);
            Current();
            var sinceArtist=state.ResumeArtists==default?start.AddHours(-12):state.ResumeArtists;
            var sinceBook=state.ResumeSeries==default?start.AddDays(-7):state.ResumeSeries;
            var people=state.Artists.Values.Where(w=>artists&&w.Checked<sinceArtist&&!pendingFollows.ContainsKey(w.Artist.Id)
                    &&(!automatic||SweepDue(true,w.Artist.Id)))
                .OrderBy(a=>a.Checked).ThenByDescending(a=>a.Added).ToArray();
            var groups=availablePlans.Where(p=>series&&
                    (p.Checked<sinceBook||automatic&&p.Partial&&p.Checked<start.AddDays(-1))&&
                    !p.Members.Any(state.Muted.Contains)
                    &&(!automatic||SweepDue(false,p.Seed.Id)))
                .OrderBy(p=>p.Checked!=default).ThenByDescending(p=>p.Members.Length>1).ThenByDescending(p=>p.Seed.Numbered)
                .ThenBy(p=>p.Checked).ToArray();
            bool laterAuthors=automatic&&people.Length>5,laterGroups=automatic&&groups.Length>8;
            if(automatic)
            {
                if(laterAuthors||laterGroups)next=65;
                people=people.Take(5).ToArray();groups=groups.Take(8).ToArray();
            }
            goal=people.Length+groups.Length;
            Status($"已检查 0 / {goal:N0}");
            foreach(var artist in people)
            {
                Current();if(YieldToReader()){next=55;break;}
                int id=artist.Artist.Id;
                try
                {
                    if(state.Artists.GetValueOrDefault(id)?.Added==artist.Added)
                    {
                        using var traffic=NetworkScope.Enter(Feature.Authors,automatic?Urgency.Background:Urgency.Batch);
                        var latest=await client.CheckArtist(artist,ct);
                        Current();
                        if(state.Artists.GetValueOrDefault(id) is {} currentWatch&&currentWatch.Added==artist.Added)
                        {
                            // A mark-read operation while the API request was in flight wins.
                            var cleared=artist.Unread.Except(currentWatch.Unread);
                            state.Artists[id]=latest with {Unread=latest.Unread.Except(cleared).ToArray()};
                            changed++;deferredChecks.Remove((true,id));
                            TrackingUpdate();
                        }
                    }
                }
                catch(UserError e)when(e.Kind is ErrorKind.Missing or ErrorKind.Format)
                {
                    deferredChecks[(true,id)]=Now.AddHours(12);skipped++;
                }
                await Step();
            }
            var labels=groups.Length==0?null:new Dictionary<int,LabelData>(Desk.Books.Labels);
            var rules=SeriesRules.Capture(Desk.Books.Naming);
            foreach(var group in groups)
            {
                Current();if(YieldToReader()){next=55;break;}
                if(!group.Members.Any(state.Muted.Contains)&&Desk.HasFavorite(group.Seed.Id))
                {
                    try
                    {
                        using var traffic=NetworkScope.Enter(Feature.Series,automatic?Urgency.Background:Urgency.Batch);
                        var report=await client.Find(group.Seed.Book,rules,labels!,false,ct);
                        Current();
                        if(!group.Members.Any(state.Muted.Contains)&&Desk.HasFavorite(group.Seed.Id))
                        {
                            deferredChecks.Remove((false,group.Seed.Id));
                            KeepReport(report,group.Members,false);
                            changedBooks=true;changed++;
                        }
                    }
                    catch(UserError e)when(e.Kind is ErrorKind.Missing or ErrorKind.Other or ErrorKind.Format)
                    {
                        // A removed or malformed entry must not starve later families.
                        deferredChecks[(false,group.Seed.Id)]=Now.AddHours(12);skipped++;
                    }
                }
                await Step();
            }
            Current();
            if(done==goal)
            {
                if(artists&&!laterAuthors&&state.ResumeArtists!=default){state.ResumeArtists=default;changed++;}
                if(series&&!laterGroups&&state.ResumeSeries!=default){state.ResumeSeries=default;changed++;}
            }
            Saved();
            if(changedBooks){await AnalyzeShelf(ct);changedBooks=false;}
            Current();
            var added=Overview.SelectMany(p=>p.Needed).Select(h=>h.Id).Distinct().Except(before).Count();
            var news=state.Artists.Values.SelectMany(w=>w.Unread).Distinct().Except(old).Count();
            if(!artists)news=0;else added=0;
            if(added+news>0&&!ReadingBusy)
            {
                Note(artists?$"发现 {news} 本新作 · 在「关注作者」查看":$"发现 {added} 本待补作品 · 在「系列补全」查看");
            }
            Status(goal==0?"":
                $"本次检查 {done:N0} 项"+(skipped==0?"":$" · 跳过 {skipped} 项")+
                (done<goal?" · 稍后继续":"")+"   ·   "+Now.ToLocalTime().ToString("HH:mm"));
        }
        catch(OperationCanceledException)
        {
            next=60;
            if(!disposed&&state==Track)checkStatus[section]=PausedFor(section)?$"已暂停 · 本次已检查 {done:N0} 项":"";
        }
        catch(Exception e)
        {
            next=900;
            if(!disposed&&state==Track)checkStatus[section]=$"已保留 {done:N0} 项进度 · "+UserError.Explain(e);
        }
        finally
        {
            if(sweeps.GetValueOrDefault(section)==job)sweeps.Remove(section);
            work.Dispose();
            if(!disposed&&!closing.IsCancellationRequested)
            {
                try{Saved();}catch(Exception e){checkStatus[section]=UserError.Explain(e);}
                if(series&&(changedBooks||overviewRevision!=revision)&&state==Track)_=LocalOverview();else TrackingUpdate();
                ScheduleTracking(next);
            }
        }
    }

    void KeepReport(SeriesReport report,int[] members,bool deep)
    {
        // A short automatic search should not erase translations found by an
        // earlier cross-check with the artist's directory or related works.
        var previous=members.Where(Track.Reports.ContainsKey).Select(i=>Track.Reports[i]).ToArray();
        if(!deep||report.Partial)
        {
            var merged=report.Matches.Concat(previous.SelectMany(p=>p.Matches))
                .Where(b=>b.Id!=report.Source.Id).DistinctBy(b=>b.Id).Take(120).ToArray();
            report=report with {Matches=merged};
        }
        foreach(var id in members)Track.Reports.Remove(id);
        Track.Reports[report.Source.Id]=report;
        revision++;
    }
}
