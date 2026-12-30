param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfUpgradeCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Upgrade/LegacyShelf.cs;$repo/StudioWin/Upgrade/UpgradeService.cs;$repo/StudioWin/Backup/Envelope.cs;$repo/StudioWin/Library/LocalLibrary.cs;$repo/StudioWin/Reader/Archive.cs;$repo/StudioWin/Reader/Formats.cs"/>
<Compile Include="$repo/App/Core/Models.cs;$repo/App/Core/Sqlite.cs;$repo/App/Core/LocalBooks.cs;$repo/App/Core/PublicationLanguage.cs;$repo/App/Core/Catalog.cs;$repo/App/Core/Transport.cs;$repo/App/Core/NetworkPolicy.cs;$repo/App/Core/RustCore.cs"/>
<Using Include="System.Text.Json"/><Using Include="System.Text.RegularExpressions"/>
<Content Include="nhshelf_core.dll" CopyToOutputDirectory="Always"/>
</ItemGroup>
<Target Name="CoreIdentity" BeforeTargets="GetAssemblyAttributes">
<GetFileHash Files="nhshelf_core.dll"><Output TaskParameter="Hash" PropertyName="CoreHash"/></GetFileHash>
<ItemGroup><AssemblyMetadata Include="NHShelfCoreSha256" Value="`$(CoreHash)"/></ItemGroup>
</Target>
</Project>
"@ | Set-Content "$temp/Check.csproj"

$record = Get-Content "$repo/StudioWin/UserStore.cs" | Where-Object { $_ -like "internal record SavedBook(*" }
"using Api=NativeShelf.Core; namespace Shelf; $record;" | Set-Content "$temp/SavedBook.cs"

@"
using Shelf;
using Shelf.Upgrade;
using Shelf.Library;
using NativeShelf.Core;
using System.IO.Compression;
using System.Security.Cryptography;

