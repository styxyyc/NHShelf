using System.IO;
using System.Runtime.Loader;
using System.Text.Json;
using NativeShelf.Core;
using NativeShelf.Bookshelf;
using Store45=NativeShelf.Bookshelf.Catalog;

namespace NativeChecks;

internal static partial class Program
{
    static void RoundTrip550(string folder)
    {
        var seed=SampleLibrary([Chapter(301,"Harbor Vol. 1"),Chapter(302,"Harbor Vol. 2")],301);
        seed.Queue=[502,501];seed.Pick=[503];seed.Folder=folder;
        // 5.5 has already converted its pre-5.0 browser workspace.
        seed.ConvertWorkspace(null);
        seed.ReaderState.Options.OpenTabs=[new(new(Area.Reader,Id:301,Page:4),"Harbor")];
        seed.Save(folder);
        CompareAgainst45(folder,false,version550:true);
        using(var shelf=new Shelf(folder,new ReviewSource()))
        {
            Check(shelf.Books is {Appearance:1,Theme:0,Motion:1,CompactHome:true} &&
                shelf.Settings.OpenTabs.Single().Route.Page==4,"5.6 reads a real 5.5 themed profile and reading tab");
            Check(shelf.ChooseAppearance(appearance:3,theme:1) && shelf.Books is {Motion:1,CompactHome:true},
                "selecting sea in 5.6 leaves 5.5-specific fields untouched");
        }
        CompareAgainst45(folder,true,version550:true);
        var updated=Library.Load(folder);
        Check(updated is {Appearance:3,Theme:1,Motion:1,CompactHome:true} && updated.Queue.SequenceEqual([501,502])
            && updated.Pick.SequenceEqual([503]) && updated.Favorites.SequenceEqual([301]) &&
            updated.ReaderState.Options.OpenTabs.Single().Route.Page==4,
            "5.5 reorder and resave preserves style, selection, favorites, reader and legacy flags in 5.6");
    }
    static void RoundTrip560(string folder,bool patch=false)
    {
        var seed=SampleLibrary([Chapter(301,"Harbor Vol. 1"),Chapter(302,"Harbor Vol. 2")],301);
        seed.Queue=[502,501];seed.Pick=[503];seed.Folder=folder;
        seed.ConvertWorkspace(null);
        seed.ReaderState.Options.OpenTabs=[new(new(Area.Reader,Id:301,Page:4),"Harbor")];
        seed.Save(folder);
        CompareAgainst45(folder,false,version560:!patch,version561:patch);
        var db=Library.Load(folder);
        Check(db is {Appearance:4,Theme:2,CardWidth:230} && NativeShelf.UI.CoverSizes.Level(db.CardWidth)==3,
            "5.6.2 maps a previous large cover setting to the fourth stop");
        db.SaveCoverWidth(folder,125);
        CompareAgainst45(folder,true,version560:!patch,version561:patch);
        var updated=Library.Load(folder);
        Check(updated is {Appearance:4,Theme:2,CardWidth:125} && updated.Queue.SequenceEqual([501,502])
            && updated.Pick.SequenceEqual([503]) && updated.Favorites.SequenceEqual([301]) &&
            updated.ReaderState.Options.OpenTabs.Single().Route.Page==4,
            $"5.6.{(patch?1:0)} round trip preserves miniature covers, appearance, picks, queue, favorites and reader");
    }
    static void Work550(string folder,bool after,bool v560=false,bool patch=false)
    {
        string label=patch?"5.6.1":v560?"5.6.0":"5.5.0";
        var context=new AssemblyLoadContext(label+" compatibility",isCollectible:true);
        try
        {
            var assembly=context.LoadFromAssemblyPath(Path.GetFullPath(Environment.GetEnvironmentVariable(patch?"NHSHELF_561_DLL":v560?"NHSHELF_560_DLL":"NHSHELF_550_DLL")!));
            if(assembly.GetName().Version?.ToString(3)!=label)
                throw new InvalidOperationException($"Expected a {label} binary");
            var type=assembly.GetType("NativeShelf.Bookshelf.Library",true)!;
            var value=type.GetMethod("Load")!.Invoke(null,[folder])!;
            object Read(string key)=>type.GetProperty(key)!.GetValue(value)!;
            void Set(string key,object field)=>type.GetProperty(key)!.SetValue(value,field);
            var queue=(List<int>)Read("Queue");
            Check(queue.SequenceEqual([502,501]) && ((List<int>)Read("Pick")).SequenceEqual([503]),"old version reads the fixture");
            if(v560)
            {
                if(after)
                {
                    Check((int)Read("Appearance")==4 && (int)Read("Theme")==2 && (int)Read("CardWidth")==125,
                        label+" accepts the new cover preset");
                    queue.Reverse();
                }
                else{Set("Appearance",4);Set("Theme",2);Set("CardWidth",230);}
            }
            else if(after)
            {
                Check((int)Read("Appearance")==3 && (int)Read("Theme")==1 && (int)Read("Motion")==1 &&
                      (bool)Read("CompactHome"),"5.5 accepts 5.6 style and its own compatibility flags");
                queue.Reverse();
            }
            else
            {
                Set("Appearance",1);Set("Theme",0);Set("Motion",1);Set("CompactHome",true);
            }
            type.GetMethod("Save")!.Invoke(value,[folder]);
        }
        finally{context.Unload();}
    }
    static void RoundTrip50(string desk)
    {
        var old=SampleLibrary([Chapter(301,"Harbor Vol. 1"),Chapter(302,"Harbor Vol. 2")],301);
        old.Queue=[502,501];old.Pick=[503];old.Folder=desk;
        old.ReaderState.Options.OpenTabs=[new(new(Area.Detail,Id:301),"Harbor")];
        old.Save(desk);
        using(var sql=new Sqlite(Store45.PathFor(desk)))sql.Run("DELETE FROM settings WHERE id=4");
        CompareAgainst45(desk,false,true);
        using var shelf=new Shelf(desk,new ReviewSource());
        var path=Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-5.1.json").Single();
        var before=JsonSerializer.Deserialize<Library>(File.ReadAllBytes(path))!;
        Check(before.Queue.SequenceEqual([502,501])&&before.Favorites.SequenceEqual([301])&&before.ReaderState.Options.OpenTabs.Single().Route.Id==301,
            "pre-upgrade snapshot preserves 5.0 queue, favorites and open tabs");
        var db=shelf.Books;
        Check(db.Tracking.Artists.Count==0&&db.Tracking.Reports.Count==0&&db.Tracking.Hover,
            "5.0 upgrade initializes independent tracking settings");
        db.Tracking.Automatic=false;
        db.Tracking.Artists[77]=ArtistWatch.Create(new(77,"artist","Mori"),DateTimeOffset.UtcNow);
        db.Tracking.Reports[301]=new(Chapter(301,"Harbor Vol. 1"),[Chapter(302,"Harbor Vol. 2")],DateTimeOffset.UtcNow);
        db.Tracking.Hidden.Add(302);
        db.Tracking.Choices.Preferred.Add(302);db.Tracking.Choices.Corrections[302]=new(301,false);
        db.ReaderState.Options.OpenTabs.Add(new(new(Area.Completion),"系列补全"));
        db.Save(desk);
        shelf.Close();
        CompareAgainst45(desk,true,true);
        var read=Library.Load(desk);
        Check(read.Queue.SequenceEqual([501,502])&&read.Pick.SequenceEqual([503])&&read.Favorites.SequenceEqual([301]),
            "older 5.0 reprioritization survives while selection and favorites stay intact");
        Check(read.Tracking.Artists[77].Artist.Name=="Mori"&&!read.Tracking.Automatic&&read.Tracking.Hidden.SetEquals([302])&&
            read.Tracking.Reports[301].Matches.Single().Id==302,"5.0 rewrite preserves 5.1-specific settings and series results");
        Check(read.Tracking.Choices.Preferred.SetEquals([302])&&read.Tracking.Choices.Corrections.GetValueOrDefault(302)==new SeriesCorrection(301,false),
            "5.0 rewrite preserves 5.2 edition preferences and corrections");
        Check(read.ReaderState.Options.OpenTabs.Any(m=>m.Route.Area==Area.Completion),
            "new navigation values round-trip in the 5.0 options serializer");
        using var again=new Shelf(desk,new ReviewSource());
        Check(Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-5.1.json").Length==1,"upgrade snapshot runs only once");
        again.Close();
    }
    static void RoundTrip51(string desk,bool patch=false,bool transfer=false)
    {
        var previous=SampleLibrary([Chapter(301,"Harbor Vol. 1"),Chapter(302,"Harbor Vol. 2")],301);
        previous.Queue=[502,501];previous.Pick=[503];previous.Folder=desk;
        previous.Tracking.Artists[77]=ArtistWatch.Create(new(77,"artist","Mori"),DateTimeOffset.UtcNow);
        previous.Tracking.PauseUntil=DateTimeOffset.UtcNow.AddHours(10);
        previous.Save(desk);
        using(var sql=new Sqlite(Store45.PathFor(desk)))
        {
            sql.Run("DELETE FROM settings WHERE id=52");
            if(!patch)sql.Run("DELETE FROM settings WHERE id=511");
            sql.Run("UPDATE settings SET value=json_set(value,'$.PauseUntil',?) WHERE id=4",previous.Tracking.PauseUntil.ToString("O"));
        }
        CompareAgainst45(desk,false,version51:true,version511:patch,version512:transfer);
        string original=transfer?"5.1.2":patch?"5.1.1":"5.1", backup=patch?"*-before-5.2.json":"*-before-5.1.1.json";
        var flags=Feature.Sync|Feature.AutoSeries|Feature.Package|Feature.Pictures;
        using(var shelf=new Shelf(desk,new ReviewSource()))
        {
            var path=Directory.GetFiles(Path.Combine(desk,"backups"),backup).Single();
            var copy=JsonSerializer.Deserialize<Library>(File.ReadAllBytes(path))!;
            Check(copy.Queue.SequenceEqual([502,501])&&copy.Tracking.Artists.ContainsKey(77)&&copy.Favorites.SequenceEqual([301]),
                original+" upgrade snapshot has queue, follows and favorites");
            Check(shelf.Books.Tracking.PausedAuthors>DateTimeOffset.UtcNow &&
                  shelf.Books.Tracking.PausedAuthors==shelf.Books.Tracking.PausedSeries,
                original+" pause migrates to both independent checkpoints");
            shelf.Settings.DisabledNetwork=flags;shelf.SaveSettings();
            var choices=shelf.Books.Tracking.Choices;
            choices.Preferred.Add(302);choices.Corrections[302]=new(301,true);
            shelf.Books.SaveTracking(desk);
        }
        CompareAgainst45(desk,true,version51:true,version511:patch,version512:transfer);
        using var read=new Shelf(desk,new ReviewSource());
        Check(read.Settings.DisabledNetwork==flags && read.Rates.Network.Disabled==flags &&
              read.Books.Queue.SequenceEqual([501,502]) && read.Books.Pick.SequenceEqual([503])&&read.Books.Tracking.Artists.ContainsKey(77),
            original+" rewrite retains user ordering and network restrictions on return");
        Check(read.Books.Tracking.Choices.Preferred.SetEquals([302])&&read.Books.Tracking.Choices.Corrections.GetValueOrDefault(302)==new SeriesCorrection(301,true),
            original+" rewrite preserves 5.2 edition preferences and corrections");
        Check(Directory.GetFiles(Path.Combine(desk,"backups"),backup).Length==1&&Directory.GetFiles(Path.Combine(desk,"backups"),"*-before-*.json").Length==1,original+" migration makes exactly one snapshot");
    }
    static void RoundTrip52(string root,bool transfer=false,bool tray=false,bool browse=false,bool lan=false,bool mobile=false,bool icons=false)
    {
        var seed=SampleLibrary([Chapter(301,"Harbor Vol. 1"),Chapter(302,"Harbor Vol. 2")],301);
        seed.Folder=root;seed.Queue=[502,501];seed.Pick=[503];seed.ResumeMode="batch";seed.AutoResume=false;
        var stamp=DateTimeOffset.UtcNow.AddSeconds(-45);
        seed.Grants=[stamp];
        seed.ReaderState.Options.DisabledNetwork=Feature.Pages|Feature.AutoSeries|Feature.Hover;
        seed.Tracking.Choices.Preferred.Add(302);seed.Tracking.Choices.Corrections[302]=new(301,true);
        seed.Save(root);
        int localId=0;
        var version=icons?"5.4.3":mobile?"5.4.0":lan?"5.3.0":browse?"5.2.3":tray?"5.2.2":transfer?"5.2.1":"5.2.0";
        CompareAgainst45(root,false,version52:!transfer&&!tray&&!browse,version521:transfer,version522:tray,version523:browse,version530:lan,version540:mobile,version543:icons);
        using(var desk=new Shelf(root,new ReviewSource()))
        {
            var db=desk.Books;
            Check(db.Queue.SequenceEqual([502,501])&&db.Pick.SequenceEqual([503])&&db.Favorites.SequenceEqual([301])&&
                db.Grants.SequenceEqual([stamp])&&db.ResumeMode=="batch"&&desk.Settings.DisabledNetwork==seed.ReaderState.Options.DisabledNetwork,
                $"5.6.2 reads the {version} queue, pending selection, favorites, limits and networking choices");
            Check(db.Tray,$"5.6.2 keeps the enabled tray preference from {version}");
            if (icons)
            {
                Check(db.Theme == 0 && db.Appearance == 0 && db.Motion == 0,
                    "5.4.3 dark preference becomes classic dark without losing the icon choice");
                // Populate legacy fields as a 5.5.0 installation would have left them.
                db.Motion=1;db.CompactHome=true;
                Check(desk.ChooseAppearance(appearance:3) &&
                    Library.Load(root) is { Theme:0, Appearance:3, Motion:1, CompactHome:true },
                    "5.6.2 saves the chosen theme and preserves legacy preference fields for older launchers");
            }
            Check(desk.CloseToTray,"existing tray users retain X-to-tray on upgrade");
            if(tray||browse)
            {
                var file=Path.Combine(root,"资料保存, 测试.zip");
                using(var zip=System.IO.Compression.ZipFile.Open(file,System.IO.Compression.ZipArchiveMode.Create))
                using(var page=zip.CreateEntry("1.png").Open())page.Write(ReviewArt.Draw(820004,1,true));
                localId=desk.IncludeBook(Packages.Probe(file,default));
                if(browse)
                {
                    desk.Visit(desk.Find(localId)!.Card,1);
                    desk.Settings.Bookmarks.Add(new(new(Area.Reader,Id:localId,Page:1,LocalCopy:true),"局域网续读"));
                }
            }
            db.Tray=false;
            db.Grants.Add(stamp.AddSeconds(2));
            db.ResumeMode="";
            desk.Settings.DisabledNetwork|=Feature.Package;
            desk.SaveSettings();
        }
        CompareAgainst45(root,true,version52:!transfer&&!tray&&!browse,version521:transfer,version522:tray,version523:browse,version530:lan,version540:mobile,version543:icons);
        using var current=new Shelf(root,new ReviewSource());
        Check(current.Books.Queue.SequenceEqual([501,502])&&current.Books.Pick.SequenceEqual([503])&&
            current.Books.Favorites.SequenceEqual([301])&&current.Books.Grants.SequenceEqual([stamp,stamp.AddSeconds(2)])&&
            current.Books.ResumeMode==""&&current.Settings.DisabledNetwork==(seed.ReaderState.Options.DisabledNetwork|Feature.Package),
            $"returning to 5.6.2 keeps a {version} reorder, confirmed choices and both grant timestamps");
        if(tray)Check(current.CloseToTray&&current.Find(localId)?.File?.EndsWith(".zip")==true,"5.2.2 rewrite keeps independent X action and external ZIP reference via compatibility rows");
        if(browse)Check(current.CloseToTray&&current.Find(localId) is {File:not null,Page:1}&&
            current.Settings.Bookmarks.Any(m=>m.Route.Id==localId&&m.Route.LocalCopy&&m.Name=="局域网续读"),
            $"{version} rewrite keeps LAN reading progress, local file, page bookmark and separate X action");
        if(icons) Check(current.Books is { Appearance:3, Motion:1, CompactHome:true, Theme:0 },
            "5.4.3 save preserves theme, motion, density and brightness after returning to 5.6.2");
        Check(!current.Books.Tray,$"{version} preserves the new opt-out when saving the library");
        Check(current.Books.Tracking.Choices.Preferred.SetEquals([302])&&
            current.Books.Tracking.Choices.Corrections.GetValueOrDefault(302)==new SeriesCorrection(301,true),
            "5.2 version preferences and series corrections survive the patch round trip");
        Check(!Directory.EnumerateFiles(root,"*-before-5*.json",SearchOption.AllDirectories).Any(),
            $"{version} to 5.6.2 needs no data migration or new upgrade snapshots");
    }
    static void Work50(string root,bool after,bool version51=false,bool patch=false,bool version52=false,bool tray=false,bool browse=false,bool lan=false,bool transfer=false,bool mobile=false,bool icons=false)
    {
        string filename=Path.GetFullPath(Environment.GetEnvironmentVariable(icons?"NHSHELF_543_DLL":mobile?"NHSHELF_540_DLL":lan?"NHSHELF_530_DLL":transfer?"NHSHELF_512_DLL":browse?"NHSHELF_523_DLL":tray?"NHSHELF_522_DLL":version52&&patch?"NHSHELF_521_DLL":version52?"NHSHELF_52_DLL":patch?"NHSHELF_511_DLL":version51?"NHSHELF_51_DLL":"NHSHELF_50_DLL")!);
        var alc=new AssemblyLoadContext("old version compatibility",isCollectible:true);
        try
        {
            var dll=alc.LoadFromAssemblyPath(filename);
            if(dll.GetName().Version is not {Major:5} v || v.Minor!=(mobile?4:lan?3:version52?2:version51?1:0)||v.Build!=(browse||icons?3:tray||transfer?2:patch?1:0))throw new InvalidOperationException("Unexpected compatibility assembly");
            var type=dll.GetType("NativeShelf.Bookshelf.Library",true)!;
            var value=type.GetMethod("Load")!.Invoke(null,[root])!;
            var queue=(List<int>)type.GetProperty("Queue")!.GetValue(value)!;
            Check(queue.SequenceEqual([502,501])&&((List<int>)type.GetProperty("Favorites")!.GetValue(value)!).SequenceEqual([301]),
                "previous binary reads the existing fixture");
            if(version52)
            {
                var traySetting=type.GetProperty("Tray")!;
                if(!after)traySetting.SetValue(value,true);
                else Check(traySetting.GetValue(value) is false,"old binary accepts disabled tray preference");
            }
            if(icons)
            {
                var previousTheme=type.GetProperty("Theme")!;
                if (!after) previousTheme.SetValue(value,0);
                else Check((int)previousTheme.GetValue(value)! == 0,"theme keeps previous dark mode compatible");
            }
            if(after)queue.Reverse();
            type.GetMethod("Save")!.Invoke(value,[root]);
        }
        finally{alc.Unload();}
    }
}
