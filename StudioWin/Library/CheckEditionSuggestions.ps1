param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfEditionCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/EditionSuggestions.cs;$repo/StudioWin/Library/LocalLibrary.cs;$repo/StudioWin/Reader/Archive.cs;$repo/StudioWin/Reader/Formats.cs"/>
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
try {
var root=Directory.CreateTempSubdirectory("SyntheticEditions").FullName;
using var library=new LocalLibrary(root);
var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
const string original="夜空の探検隊 第1巻";
Book Metadata(int id,string language){
    var title="Night Explorers Vol. 1 ["+language+"]";
    return new Book(id,new(title,original,"Night Explorers Vol. 1"),new(""),new(""),
        [new(77,"artist","Azure"),new(id+100,"language",language)],2,0,[]);
}
async Task<LibraryEntry> Add(Book book){
    var path=Path.Combine(root,book.Id+".cbz");
    using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
        for(int i=1;i<=2;i++){using var s=zip.CreateEntry(i+".png").Open();s.Write(png);}
    }
    return await library.AddDownloadAsync(path,book);
}
var ja=Metadata(1,"japanese");
var en=Metadata(2,"English");
var zh=Metadata(3,"中文");
var a=await Add(ja);
var b=await Add(en);
var c=await Add(zh);
var before=File.ReadAllBytes(a.Path);
var source=new[]{(a.Path,ja),(b.Path,en),(c.Path,zh)};
var hits=EditionSuggestions.Find(library.Editions(),source);
Check(hits.Length==1&&hits[0].Candidates.Length==3&&
    hits[0].Candidates.Select(x=>x.Language).ToHashSet().SetEquals(["japanese","english","chinese"]),"three languages, exact original, artist and volume");
Check(library.Editions().Count==3&&before.SequenceEqual(File.ReadAllBytes(a.Path)),"suggestions never write");
bool Pair(Book other,LibraryEntry entry=null){
    entry??=b with{Title=other.Summary.EnglishTitle};
    return EditionSuggestions.Find([[a],[entry]],[(a.Path,ja),(entry.Path,other)]).Length!=0;
}
Check(Pair(en with{Tags=[..en.Tags,new(17249,"language","translated")]}),"language and translated marker");
Check(!Pair(Metadata(2,"ja")),"language alias is not another language");
foreach(string lang in new[]{"translated","unknown","und","textless","multi","rewrite"})
    Check(!Pair(Metadata(2,lang)),"no language proof "+lang);
Check(!Pair(en with{Tags=[..en.Tags,new(8,"language","japanese")]}),"multi-language");
Check(!Pair(en with{Title=en.Title with{Japanese=null}}),"missing original");
Check(!Pair(en with{Title=en.Title with{Japanese="夜空の探検隊 第2巻"}}),"different original volume");
Check(!Pair(en with{Title=en.Title with{English="Night Explorers Vol. 2"}}),"English volume conflict");
Check(!Pair(en with{Title=en.Title with{Pretty="Night Explorers Vol. II"}}),"pretty title conflict");
Check(!Pair(en with{Title=en.Title with{Japanese=original+" 番外編"}}),"special edition");
Check(!Pair(en with{Tags=[new(78,"artist","Azure"),en.Tags[1]]}),"same artist name, different ID");
Check(!Pair(en with{Tags=[en.Tags[1]]}),"missing artist");
Check(!Pair(en with{NumPages=3},b with{Pages=3}),"different page counts");
Check(!Pair(en,b with{SiteId=0})&&!Pair(en,b with{SiteId=1}),"unlinked and wrong site ID");
Check(!Pair(en,b with{Title="Night Explorers Vol. 2"}),"conflicting library title");
Check(EditionSuggestions.Find([[a],[b]],[(a.Path,ja),("unrelated",en)]).Length==0,"wrong source path");
var mixed=EditionSuggestions.Find([[a],[b],[c]],[(a.Path,ja),(b.Path,en),(c.Path,en with{Id=3,Title=zh.Title})]);
Check(mixed.Single().Candidates.Select(x=>x.Entry.SiteId).SequenceEqual([1,2]),"conflicting third label kept out of valid pair");
Check(EditionSuggestions.Find([[a],[b]],[(a.Path,ja),(b.Path,en),(b.Path,en)]).Length==0,"ambiguous path metadata");
Check(!Pair(en with{Id=1},b with{SiteId=1}),"one site record cannot be two editions");
Check(!Pair(en,b with{LocalKey=a.LocalKey}),"same local record");
Check(EditionSuggestions.Find([[a],[b]],[]).Length==0,"no metadata, no guess");
var rival=await Add(Metadata(4,"english"));
Check(EditionSuggestions.Find(library.Editions(),[..source,(rival.Path,Metadata(4,"english"))]).Length==0,"ambiguous same-language rivals");
library.GroupEditions([a,b],a.LocalKey);
Check(EditionSuggestions.Find(library.Editions(),source).Length==0&&library.Editions().Any(g=>g.Length==2),"manual group preserved");
}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Edition check failed in $temp"}
