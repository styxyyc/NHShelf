param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfLibraryCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/LocalLibrary.cs;$repo/StudioWin/Reader/Archive.cs;$repo/StudioWin/Reader/Formats.cs"/>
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
var root=Directory.CreateTempSubdirectory("SyntheticBooks").FullName;
var folder=Directory.CreateDirectory(Path.Combine(root,"选择")).FullName;
var file=Path.Combine(folder,"海.cbz");
var profile=Path.Combine(root,"A");
var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
using(var zip=ZipFile.Open(file,ZipArchiveMode.Create)){
    for(int i=1;i<=2;i++){using var s=zip.CreateEntry(i+".png").Open();s.Write(png);}
}
var original=File.ReadAllBytes(file);
File.Copy(file,Path.Combine(folder,"Second.ZIP"));
File.WriteAllText(Path.Combine(folder,"bad.cbz"),"broken");
File.WriteAllText(Path.Combine(folder,"ignore.txt"),"ignore");
File.Copy(file,Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"child")).FullName,"unselected.cbz"));
var data=new Book(27,new("Blue Ocean","","Blue Ocean"),new(""),new(""),[new(1,"artist","作者")],2,0,[]);
using(var lib=new LocalLibrary(profile)){
    var one=await lib.ImportAsync([file]);
    Check(one.Entries.Single().Pages==2,"Rust archive + single file");
    var batch=await lib.ImportAsync([folder,file]);
    Check(batch.Entries.Count==2&&batch.Issues.Count==1&&lib.Search().Count==2,"folder, skip child, reject broken, deduplicate");
    await Task.WhenAll(lib.AddDownloadAsync(file,data),lib.AddDownloadAsync(file,data));
    await lib.ImportAsync([file.ToUpperInvariant()]);
    Check(lib.Search("ocean").Single().SiteId==27&&lib.Search("作者").Count==1&&lib.Search().Count==2,"concurrent download + reimport + search");
    using var guest=new LocalLibrary(Path.Combine(root,"guest"));
    Check(guest.Search().Count==0,"profile isolation");
}
using(var lib=new LocalLibrary(profile)){
    Check(lib.Search("#27").Single().Path==file,"persistent reload");
    lib.Remove(file);
    Check(lib.Search().Count==1&&File.ReadAllBytes(file).SequenceEqual(original),"remove record preserves original");
}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Library check failed in $temp"}
