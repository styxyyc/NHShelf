using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Web;
using System.Windows.Controls;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using Card=NativeShelf.Core.Card;

namespace NativeChecks;

internal static partial class Program
{
    sealed class SweepWire(ReviewSource mock):DelegatingHandler(mock)
    {
        internal readonly TaskCompletionSource Hold=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ConcurrentQueue<string> Terms=[];
        internal int Reject=1;
        internal bool SawKey;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.RequestUri!.AbsolutePath.EndsWith("/search"))
            {
                if(request.Headers.Authorization!=null)SawKey=true;
                var name=HttpUtility.ParseQueryString(request.RequestUri.Query)["query"]??"";
                Terms.Enqueue(name);
                if(Terms.Count==2)await Hold.Task.WaitAsync(ct);
                if(name=="ForestC"&&Interlocked.Exchange(ref Reject,0)==1)return Reply(HttpStatusCode.NotFound);
                int n=name.Last()-'A';
                return ReviewSource.Json(new Listing([new Card(820101+n,name+" Vol. 2","",$"galleries/{820101+n}/thumb.png",9,10,[1,77])]));
            }
            return await base.SendAsync(request,ct);
        }
    }

    static async Task AutomaticTracking()
    {
        var root=Fresh();
        var data=Enumerable.Range(0,11).Select(i=>Chapter(820201+i,"Forest"+(char)('A'+i)+" Vol. 1")).ToList();
        data.Add(Chapter(820220,"ForestA Vol. 3"));
        var db=SampleLibrary(data,data.Select(d=>d.Id).ToArray());
        db.Folder=root;
        db.Save(root);
        var mock=new ReviewSource{DelayMs=3};
        var spy=new SweepWire(mock);
        var shelf=new Shelf(root,spy,true);
        var shell=Offscreen(new Session(shelf,spy,true),new(Area.Completion));
        var state=shelf.Books.Tracking;
        try
        {
            shell.Show();await shell.Ready;
            shell.StartTrackingTimer(1);
            await Until(()=>spy.Terms.Count==2||!shell.Checking&&spy.Terms.Count>0);
            Check(shell.Checking&&spy.Terms.First()=="ForestA"&&shell.Overview.Any(p=>p.Needed.Length>0),
                "idle timer checks the multi-volume series first and publishes results before finishing");
            Check(Children<TextBlock>(shell.Body).Any(t=>t.Text.Contains("待补 1 本")),"in-progress scan updates already visible rows");
            spy.Hold.TrySetResult();await shell.TrackingJob;
            Check(state.Reports.Count==7&&spy.Terms.Count==8&&shell.TrackingStatus.Contains("跳过 1"),
                "one missing response does not starve the remainder of an eight-series batch");
            shell.CheckUpdates();await shell.TrackingJob;
            Check(state.Reports.Count==10&&spy.Terms.Count==11&&spy.Terms.Distinct().Count()==11,
                "incremental scan visits each group once and defers a removed catalog entry");
            shell.CheckUpdates();await shell.TrackingJob;
            Check(spy.Terms.Count==11,"repeat idle passes respect the freshness window and failed-item cooldown");
            shell.CheckUpdates(Area.Completion);await shell.TrackingJob;
            Check(spy.Terms.Count==22&&state.Reports.Count==11&&shell.Overview.Length==11&&shell.Overview.Sum(p=>p.Needed.Length)==11,
                "explicit recheck bypasses cooldown, updates and regroups recovered results");
            Check(!spy.SawKey&&shelf.Books.Favorites.SequenceEqual(db.Favorites)&&shelf.SelectedCount==0&&shelf.PendingCount==0,
                "full scan leaves original favorites, selection and queue untouched and uses anonymous requests");
            var old=DateTimeOffset.UtcNow.AddDays(-2);
            state.Reports[820201]=state.Reports[820201] with {Checked=old,Partial=true};
            state.Reports[820202]=state.Reports[820202] with {Checked=old,Partial=false};
            await OpenRoute(shell,Area.Completion);
            shell.CheckUpdates();await shell.TrackingJob;
            Check(spy.Terms.Count==23&&spy.Terms.Last()=="ForestA"&&!state.Reports[820201].Partial&&state.Reports[820202].Checked==old,
                "partial series results get an earlier retry while a complete report stays fresh");
            shell.Close();
            var stored=Library.Load(root);
            Check(stored.Tracking.Reports.Count==11,"completed scan and publication timestamps survive app exit");
        }
        finally
        {
            spy.Hold.TrySetResult();if(shell.IsVisible)shell.Close();Directory.Delete(root,true);
        }
    }
}
