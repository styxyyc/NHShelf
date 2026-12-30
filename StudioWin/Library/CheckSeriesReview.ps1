param([string]$CoreDll = "$PSScriptRoot/../../Core/target/release/nhshelf_core.dll")
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfSeriesCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/SeriesReview.cs;$repo/StudioWin/Library/LocalLibrary.cs;$repo/StudioWin/Reader/Archive.cs;$repo/StudioWin/Reader/Formats.cs"/>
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

@"
using Shelf.Library;
using NativeShelf.Core;
using System.IO.Compression;
using System.Xml.Linq;
static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
try{
    var root=Directory.CreateTempSubdirectory("SyntheticSeries").FullName;
    using var library=new LocalLibrary(root);
    int next=0;
    var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    async Task<LibraryEntry> Add(string title,string author="青森",string series="",string number="",string xmlTitle="",string writer="",bool local=false){
        int id=++next;
        string path=Path.Combine(root,id+".cbz");
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
            using(var page=zip.CreateEntry("1.png").Open())page.Write(png);
            if(series+number+xmlTitle+writer!=""){
                using var xml=zip.CreateEntry("ComicInfo.xml").Open();
                new XElement("ComicInfo",new XElement("Title",xmlTitle),new XElement("Series",series),
                    new XElement("Number",number),new XElement("Writer",writer)).Save(xml);
            }
        }
        if(local)return (await library.ImportAsync([path])).Entries.Single();
        return await library.AddDownloadAsync(path,new Book(id,new(title,"",title),new(""),new(""),
            [new Tag(7,"artist",author)],1,0,[]));
    }
    var third=await Add("星の海 第三巻");
    var first=await Add("星の海 Vol. 01");
    var alternate=await Add("星の海 第１卷");
    var copy=await Add("星の海 Volume 1");
    library.GroupEditions([first,alternate],alternate.LocalKey);
    var other=await Add("星の海 第2卷","南山");
    await Add("星の海 第4卷","南山");
    var extra=await Add("星の海 番外 第2卷");
    var special=await Add("星の海 Vol. 2 Special");
    await Add("星の海 2");
    await Add("星の海 Chapter 2");
    await Add("星の海 第2卷","未知作者");
    await Add("星の海 第2卷",writer:"南山");
    await Add("星の海 第2卷",number:"3");
    await Add("星の海 第2卷",series:"另一部");
    await Add("星の海 第2卷 第3卷");
    await Add("星の海 Vol. 2.5");
    await Add("星の海 Vol. 2-4");
    await Add("星の海 第2卷",xmlTitle:"星の海 第3卷");
    await Add("星の海 第2卷",xmlTitle:"Chapter 2");
    await Add("",series:"雨天",number:"10",xmlTitle:"雨天 第十卷",writer:"林",local:true);
    await Add("",series:"雨天",number:"Vol. 12",writer:"林",local:true);
    await Add("",series:"雨天",number:"11",writer:"林",local:true);
    var conflict=await Add("星の海 第2卷");
    var different=await Add("星の海 第6卷");
    library.GroupEditions([conflict,different],conflict.LocalKey);
    var missing=await Add("星の海 第2卷");
    File.Move(missing.Path,missing.Path+".moved");
    var snapshot=library.Editions();
    var bytes=File.ReadAllBytes(first.Path);
    var report=await SeriesReview.ScanAsync(snapshot);
    var main=report.Series.Single(s=>s.Name=="星の海"&&s.Author=="青森");
    Check(report.Series.Length==3&&main.Volumes.Select(v=>v.Number).SequenceEqual([1,3]),"numeric order and no guessed entries");
    Check(main.Missing.SequenceEqual([2]),"only internal missing volume numbers");
    Check(main.Volumes[0].Editions.Length==2&&main.Volumes[0].Editions.Any(g=>g.Length==2&&g[0]==alternate),"manual edition order and independent alternatives");
    Check(report.Series.Single(s=>s.Author=="南山").Missing.SequenceEqual([3]),"same title, different author, no leading gap");
    Check(report.Specials.SelectMany(g=>g).ToHashSet().SetEquals([special,extra]),"extras separated");
    Check(report.Series.Single(s=>s.Name=="雨天").Missing.SequenceEqual([11]),"Rust ComicInfo fields, Chinese numbers, bare issue excluded");
    Check(report.Issues.Single().Path==missing.Path,"missing file reported");
    Check(report.Unresolved==14,"ambiguous, conflicting and non-volume entries excluded");
    Check(library.Editions().Count==snapshot.Count&&File.ReadAllBytes(first.Path).SequenceEqual(bytes),"library and originals unchanged");
    Check((await SeriesReview.ScanAsync([[first],[copy]])).Series.Length==0,"one volume cannot establish a series");
    var plain=await Add("星の海 ２巻 [English]");
    var range=await Add("星の海 2-4卷");
    var fraction=await Add("星の海 2.5卷");
    var extraCases=await SeriesReview.ScanAsync([[first],[plain with{Language="en"}],[range],[fraction]]);
    Check(extraCases.Series.Single().Volumes.Select(v=>v.Number).SequenceEqual([1,2])&&extraCases.Unresolved==2,"explicit suffix, language label, ranges and decimals");
    var full=await Add("星の海 全三巻");
    Check((await SeriesReview.ScanAsync([[full]])).Specials.Length==1,"omnibus count is not a volume");
    using var cancel=new CancellationTokenSource();
    cancel.Cancel();
    try{await SeriesReview.ScanAsync(snapshot,cancel.Token);throw new Exception("no cancellation");}
    catch(OperationCanceledException){Check(true,"cancellation");}
}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Series review check failed in $temp"}
