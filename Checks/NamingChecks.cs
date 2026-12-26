using NativeShelf.Bookshelf;
using System.IO;
using System.Text.Json;
using Db = NativeShelf.Bookshelf.Library;

namespace NativeChecks;

internal static partial class Program
{
    static Manga Example(int id, string title, string artist = "", string jp = "", string pretty = "") =>
        new() { Id = id, Title = title, JP = jp, Pretty = pretty,
            Tags = artist.Length == 0 ? [] : new() { ["artist"] = [artist] } };

    static Db QueueWith(params Manga[] items)
    {
        var db = new Db { Folder = @"D:\demo" };
        foreach (var book in items) db.Items.Add(book.Id, book);
        db.Enqueue(items.Select(b => b.Id), []);
        return db;
    }

    static void NamingChecks()
    {
        var db = QueueWith(
            Example(11, "(C100) [Studio (Ao Mori)] Sea Vol.10 - Night [Digital]", "Ao Mori", "(C100) [スタジオ (青森)] 海辺 第十話 夜 [DL版]"),
            Example(2, "[Ao-Mori] Sea 2 - Tide [English]", "ao-mori", "[青森] 海辺 ２ - 潮"),
            Example(1, "Sea - Morning", "Ａｏ　Ｍｏｒｉ", "[青森] 海辺 - 朝"),
            Example(3, "Sea Ch.2.5 : Moon", "AO.MORI", "[青森] 海辺 第2.5話 月"),
            Example(21, "[汉化组] [小路] 秋信 [Chinese] [Digital]"));
        string Text(int id) => db.NameFor(id).Display;
        Check(db.Queue.Where(n => n != 21).SequenceEqual([1, 2, 3, 11]), "natural episode ordering ignores gallery ID and insertion order");
        Check(Text(1) == "[青森] 海辺 01 朝" && db.NameFor(1).Inferred, "unique unnumbered first episode receives 01");
        Check(Text(2) == "[青森] 海辺 02 潮" && Text(11) == "[青森] 海辺 10 夜" && Text(3) == "[青森] 海辺 02.5 月",
            "bilingual bylines, full-width and Chinese digits, decimal episodes and subtitles");
        Check(Text(21) == "[小路] 秋信", "one-shot has no invented episode or packaging credit");
        string file = Engine.Filename(db, 1, "");
        Check(Path.GetFileName(file) == "[青森] 海辺 01 朝 [NH-1].cbz", "filename starts with author and reserves gallery identity at end");
        Check(QueueFiles.Identify(file, out int n, out string display) && n == 1 && display == Text(1), "name and ID round trip");
        db = QueueWith(Example(8,"City Lights Vol. II - Evening","Sōra"), Example(5,"City Lights","Sora"),
            Example(9,"Deep Night","Another"),Example(6,"City Lights Ch. 10","s-o-r-a"));
        Check(db.Queue.SequenceEqual([9,5,8,6]) && Text(5).EndsWith("City Lights 01") && Text(8).EndsWith("City Lights 02 Evening") &&
            Text(6).EndsWith("City Lights 10"), "English fallback, Roman numerals, author variants, distinct authors");
        db = QueueWith(Example(17,"[绘十] 飞鸟 第十一卷 「秋冬」 [汉化]"),Example(6,"[绘十] 飞鸟 第二卷 初春"),
            Example(5,"[绘十] 飞鸟"),Example(7,"[绘十] 飞鸟 番外篇 小满"));
        Check(db.Queue.SequenceEqual([5,6,17,7]) && Text(17)=="[绘十] 飞鸟 11 秋冬" && Text(7)=="[绘十] 飞鸟 番外篇 小满", "Chinese numbers, no duplicate series text, extras after main sequence");
        db = QueueWith(Example(4,"[Hare] Steps 2"),Example(3,"[Hare] Steps"),Example(5,"[Hare] Steps 10"),
            Example(6,"[Hare] Route 66"),Example(7,"[Hare] Summer 2024"), Example(8, "[Hare] Taxi"));
        Check(Text(3)=="[Hare] Steps 01" && Text(4)=="[Hare] Steps 02" && Text(5)=="[Hare] Steps 10", "bare numbered siblings corroborate a series");
        Check(Text(6)=="[Hare] Route 66" && Text(7)=="[Hare] Summer 2024" && Text(8)=="[Hare] Taxi", "years, isolated numbers and Roman letters retained");
        db = QueueWith(Example(1,"Road","K"),Example(2,"Road Vol. 1","K"), Example(3,"Road Vol. 2","K"), Example(4,"Road","P"));
        Check(!db.NameFor(1).Inferred && !db.NameFor(4).Inferred && Text(1)=="[K] Road", "no extra first volume when explicit one exists or author differs");
        db = QueueWith(Example(1,"River - North","K"),Example(2,"River - South","K"), Example(3,"River Ch. 2","K"));
        Check(!db.NameFor(1).Inferred && !db.NameFor(2).Inferred, "multiple possible first volumes are left for review");
        db = QueueWith(Example(1,"River"),Example(2,"River 2"));
        Check(Text(1)=="[佚名] River" && Text(2)=="[佚名] River 2", "missing authors do not act as evidence of common authorship");
        db = QueueWith(Example(1,"[Breeze (Oto)] 風の庭", "Oto"), Example(2,"Wind Ch. 2 - Spring | 风庭 第二话 春日 [Chinese]","Oto", "風の庭 第2話 春"),
            Example(3,"Wind Chapter 3 - Winter","Oto"));
        Check(Text(1)=="[Oto] 風の庭 01" && Text(3)=="[Oto] 風の庭 03 Winter", "bilingual bridge keeps series consistent across missing translations");
        db = QueueWith(Example(1,"风庭 第一话 深秋","Oto","風の庭 第1話 晩秋"),Example(2,"风庭 第二话 春日","Oto","風の庭 第2話 春"));
        Check(Text(1)=="[Oto] 風の庭 01 晩秋", "Japanese priority for equivalent coverage");
        db.Naming.ChineseFirst=true; db.PlanQueue();
        Check(Text(1)=="[Oto] 风庭 01 深秋" && Text(2)=="[Oto] 风庭 02 春日", "Chinese priority is applied to series and work together");
        db = QueueWith(Example(1,"Line","Ari"),Example(2,"Line 第2话","Aria"));
        db.Item(1).TagIds=[700];db.Item(2).TagIds=[700];db.Labels[700]=new("artist","Aria");db.PlanQueue();
        Check(Text(1).EndsWith("Line 01") && db.NameFor(1).Author == db.NameFor(2).Author, "same artist ID with divergent spelling");
        db.Item(1).TagIds=[701];db.Labels[701]=new("artist","Ari");db.PlanQueue();
        Check(!db.NameFor(1).Inferred, "distinct IDs never merged on a short similar name");
        db = QueueWith(Example(1,"Line","Ari"), Example(2,"Line 2","Ari"));
        db.Item(2).Tags["artist"]=["Ari","Oto"];db.PlanQueue();
        Check(!db.NameFor(1).Inferred && Text(2).StartsWith("[Ari、Oto]"), "collaboration independent from solo work");
        db = QueueWith(Example(1,"Line","Ari"), Example(2,"Line 2","Another pen name"));
        db.Naming.Aliases[QueueTitle.Fold("Another pen name")]="Ari";db.PlanQueue();
        Check(Text(1)=="[Ari] Line 01" && Text(2)=="[Ari] Line 02", "saved byline override joins unrelated pen names");
        db.Naming.Edits[2]=new("Me","Series","5","Winter");db.PlanQueue();
        Check(Text(2)=="[Me] Series 05 Winter" && Text(1)=="[Ari] Line","single-book correction and first-episode reevaluation");
        db = QueueWith(Example(1,"城市", "安"), Example(2,"城市 第2話", "安"));
        db.Queue.Remove(2);db.History.Add(new(2,"unused.cbz","demo",DateTimeOffset.Now,30));db.PlanQueue();
        Check(Text(1)=="[安] 城市 01" && db.Queue.SequenceEqual([1]), "history provides evidence without being requeued");
        db.FilenamePattern="{artist} - {title}"; db.PlanQueue();
        Check(!db.SmartNames && Path.GetFileName(Engine.Filename(db,1,""))=="1 - 安 - 城市.cbz","custom legacy template unaffected until opt-in");
        db.Naming.Smart=true;db.PlanQueue();
        Check(Text(1)=="[安] 城市 01","explicit smart opt-in");
        SeriesEdgeChecks();
        AuthorRuleChecks();
        FileNamingChecks();
    }