static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
var root=Directory.CreateTempSubdirectory("Synthetic58").FullName;
var dest=Directory.CreateTempSubdirectory("Isolated60").FullName;
var source=Path.Combine(root,"shelf4.sqlite");
var path=Path.Combine(root,"合成.cbz");
var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
    for(int i=1;i<=3;i++){using var s=zip.CreateEntry(i+".png").Open();s.Write(png);}
}
var info=new FileInfo(path);
var linked=Path.Combine(root,"linked.zip");
var completed=Path.Combine(root,"download.cbz");
File.Copy(path,linked); File.Copy(path,completed);
const int local=1500000001;
using(var old=new Sqlite(source)){
    old.Run("CREATE TABLE settings(id INTEGER PRIMARY KEY,value TEXT)");
    old.Run("CREATE TABLE books(id INTEGER PRIMARY KEY,value TEXT)");
    old.Run("CREATE TABLE tracking_entries(kind INTEGER,id INTEGER,value TEXT,PRIMARY KEY(kind,id))");
    void Put(int id,object value)=>old.Run("INSERT INTO settings VALUES(?,?)",id,JsonSerializer.Serialize(value));
    Put(1,new {
        Visits=new[]{42,43,44,local}.Select(id=>new {Id=id,Page=id==43?0:2,Total=id==44?4:3,Furthest=3,At=DateTime.UtcNow}),
        Favorites=new[]{42,43},Labels=new Dictionary<int,object>{{5,new{Type="artist",Name="A"}}},
        History=new[]{new{Id=45,Filename=completed,Bytes=info.Length}},
        Folder=root
    });
    Put(3,new {
        Opened=new Dictionary<int,object>{{local,new{File=path,Signature=new string('a',64),Length=info.Length,Written=info.LastWriteTimeUtc.Ticks}}},
        Links=new Dictionary<int,string>{{46,linked},{47,Path.Combine(root,"missing.cbz")}}
    });
    Put(4,new{Artists=new Dictionary<int,object>{{5,new{Artist=new Tag(5,"artist","A")}}}});
    old.Run("INSERT INTO tracking_entries VALUES(1,6,?)",JsonSerializer.Serialize(new{Artist=new Tag(6,"artist","B")}));
    foreach(int id in new[]{42,43,44,45,46,local})
        old.Run("INSERT INTO books VALUES(?,?)",id,JsonSerializer.Serialize(new {Id=id,Pages=3,Title="Test "+id,Cover="galleries/77/cover.jpg",TagIds=new[]{5,12227}}));
}
var sourceHash=SHA256.HashData(File.ReadAllBytes(source));
var stamp=File.GetLastWriteTimeUtc(source);
var original=File.ReadAllBytes(path);
var profile=Path.Combine(dest,"account-7");
using var lib=new LocalLibrary(profile);
using var db=new Sqlite(Path.Combine(dest,"winui-v1.sqlite"));
db.Run("CREATE TABLE shelf(owner INTEGER,kind TEXT,edition TEXT,data BLOB,PRIMARY KEY(owner,kind,edition))");
var prior=new SavedBook(new Card(43,"already here"),[],DateTimeOffset.UtcNow);
db.Run("INSERT INTO shelf VALUES(7,'favorite','43',?)",Codec.Write(prior));
var service=new UpgradeService(dest,7,default);
var plan=service.Preview(source);
Check(plan.History==3&&plan.Favorites==1&&plan.Artists==2&&plan.FileCandidates.Length==4,"5.8 schema preview");
Check(db.Get("SELECT owner FROM shelf",r=>r.Number()).Count==1&&lib.Search().Count==0,"preview without writes");
try{await service.ImportAsync(plan,8,[]);throw new Exception();}catch(InvalidOperationException){Check(true,"wrong target rejected");}
try{await service.ImportAsync(plan,7,[Path.Combine(root,"arbitrary.cbz")]);throw new Exception();}catch(InvalidOperationException){Check(true,"unlisted path rejected");}
var progress=Path.Combine(profile,"progress");
Directory.CreateDirectory(progress);
var conflict=Path.Combine(progress,"web-42-media-77-pages-3.json");
File.WriteAllText(conflict,"{}");
Check(service.Preview(source).History==2,"existing progress excluded from preview");
File.Delete(conflict);
Directory.CreateDirectory(conflict);
try{await service.ImportAsync(plan,7,plan.FileCandidates);throw new Exception();}
catch(Exception e) when(e is UnauthorizedAccessException or IOException){
    Check(lib.Search().Count==0&&db.Get("SELECT owner FROM shelf",r=>r.Number()).Count==1,"rollback both databases");
}
Directory.Delete(conflict);
var result=await service.ImportAsync(plan,7,plan.FileCandidates);
Check(result.Files==3&&result.History==4&&result.Favorites==1&&result.Artists==2&&result.Warnings.Length>=2,"import and skip missing file");
var visits=db.Get("SELECT data FROM shelf WHERE owner=7 AND kind='history'",r=>Codec.Read<SavedBook>(r.Bytes()));
Check(visits.Single(v=>v.Card.Id==42).Furthest==3&&visits.Single(v=>v.Card.Id==44).Page==0&&File.Exists(conflict),"edition and page safety");
var entry=lib.Search("合成").FirstOrDefault()??lib.Search().Single(x=>x.Path==path);
Check(visits.Single(v=>v.LocalPath==path).Edition==entry.LocalKey&&File.Exists(Path.Combine(progress,entry.LocalKey+".json")),"reader local key and progress");
Check(entry.Language=="en","5.8 language from known tag");
var readded=await lib.ImportAsync([path]);
Check(readded.Entries.Single().Language=="en","reimport returns inherited language");
var repeat=await service.ImportAsync(service.Preview(source),7,plan.FileCandidates);
Check(repeat.Files+repeat.Artists+repeat.History+repeat.Favorites==0,"idempotent");
Check(db.Get("SELECT data FROM shelf WHERE kind='favorite' AND edition='43'",r=>Codec.Read<SavedBook>(r.Bytes())).Single().Card.Title=="already here","preserve destination");
Check(db.Get("SELECT owner FROM shelf WHERE owner<>7",r=>r.Number()).Count==0,"identity isolation");
using var cts=new CancellationTokenSource();
var other=new UpgradeService(dest,0,cts.Token);
var guest=other.Preview(source);
Check(guest.Favorites==0,"guest skips account favorites");
cts.Cancel();
try{await other.ImportAsync(guest,0,[]);throw new Exception();}catch(OperationCanceledException){Check(true,"expired session rejected");}
Check(stamp==File.GetLastWriteTimeUtc(source)&&sourceHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(source)))&&original.SequenceEqual(File.ReadAllBytes(path)),"source and archive unchanged");
var oldProfile=Path.Combine(dest,"account-60");
var oldIndex=Directory.CreateDirectory(Path.Combine(oldProfile,"Library"));
using(var oldDb=new Sqlite(Path.Combine(oldIndex.FullName,"books.sqlite3"))){
    oldDb.Run("CREATE TABLE books(identity_path TEXT PRIMARY KEY,path TEXT,local_key TEXT,title TEXT,author TEXT,pages INTEGER,site_id INTEGER)");
    oldDb.Run("INSERT INTO books VALUES(?,?,?,?,?,?,?)",path.ToUpperInvariant(),path,"old-key","original","A",3,42);
}
var metadata=new Book(42,null,null,null,[new Tag(12227,"language","english")],3,0,[]);
using(var upgraded=new LocalLibrary(oldProfile)){
    upgraded.RestoreDownloadLanguages([(path,metadata with {Id=43})]);
    Check(upgraded.Search().Single().Language=="und","6.0 mismatched download ignored");
    upgraded.RestoreDownloadLanguages([(path,metadata)]);
}
using(var reopened=new LocalLibrary(oldProfile)){
    reopened.RestoreDownloadLanguages([(path,metadata with {Tags=[new Tag(29963,"language","chinese")]})]);
    Check(reopened.Search().Single() is {Language:"en",LocalKey:"old-key",Title:"original"},"6.0 index and language survive reopen");
}
var alt=Directory.CreateTempSubdirectory("Downgrade58").FullName;
var fallback=Path.Combine(alt,"shelf4.sqlite");
File.Copy(source,fallback);
using(var old=new Sqlite(fallback)){
    old.Run("DELETE FROM settings WHERE id=3");
    old.Run("INSERT INTO settings VALUES(524,?)",JsonSerializer.Serialize(new Dictionary<int,object>{{local,new{File=path,Signature=new string('b',64),Length=info.Length+4,Written=info.LastWriteTimeUtc.Ticks}}}));
    old.Run("UPDATE settings SET value=? WHERE id=1",JsonSerializer.Serialize(new{Favorites=new[]{44},NeedFullFavorites=true,PendingNewAccount=true}));
}
var fallbackPlan=service.Preview(fallback);
Check(fallbackPlan.FileCandidates.Single()==path&&fallbackPlan.Favorites==0&&fallbackPlan.Warnings.Length>1,"524 fallback and unverified account");
var changed=await service.ImportAsync(fallbackPlan,7,[path]);
Check(changed.Files==0&&changed.Warnings.Any(w=>w.Contains("已变化")),"changed archive rejected");
using(var busy=new FileStream(fallback,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
    try{service.Preview(fallback);throw new Exception();}catch(IOException){Check(true,"busy source rejected");}
}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Upgrade check failed in $temp"}
