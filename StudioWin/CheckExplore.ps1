$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot 'obj/ExploreDeckCheck'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
@'
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
<ItemGroup><Compile Include="../../ExploreDeck.cs" /></ItemGroup>
</Project>
'@ | Set-Content "$dir/Check.csproj"
@'
using Shelf;
static void Check(bool ok,string name){
    if(!ok)throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
Check((int)ExploreMode.Daily==0 && (int)ExploreMode.Favorites==1 && (int)ExploreMode.Similar==2,"Rust mode mapping");
List<Book> rows=[new(8),new(3)];
var deck=new ExploreDeck(ExploreMode.Daily,1,2);
deck.Locate(rows);
deck.Step(rows,-1);
Check(deck.CurrentId==8 && deck.More,"first boundary");
deck.Step(rows,1);
rows.Add(new(12));
deck.Appended(2);
deck.Locate(rows);
Check(deck.CurrentId==3 && deck.Position==1 && !deck.More,"append keeps current");
deck.Step(rows,1);
Check(deck.CurrentId==12,"advance across pages");
deck.Step(rows,1);
Check(deck.Finished,"end of queue");
deck.Step(rows,-1);
Check(!deck.Finished && deck.CurrentId==12,"review from end");
deck.Step(rows,-1);
deck.Locate([rows[1]]);
Check(deck.Position==0 && deck.CurrentId==3,"filter by identity");
deck.Locate([]);
deck.Locate(rows);
Check(deck.Position==1 && deck.CurrentId==3,"empty filter and return");
var prior=new ExploreDeck(ExploreMode.Similar,0,int.MaxValue);
prior.Locate(rows);
(deck,prior)=(prior,deck);
deck.Step(rows,1);
deck.Step(rows,1);
(deck,prior)=(prior,deck);
Check(deck.CurrentId==3 && prior.CurrentId==12 && prior.Page==0,"independent queue positions");
namespace Shelf { internal record Book(int Id); }
'@ | Set-Content "$dir/Program.cs"
dotnet run --project "$dir/Check.csproj" -p:NuGetAudit=false -p:UseSharedCompilation=false
if($LASTEXITCODE){throw "Explore deck checks failed"}