    static void AuthorRuleChecks()
    {
        var db = QueueWith(Example(1,"[同一个社团] 虹","Nana"), Example(2,"[同一个社团] 虹 第2话","Luka"));
        string Text(int id) => db.NameFor(id).Display;
        Check(Text(1)=="[Nana] 虹" && Text(2)=="[Luka] 虹 02","a shared circle never merges two individual author tags");
        db = QueueWith(Example(1,"Road","Nana"),Example(2,"Road Ch. 2","Nanako"),Example(3,"Road Ch. 3","青林"));
        db.Item(1).TagIds=[123];db.Item(2).TagIds=[123];db.Labels[123]=new("artist","Nanako");
        db.Naming.Aliases["Nana"]="青林"; db.PlanQueue();
        Check(Text(1)=="[青林] Road 01" && Text(2)=="[青林] Road 02" && Text(3)=="[青林] Road 03",
            "one alias applies to other spellings of that artist ID and the exact target");
        db.Naming.Aliases.Clear(); db.PlanQueue();
        Check(db.NameFor(1).Author==db.NameFor(2).Author && db.NameFor(1).Author!="青林",
            "removing a rule restores original metadata without stale alias links");
        db=QueueWith(Example(1,"Northbound","Rei","Kitaguni"));
        Check(Text(1)=="[Rei] Northbound","English fallback wins over Latin transcription in the Japanese field");
        db=QueueWith(Example(1,"Northbound Vol. 2 - Spring","Rei","[玲] Kitaguni 2 - Haru"),
            Example(2,"Northbound Vol. 3 - Winter","Rei","[玲] Kitaguni 3 - Fuyu"));
        Check(Text(1)=="[玲] Northbound 02 Spring" && Text(2)=="[玲] Northbound 03 Winter",
            "a Japanese credit alone does not turn a romanized series into a Japanese title");
        db=QueueWith(Example(1,"Night Edition 2","Coco"), Example(2,"Night Edition 5","Coco"),
            Example(3,"New Version 1.1","Coco"), Example(4,"New Version 1.2","Coco"));
        Check(db.Queue.All(id=>db.NameFor(id).Part==null) && Text(4)=="[Coco] New Version 1.2",
            "numbered editions and patch versions do not constitute a numbered series");
        db=QueueWith(Example(1,"[C101] [Studio (Jo)] Harbor"), Example(2,"【コミティア80】 [Jo] Harbor Vol. 2"));
        Check(Text(1)=="[Jo] Harbor 01" && Text(2)=="[Jo] Harbor 02","bracketed event codes are not artist credits");
        db=QueueWith(Example(1,"Wind","Oto"), Example(2,"Wind Ch. 2 - Spring","Oto","風の庭 第2話 春"),
            Example(3,"星の集い","Oto"), Example(4,"風の庭 第3話 夏","Oto"));
        db.Naming.Edits[2]=new("Oto","風の庭","02","早春", AutomaticAuthor:true, AutomaticSeries:true); db.PlanQueue();
        Check(Text(1)=="[Oto] 風の庭 01" && Text(2)=="[Oto] 風の庭 02 早春" && Text(4)=="[Oto] 風の庭 03 夏",
            "editing one subtitle preserves the sole bilingual mapping and the inferred first episode");
        db.Naming.Aliases["Oto"]="小音"; db.PlanQueue();
        Check(Text(2)=="[小音] 風の庭 02 早春" && Text(1)=="[小音] 風の庭 01",
            "a later alias still applies when only the subtitle was edited");
        db=QueueWith(Example(1,"Island","A"), Example(2,"Island Ch. 2","B"));
        db.Naming.Edits[1]=new("佚名","","","Island",AutomaticSeries:true);
        db.Naming.Edits[2]=new("佚名","","","",AutomaticSeries:true,AutomaticWork:true);db.PlanQueue();
        Check(Text(1)=="[佚名] Island" && Text(2)=="[佚名] Island 02","manual unknown bylines are not a shared author identity");
        db=QueueWith(Example(1,"Path","Ao Mori"),Example(2,"Path Ch. 2","ao-mori"), Example(3,"Path Ch. 3","ao-mori"));
        db.Queue.Remove(1);db.History.Add(new(1,"[Ao Mori] Path [NH-1].cbz","demo", DateTimeOffset.UnixEpoch,100));
        db.PlanQueue();
        Check(Text(2)=="[Ao Mori] Path 02" && Text(3)=="[Ao Mori] Path 03","later batches respect the spelling of an existing smart filename");
        db.Naming.Aliases["ao-mori"]="青森";db.PlanQueue();
        Check(Text(2)=="[青森] Path 02" && db.History[0].Filename=="[Ao Mori] Path [NH-1].cbz",
            "an explicit alias overrides archived spelling without changing existing filenames");
        db.Naming.Aliases.Clear(); db.History[0]=db.History[0] with { Filename="[Ao Mori] Path [NH-99].cbz" };
        db.PlanQueue();
        Check(Text(2)=="[ao-mori] Path 02","mismatched history filenames are not used as spelling evidence");
    }

