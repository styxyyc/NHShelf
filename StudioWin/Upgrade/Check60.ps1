param(
    [Parameter(Mandatory)][string]$OldRelease,
    [Parameter(Mandatory)][string]$NewRelease
)
$ErrorActionPreference="Stop"
$repo=(Resolve-Path "$PSScriptRoot/../..").Path
$work=[IO.Directory]::CreateTempSubdirectory("NHShelf60-").FullName
$profile=Join-Path $work "synthetic"
Write-Output "Isolated check directory $work"
$seed=@'
            UseProfile(new(12,"A"),"synthetic-A");
            manager.Submit([new(201,"Sample 201","",5,true)]);
            await Until(()=>manager.Jobs.Single().Indexed && library.Search().Count==1);
            var downloaded=library.Search().Single();
            Check(downloaded.SiteId==201 && downloaded.Pages==5 && manager.Jobs.Single().Metadata.Tags.Any(t=>t.Name=="english"),"6.0 download with language");
            var copy=Path.Combine(ProfileRoot,"另一版.cbz");
            File.Copy(downloaded.Path,copy);
            await library.ImportAsync([copy]);
            await OpenArchive(downloaded.Path);
            await Task.Delay(360);
            await readingView.Show(4);
            CloseReader();
            await OpenArchive(copy);
            await Task.Delay(360);
            await readingView.Show(5);
            CloseReader();
            RecordVisit(online.Map(new(202,"Web",Thumbnail:"galleries/302/t.jpg",NumPages:10)),new(2,7));
            Check(history.Count==3 && library.Search().Count==2,"6.0 manual copy and three histories");
            SavePreference(new(ElementTheme.Dark,204,96,512,new(RTL:true,Ahead:1)));
            manager.Configure(manager.Settings with{Auto=false,Tasks=3,Images=3,ByArtist=true});
            manager.Submit([new(203,"Paused","",11,true)]);
            Check(manager.Jobs.Last().State==Phase.Paused,"6.0 paused queue");
            File.WriteAllLines(Path.Combine(DataRoot,"keys.txt"),library.Search().Select(e=>e.LocalKey));
            File.WriteAllLines(Path.Combine(DataRoot,"jobs.txt"),manager.Jobs.Select(j=>j.Key));
            UseProfile(new(13,"B"),"synthetic-B");
            await library.ImportAsync([copy]);
            await OpenArchive(copy);
            await Task.Delay(360);
            await readingView.Show(2);
            CloseReader();
            manager.Submit([new(303,"Other","",9,false)]);
            SavePreference(new(ElementTheme.Light,126));
            Check(history.Single().LastPage==2 && manager.Jobs.Single().State==Phase.Paused,"6.0 second owner same file");
'@
$verify=@'
            void A()=>UseProfile(new(12,"A"),"synthetic-A");
            void B()=>UseProfile(new(13,"B"),"synthetic-B");
            A();
            var files=library.Search();
            var keys=File.ReadAllLines(Path.Combine(DataRoot,"keys.txt"));
            var jobs=File.ReadAllLines(Path.Combine(DataRoot,"jobs.txt"));
            Check(files.Count==2 && files.Select(e=>e.LocalKey).SequenceEqual(keys) && files.All(e=>e.Pages==5 && File.Exists(e.Path)),"6.0 book identities, order, page counts and paths");
            var downloaded=files.Single(e=>e.SiteId==201);
            var copy=files.Single(e=>e.SiteId==0);
            Check(library.Editions().All(g=>g.Length==1) && LocalBooks("").Count==2 && activeShelf.Id=="all","no automatic grouping or filtering");
            Check(desktopPrefs==new Preferences(ElementTheme.Dark,204,96,512,new(RTL:true,Ahead:1)) && Root.RequestedTheme==ElementTheme.Dark,"theme, density, cache and reader preferences");
            Check(manager.Settings is {Auto:false,Tasks:3,Images:3,ByArtist:true} &&
                manager.Jobs.Select(j=>j.Key).SequenceEqual(jobs) && manager.Jobs[0] is {State:Phase.Completed,Done:5,Indexed:true} &&
                manager.Jobs[0].File==downloaded.Path && manager.Jobs[1] is {State:Phase.Paused,Request.Id:203,Total:11},"completed and paused jobs, identities, settings");
            Check(history.Count==3 && history.Any(b=>b.Id==202 && b.LastPage==2 && b.Furthest==7 && b.Edition=="web-202-media-302-pages-10") &&
                readingStates[copy.LocalKey].Finished && readingStates[downloaded.LocalKey].Current==4,"local and online progress, edition and completion");
            await OpenArchive(downloaded.Path);
            await Task.Delay(400);
            Check(readingView.Current==4,"6.0 reader resumes on page 4");
            CloseReader();
            library.GroupEditions(files,downloaded.LocalKey);
            Check(LocalBooks("").Single().LocalKey==downloaded.LocalKey,"explicit default after upgrade");
            ChooseShelf(builtins[3],[]);
            Check(LocalBooks("").Single().LocalKey==copy.LocalKey,"finished shelf selects matching alternate");
            B();
            Check(desktopPrefs==new Preferences(ElementTheme.Light,126) && library.Search().Single().LocalKey==copy.LocalKey &&
                manager.Jobs.Single() is {State:Phase.Paused,Request.Id:303} && activeShelf.Id=="all" &&
                history.Single().LastPage==2 && !readingStates[copy.LocalKey].Finished,"account isolation for preferences, same archive, progress and queue");
            A();
            Check(activeShelf.Id=="finished" && LocalBooks("").Single().LocalKey==copy.LocalKey,"smart selection persists for A");
            ChooseShelf(builtins[0],[]);
            Check(LocalBooks("").Single().LocalKey==downloaded.LocalKey && manager.Jobs.Length==2,"default survives reload and filter, no duplicate queue import");
            Check(library.Search().Single(e=>e.SiteId==201).Language=="en" && copy.Language=="und","retained download language without guessing manual copy");
            ChooseShelf(new("test","English",new(Language:"en")),[]);
            Check(LocalBooks("").Single().LocalKey==downloaded.LocalKey,"restored language usable by Rust filter");
            ChooseShelf(builtins[0],[]);
