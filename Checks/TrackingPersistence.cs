using System.Diagnostics;
using System.IO;
using NativeShelf.Bookshelf;
using NativeShelf.Core;
using TrackingDb=NativeShelf.Bookshelf.Catalog;

namespace NativeChecks;

internal static partial class Program
{
    static void TrackingPersistence()
    {
        string root=Fresh();
        try
        {
            var db=new Library();
            var now=DateTimeOffset.UtcNow;
            for(int i=1;i<=5000;i++)
            {
                var source=Chapter(i,"Bench "+i+" River Vol 1");
                db.Tracking.Reports[i]=new(source,[Chapter(i+5000,"Bench "+i+" River Vol 2")],now);
            }
            for(int i=1;i<=250;i++)db.Tracking.Artists[i]=ArtistWatch.Create(new(i,"artist","Ocean "+i),now);
            var t=Stopwatch.StartNew();
            db.Save(root);long setup=t.ElapsedMilliseconds;
            t.Restart();db=Library.Load(root);long reopen=t.ElapsedMilliseconds;
            Check(db.Tracking.Artists.Count==250&&db.Tracking.Reports.Count==5000,"large tracking store reopens without truncation");
            using(var c=new TrackingDb(root))
            {
                c.Exec("CREATE TABLE qa_writes(id INTEGER)");
                c.Exec("CREATE TRIGGER count_changes AFTER INSERT ON tracking_entries BEGIN INSERT INTO qa_writes VALUES(new.id); END");
                Check(int.Parse(c.Exec("SELECT length(value) FROM settings WHERE id=4").Single())<500,
                    "large reports and author cards are independent of preferences");
            }
            db.Tracking.Artists[1]=db.Tracking.Artists[1] with{Checked=now};
            t.Restart();db.SaveTracking(root);
            Console.WriteLine($"5000 reports, 250 artists · seed {setup}ms, reopen {reopen}ms, save one artist {t.Elapsed.TotalMilliseconds:F2} ms");
            db.Save(root);
            using(var c=new TrackingDb(root))
            {
                Check(c.Exec("SELECT id FROM qa_writes").SequenceEqual(["1"]),"saving a single changed author writes one record, no report rewrites");
                c.Exec("CREATE TRIGGER disk_block BEFORE INSERT ON tracking_entries WHEN new.kind=2 AND new.id=21 BEGIN SELECT RAISE(ABORT,'test write failure'); END");
            }
            db.Tracking.Reports.Remove(20);db.Tracking.Hover=false;
            db.Tracking.Reports[21]=db.Tracking.Reports[21] with {Partial=true};
            try{db.SaveTracking(root);throw new Exception("expected simulated write failure");}
            catch(IOException){Check(true,"simulated write failure reaches caller");}
            var check=Library.Load(root).Tracking;
            Check(check.Hover&&check.Reports.ContainsKey(20)&&!check.Reports[21].Partial,
                "rollback keeps old preference, deleted and modified records together");
            using(var c=new TrackingDb(root))c.Exec("DROP TRIGGER disk_block");
            db.SaveTracking(root);
            check=Library.Load(root).Tracking;
            Check(!check.Hover&&!check.Reports.ContainsKey(20)&&check.Reports[21].Partial,"retry after rollback writes the complete changes");
            var small=new Library();small.Tracking.Hidden.Add(8);
            var path=Path.Combine(root,"small.json");File.WriteAllBytes(path,System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(small));
            Library.RestoreBackup(root,path);
            check=Library.Load(root).Tracking;
            Check(check.Hidden.SetEquals([8])&&check.Artists.Count==0&&check.Reports.Count==0,
                "restore a sparse backup without resurrecting stale reports from a larger database");
        }
        finally{Directory.Delete(root,true);}
    }
}