    static void SeriesEdgeChecks()
    {
        var db=QueueWith(Example(1, "Sea of Light - Spring", "Hayakawa"),Example(2,"Sea of Light Ch. 2 - Night","Hayakwaa"),
            Example(3,"A Clear Day","Hayakawa"));
        string Text(int id)=>db.NameFor(id).Display;
        Check(Text(1)=="[Hayakawa] Sea of Light 01 Spring" && Text(2)=="[Hayakawa] Sea of Light 02 Night" &&
            Text(3)=="[Hayakawa] A Clear Day","one transposed pair, corroborated by a shared series");
        db.Item(1).TagIds=[60];db.Labels[60]=new("artist","Hayakawa");
        db.Item(2).TagIds=[61];db.Labels[61]=new("artist","Hayakwaa");db.PlanQueue();
        Check(!db.NameFor(1).Inferred && Text(2).StartsWith("[Hayakwaa]"),"ID conflicts veto even close spellings");
        db = QueueWith(Example(1,"Plateau Vol. 1","Hoshimori"),Example(2,"Plateau Vol. 2","Hoshimoriu"),Example(3,"Plateau Vol. 3","Hoshimorie"));
        Check(db.Queue.Select(id=>db.NameFor(id).Author).Distinct().Count()==3,"ambiguous spelling cluster stays separate");
        db = QueueWith(Example(1,"Plateau","Hoshimori"),Example(2,"Fields Vol. 2","Hoshimorie"));
        Check(db.Queue.Select(id=>db.NameFor(id).Author).Distinct().Count()==2,"unrelated works do not establish an alias");
        db = QueueWith(Example(1,"Lake Vol. 2 - Night","Nana","湖の町 - 夕暮れ"), Example(2,"Lake","Nana","湖の町"));
        Check(Text(1)=="[Nana] 湖の町 02 夕暮れ" && Text(2)=="[Nana] 湖の町 01","number in English carried to Japanese title and subtitle");
        db = QueueWith(Example(1,"[Studio (Rin)] 夏空 2 远行"), Example(2,"(C93) [Studio (Rin)] 夏空 回忆"),
            Example(3,"[Studio (Rin)] 夏空 10 归来"));
        Check(Text(1)=="[Rin] 夏空 02 远行" && Text(3)=="[Rin] 夏空 10 归来" && !db.NameFor(2).Inferred, "bare numbers with subtitles, no arbitrary common prefix matching");
        db = QueueWith(Example(1,"[Stone (林澄)] 月光 三巻 夏日 [電子版]"), Example(2,"[Stone (林澄)] 月光 第１２巻 [DL版]"),
            Example(3,"[Stone (林澄)] 月光 前編"), Example(4,"[Stone (林澄)] 月光 後編"));
        Check(Text(1)=="[林澄] 月光 03 夏日" && Text(2)=="[林澄] 月光 12" && Text(3)=="[林澄] 月光 前編" &&
            Text(4)=="[林澄] 月光 後編", "Japanese mark variants, full width and explicit halves");
        db=QueueWith(Example(1,"[North (Lin)] Park Vol.1-3 [English]"),Example(2,"Park Ch.4","Lin"),Example(3,"Park","Lin"));
        Check(Text(1)=="[Lin] Park 01-03" && !db.NameFor(3).Inferred && QueueTitle.ManualIssue("01-03")?.Number==1, "collected volumes keep their range and prevent duplicate first");
        db=QueueWith(Example(1,"Station [Chinese]","Minako"), Example(2,"Station 2","Minako"));
        db.Item(2).Tags["artist"][0]="Minoru";db.PlanQueue();
        Check(Text(1)=="[Minako] Station" && Text(2)=="[Minoru] Station 2", "cache invalidates when artist changes in place");
        db.Item(1).Tags.Clear();db.Item(2).Tags.Clear();db.Item(1).TagIds=[11];db.Item(2).TagIds=[11];db.PlanQueue();
        Check(!db.NameFor(1).Inferred, "unknown tag id supplies no attribution until resolved");
        db.Labels[11]=new("artist","佐藤");db.PlanQueue();
        Check(Text(1)=="[佐藤] Station 01" && Text(2)=="[佐藤] Station 02","newly resolved labels invalidate the preview without re-enqueueing");
        db.Item(2).Title="Bus 2";db.PlanQueue();
        Check(Text(1)=="[佐藤] Station" && Text(2)=="[佐藤] Bus 2", "title change invalidates a former episode match");
        db.Item(1).Title="Bus";db.PlanQueue();
        db.Naming.Edits[2]=new("佐藤","Bus","2","终点"); db.PlanQueue();
        Check(Text(1)=="[佐藤] Bus 01" && Text(2)=="[佐藤] Bus 02 终点","manual issue may corroborate a first volume");
        db.MoveInQueue(2,0);db.Enqueue([3],[]);db.PlanQueue();
        Check(db.Queue[0]==2, "new arrivals do not displace the manual priority");
        db.Queue.Clear();db.Enqueue([2,1],[]);
        Check(db.AutoOrder && db.Queue.SequenceEqual([1,2]),"new batch resumes automatic order");
        db = QueueWith(Example(1,"[Blue] Winter Ch. 3 | 冬日 第三话 白雪 [汉化组]"),
            Example(2,"[Blue] Winter Ch. 5 | 冬日 第五话 茶馆 [汉化组]"),Example(3,"[Blue] Winter Part 10 - Clouds [English]"));
        Check(Text(1)=="[Blue] 冬日 03 白雪" && Text(3)=="[Blue] 冬日 10 Clouds","Chinese title in bilingual alias reused for English-only episode");
        db=QueueWith(Example(1,"Garden Ch. 2 - Second","Aoi","第二幕"), Example(2,"Midsummer","Aoi","真夏の星"),
            Example(3,"Blue Light","Aoi","真夏の星 第２話"));
        Check(Text(2)=="[Aoi] 真夏の星 01" && Text(3)=="[Aoi] 真夏の星 02","Japanese series order independent of English alternate titles");
        db=QueueWith(Example(1, "East II","Lulu"),Example(2,"East I","Lulu"),Example(3,"East III","Lulu"));
        Check(db.Queue.SequenceEqual([2,1,3]) && Text(3)=="[Lulu] East 03","isolated Roman suffixes ordered when corroborated");
        db=QueueWith(Example(1,"Road 2", "Nana"),Example(2,"Road","Nana"));
        db.Naming.Sort=false;db.Queue=[1,2];db.PlanQueue();
        Check(db.Queue.SequenceEqual([1,2]) && Text(2)=="[Nana] Road 01", "smart names and automatic ordering are independent");
        db.Naming.Sort=true;db.Naming.Smart=false;db.PlanQueue();
        Check(db.Queue.SequenceEqual([2,1]) && Path.GetFileName(Engine.Filename(db,2,""))=="2 - Road.cbz", "automatic order usable with old ID-first template");
        db.Item(2).JP="新しいタイトル";db.Naming.Smart=true;db.PlanQueue();
        Check(Text(2)=="[Nana] 新しいタイトル 01" && Text(1)=="[Nana] 新しいタイトル 02",
            "late original metadata replaces the English heading for both episodes");
        db=QueueWith(Example(1,"Sky: Train","Ren"),Example(2,"Sky: Train Vol.2","Ren"));
        Check(Text(1)=="[Ren] Sky: Train 01" && Text(2)=="[Ren] Sky: Train 02","separator inside the series heading preserved");
    }

