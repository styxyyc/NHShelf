param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfDuplicateCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/DuplicateScanner.cs;$repo/StudioWin/Library/LocalLibrary.cs;$repo/StudioWin/Reader/Archive.cs;$repo/StudioWin/Reader/Formats.cs"/>
<Compile Include="$repo/App/Core/Models.cs;$repo/App/Core/Sqlite.cs;$repo/App/Core/LocalBooks.cs;$repo/App/Core/PublicationLanguage.cs;$repo/App/Core/Catalog.cs;$repo/App/Core/Transport.cs;$repo/App/Core/NetworkPolicy.cs;$repo/App/Core/RustCore.cs"/>
<Using Include="System.Text.Json"/><Using Include="System.Text.RegularExpressions"/>
<Content Include="nhshelf_core.dll" CopyToOutputDirectory="Always"/>
</ItemGroup>
</Project>
"@ | Set-Content "$temp/Check.csproj"
@"
using System.IO.Compression;
using Shelf.Library;
using NativeShelf.Core;
static void Check(bool ok,string label){
    if(!ok) throw new Exception(label);
    Console.WriteLine("PASS "+label);
}
var root=Directory.CreateTempSubdirectory("SyntheticDuplicates").FullName;
var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
string Create(string folder,string name,string language,int padding=0){
    string path=Path.Combine(Directory.CreateDirectory(Path.Combine(root,folder)).FullName,name);
    using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
    void Add(string key,byte[] data){
        var entry=zip.CreateEntry(key,CompressionLevel.NoCompression);
        entry.LastWriteTime=new DateTimeOffset(2020,1,1,0,0,0,TimeSpan.Zero);
        using var output=entry.Open();output.Write(data);
    }
    Add("1.png",png);
    Add("extra.dat",new byte[3*1024*1024+padding]);
    Add("language.txt",System.Text.Encoding.UTF8.GetBytes(language));
    return path;
}
var a=Create("原作","A.cbz","ja");
var b=Path.Combine(root,"Other.zip"); File.Copy(a,b);
var c=Create("翻译","A.cbz","zh");
var unique=Create("单本","U.cbz","en",77);
var missing=Path.Combine(root,"missing.cbz");
var unlisted=Path.Combine(root,"outside.cbz");File.Copy(a,unlisted);
var original=File.ReadAllBytes(a);
var stamp=File.GetLastWriteTimeUtc(a);
using var library=new LocalLibrary(Path.Combine(root,"profile"));
var imported=await library.ImportAsync([a,b,c,unique]);
Check(imported.Entries.Count==4&&new FileInfo(a).Length==new FileInfo(c).Length,"synthetic CBZ and ZIP fixtures");
var entries=library.Search().Select(x=>x with{Title="same title",SiteId=42}).ToArray();
LibraryEntry Entry(string path)=>entries.Single(x=>x.Path==path);
var input=new[]{Entry(a),Entry(b),Entry(c),Entry(unique),Entry(a) with{Path=a.ToUpperInvariant()},Entry(a) with{Path=missing}};
using(var locked=new FileStream(unique,FileMode.Open,FileAccess.Read,FileShare.None)){
    var report=await DuplicateScanner.ScanAsync(input,default);
    var group=report.Groups.Single();
    Check(report.HashedFiles==3&&report.UniquePaths==5&&report.Issues.Single().Path==missing,"length filter, alias collapse and missing file");
    Check(group.Entries.Select(x=>x.Path).ToHashSet().SetEquals([a,b]),"exact copies only, no folder scan, translation excluded");
    Check(group.Length==original.Length&&group.Sha256==Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(original)),"full stream SHA256");
}
using(var locked=new FileStream(b,FileMode.Open,FileAccess.Read,FileShare.None)){
    var report=await DuplicateScanner.ScanAsync(entries,default);
    Check(report.Groups.Count==0&&report.Issues.Single().Path==b,"locked candidate skipped");
}
using(var stop=new CancellationTokenSource()){
    try{
        await DuplicateScanner.ScanAsync(entries,stop.Token,new Callback(p=>{if(p.Completed==1)stop.Cancel();}));
        throw new Exception("not cancelled");
    }catch(OperationCanceledException){Check(stop.IsCancellationRequested,"cancel after first hash");}
    try{await DuplicateScanner.ScanAsync(entries,stop.Token);throw new Exception("not cancelled");}
    catch(OperationCanceledException){Check(true,"pre-cancel");}
}
var changed=await DuplicateScanner.ScanAsync(input,default,new Callback(p=>{
    if(p.Completed==p.Candidates)File.SetLastWriteTimeUtc(b,stamp.AddMinutes(1));
}));
Check(changed.Groups.Count==0&&changed.Issues.Any(x=>x.Path==b),"discard stale result");
Check(library.Search().Count==4&&File.ReadAllBytes(a).SequenceEqual(original)&&File.GetLastWriteTimeUtc(a)==stamp&&File.Exists(b),"index and file preservation");
Check((await DuplicateScanner.ScanAsync([],default)).Groups.Count==0,"empty library");
sealed class Callback(Action<DuplicateProgress> report):IProgress<DuplicateProgress>{
    public void Report(DuplicateProgress value)=>report(value);
}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Duplicate check failed in $temp"}
