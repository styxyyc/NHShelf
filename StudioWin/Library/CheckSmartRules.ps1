param([string]$CoreDll = "$PSScriptRoot/../../Core/target/release/nhshelf_core.dll")
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfSmartCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Library/SmartRules.cs"/>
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

if (!RustCore.Available) throw new Exception("Rust DLL unavailable");
SmartItem[] items = [
    new("42","Moon #1","青森","ja",12,2,4,false,true),
    new("02","MOON #2","Other","en",20,0,0,false,true),
    new("三","新作","青森","ja",12,0,4,false,false),
    new("end","Last",null,null,12,1,12,true,false),
    new("10","Moon #3","青森","ja",11,1,0,false,true)
];
void Check(SmartRule rule, params string[] expected) {
    var actual=SmartRules.Filter(items,rule);
    if(!actual.SequenceEqual(expected))throw new Exception(rule+" => "+string.Join(",",actual));
    Console.WriteLine("PASS "+rule);
}
Check(new(),"42","02","三","end","10");
Check(new("unread"),"02");
Check(new("reading"),"42","三","10");
Check(new("finished"),"end");
Check(new(Query:" ｍｏｏｎ # "),"42","02","10");
Check(new(Query:"森",Language:"JA",MinPages:12),"42","三");
Check(new("reading","青森","ja",12,true),"42");
Check(new("finished",MultiOnly:true));
// Same four editions as Android ShelfRuleTest and HarmonyOS tests/smart.mjs.
// WinUI receives canonical language codes from LocalLibrary.
items = [
    new("again","A","","ja",12,2,12,true,false),
    new("active","B","","zh",12,2,6,false,false),
    new("both","C","","multi",12,0,0,false,false),
    new("none","D","","und",12,0,0,false,false)
];
Check(new("finished",Language:"ja"),"again");
Check(new("reading",Language:"zh"),"active");
Check(new("unread",Language:"multi"),"both");
Check(new("unread",Language:"und"),"none");
// History counts editions even when there is no page to resume.
SmartItem FromProgress(string id,EditionReading p) =>
    new(id,id,"","und",p.Total,p.Current,p.Furthest,p.Finished,false);
items = [
    FromProgress("reread",new(2,12,12)),
    FromProgress("current",new(12,0,12)),
    FromProgress("high-only",new(0,12,12)),
    FromProgress("started",new(0,6,12)),
    FromProgress("unknown-total",new(2,4,0)),
    FromProgress("new",default)
];
Check(new("finished"),"reread","current","high-only");
Check(new("reading"),"started","unknown-total");
Check(new("unread"),"new");
if(SmartRules.Filter([],new()).Length!=0)throw new Exception("empty input");
if(!RustCore.Ahead(0,2,20,false).indices.Any())throw new Exception("existing prefetch failed");
Console.WriteLine("PASS empty input + existing prefetch");
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Smart rules check failed in $temp"}
Get-FileHash "$temp/bin/Debug/net10.0-windows10.0.26100.0/nhshelf_core.dll" | Select-Object -ExpandProperty Hash