    internal static void NamingPerformance()
    {
        foreach (int size in new[] { 100, 1000, 5000 })
        {
            var db = new Db();
            foreach (int i in Enumerable.Range(1,size))
            {
                var item=Example(i, $"(C101) [Studio (Aoi {i%35})] Sea {i%70} Ch. {1+i/70} - Coast [Chinese] [Digital]",
                    "Blue Sky " + i%35, $"(C101) [空色 (青空{i%35})] 港町{i%70} 第{1+i/70}話 朝の日 [DL版]");
                db.Items.Add(i,item);
            }
            var before=GC.GetAllocatedBytesForCurrentThread();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var count=db.Enqueue(Enumerable.Range(1,size).Reverse(),[]);
            var enqueue=clock.Elapsed.TotalMilliseconds;
            var bytes=GC.GetAllocatedBytesForCurrentThread()-before;
            clock.Restart();
            for (int i=0;i<5;i++) db.PlanQueue();
            var refresh=clock.Elapsed.TotalMilliseconds/5;
            db.History=db.Queue.Skip(5).Select(id=>new CompletedBook(id,"archive","fixture",DateTimeOffset.UnixEpoch,1)).ToList();
            db.Queue=db.Queue.Take(5).ToList();
            db.PlanQueue();
            clock.Restart();
            for(int i=0;i<5;i++)db.PlanQueue();
            var history=clock.Elapsed.TotalMilliseconds/5;
            Console.WriteLine(FormattableString.Invariant($"size {count}: enqueue {enqueue:F2} ms, allocated {bytes/1048576.0:F2} MiB, refresh {refresh:F2} ms, 5 queued + history {history:F2} ms"));
        }
    }