'@
function Invoke-StorageCheck([string]$rev,[string]$dir,[string]$release,[string]$body){
    $src=Join-Path $work $dir
    New-Item -ItemType Directory "$src/Core/target/release"|Out-Null
    git -C $repo archive --format=zip "--output=$src/source.zip" $rev StudioWin App/Core App/Bookshelf App/Mobile App/Native.ico App/NativeDark.ico Android/app/src/main/res/drawable-nodpi
    if($LASTEXITCODE){throw "Archive failed"}
    [IO.Compression.ZipFile]::ExtractToDirectory("$src/source.zip",$src)
    Copy-Item "$release/nhshelf_core.dll","$release/nhshelf_pixels.dll" "$src/Core/target/release"
    $app="$src/StudioWin"
    $code=Get-Content "$app/Online.cs" -Raw
    $code=$code.Replace('Path.Combine(Path.GetTempPath(),"NHShelf-check-"+Guid.NewGuid().ToString("N"))',('@"'+$profile+'"'))
    if(!$code.Contains($profile)){throw 'Probe root not set'}
    Set-Content "$app/Online.cs" $code
    $probe=Get-Content "$app/MergeProbe.cs" -Raw
    $probe=$probe.Replace('new(pages[0].Path),[],5,0,pages','new(pages[0].Path),[new(12227,"language","english")],5,0,pages')
    $start=$probe.IndexOf('            void Legacy(')
    $end=$probe.IndexOf('        }catch(Exception e){File.AppendAllText(trace,')
    if($start -lt 0 -or $end -le $start){throw 'Unexpected probe layout'}
    Set-Content "$app/MergeProbe.cs" ($probe.Substring(0,$start)+$body+"`n"+'            Check(true,"complete");'+"`n"+$probe.Substring($end))
    Write-Output "$dir $rev core $((Get-FileHash "$release/nhshelf_core.dll").Hash)"
    dotnet publish $app -c Release -p:NuGetAudit=false -p:ShelfChecks=true -o "$src/run" *> "$src/build.log"
    if($LASTEXITCODE){Get-Content "$src/build.log" -Tail 12;throw "Build failed"}
    $proc=Start-Process "$src/run/NHShelf.exe" -ArgumentList '--merge-check' -WindowStyle Hidden -PassThru
    if(!$proc.WaitForExit(70000)){throw "Probe timeout"}
    $log=Get-Content "$src/run/test/integration.txt"
    $log
    if($proc.ExitCode -ne 0 -or $log[-1] -ne 'PASS complete'){throw "Check failed"}
}
Invoke-StorageCheck b6eb09c old $OldRelease $seed
$hashes=Get-ChildItem $profile -File -Recurse -Filter '*.cbz'|Get-FileHash
Invoke-StorageCheck (git -C $repo rev-parse --short HEAD) current $NewRelease $verify
foreach($archive in $hashes){if((Get-FileHash -LiteralPath $archive.Path).Hash -ne $archive.Hash){throw 'CBZ changed'}}
'PASS source bytes unchanged'