    static void FileNamingChecks()
    {
        string root = Fresh();
        try
        {
            var db = QueueWith(Example(44, new string('海',90) + " 第十二話 " + string.Concat(Enumerable.Repeat("巷🎨",90)), @"[A]\B:?*<>/|"),
                Example(45,"Forest","A"),Example(46,"Forest","A"));
            db.Folder=root;
            string name = Engine.Filename(db,44,"");
            Check(Path.GetDirectoryName(name)==root && Path.GetFileName(name).IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
                name.Length<=255 && name.Contains(" 12 ") && !name.Contains('�') && QueueFiles.Identify(name,out int id,out _) && id==44, "Unicode truncation, reserved characters, issue and ID preserved");
            string x=Engine.Filename(db,45,""), y=Engine.Filename(db,46,"");
            Check(x!=y && Path.GetFileName(x).StartsWith("[A] Forest "), "same author and title have separate paths");
            File.WriteAllText(x,"keep");
            string safe=QueueFiles.Available(x,45);
            Check(safe!=x && File.ReadAllText(x)=="keep" && QueueFiles.Identify(safe,out id,out _) && id==45, "incomplete file preserved by collision fallback");
            File.WriteAllBytes(safe,new byte[32]);
            string old=Path.Combine(root,"83 - Original.cbz"); File.WriteAllBytes(old,new byte[32]);
            Check(Engine.Existing(root,45)==safe && Engine.Existing(root,83)==old && Engine.Existing(root,4)==null, "existing archive check supports both layouts and exact ID");
            Check(!QueueFiles.Identify("unrelated [NH-123].cbz",out _,out _) && !QueueFiles.Identify("[a] test [NH-23].zip",out _,out _) &&
                !QueueFiles.Identify("[a] test [NH-0].cbz",out _,out _), "ignore ambiguous foreign names and invalid IDs");
            db.Naming.Aliases["a"]="甲";db.Naming.ChineseFirst=true;
            db.MoveInQueue(46,0);db.PlanQueue();db.Save(root);
            var loaded=Db.Load(root);
            Check(loaded.Naming.Aliases["a"]=="甲" && loaded.Naming.ChineseFirst && loaded.Queue[0]==46 && !loaded.AutoOrder, "manual priority, aliases and language survive SQLite restart");
            using(var c=new NativeShelf.Bookshelf.Catalog(root))
                Check(!c.Exec("SELECT value FROM settings WHERE id=1").Single().Contains("ManualOrder"), "4.x settings row has no new naming fields");
            using var shelf=new Shelf(root,new NativeShelf.Bookshelf.Tests());
            Check(shelf.Find(45)?.File==safe && shelf.Find(83)?.File==old && shelf.FileCount==2 && !shelf.InQueue(45) && shelf.Find(46)?.File==null,
                "native scan restores both types of archive and excludes only finished jobs");
        }
        finally { Directory.Delete(root,true); }
    }
}
