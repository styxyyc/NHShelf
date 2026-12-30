# Creates only synthetic test material in a new temporary directory.
param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$out = [IO.Directory]::CreateTempSubdirectory('ShelfDavTest').FullName
Copy-Item $CoreDll "$out/nhshelf_core.dll"
& "$env:JAVA_HOME/bin/keytool.exe" -genkeypair -alias loopback -keyalg RSA -validity 2 -dname CN=localhost -ext SAN=IP:127.0.0.1 -keystore "$out/test.p12" -storetype PKCS12 -storepass synthetic
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Backup/AccountBackup.cs;$repo/StudioWin/Backup/Envelope.cs"/>
<Compile Include="$repo/App/Core/Models.cs;$repo/App/Core/Sqlite.cs;$repo/App/Core/LocalBooks.cs;$repo/App/Core/PublicationLanguage.cs;$repo/App/Core/Catalog.cs;$repo/App/Core/Transport.cs;$repo/App/Core/NetworkPolicy.cs;$repo/App/Core/RustCore.cs"/>
<Using Include="System.Text.Json"/><Using Include="System.Text.RegularExpressions"/>
<Content Include="nhshelf_core.dll" CopyToOutputDirectory="Always"/>
</ItemGroup>
<Target Name="CoreIdentity" BeforeTargets="GetAssemblyAttributes">
<GetFileHash Files="nhshelf_core.dll"><Output TaskParameter="Hash" PropertyName="CoreHash"/></GetFileHash>
<ItemGroup><AssemblyMetadata Include="NHShelfCoreSha256" Value="`$(CoreHash)"/></ItemGroup>
</Target>
</Project>
"@ | Set-Content "$out/Probe.csproj"
$record = Get-Content "$repo/StudioWin/UserStore.cs" | Where-Object { $_ -like 'internal record SavedBook(*' }
"using Api=NativeShelf.Core; namespace Shelf; $record;" | Set-Content "$out/SavedBook.cs"
@'
using Shelf;
using Shelf.Backup;
using NativeShelf.Core;
var root=Directory.CreateTempSubdirectory("SyntheticDav").FullName;
var path=Path.Combine(root,"sample.nhbackup");
var code=Console.ReadLine();
using var db=new Sqlite(Path.Combine(root,"winui-v1.sqlite"));
db.Run("CREATE TABLE shelf(owner INTEGER,kind TEXT,edition TEXT,data BLOB,PRIMARY KEY(owner,kind,edition))");
var service=new AccountBackup(root,7,default);
if(args[0]=="export"){
    var b=new SavedBook(new Card(42,"Synthetic",Thumbnail:"galleries/71/thumb.jpg",NumPages:50),[],DateTimeOffset.UtcNow,
        Page:11,Furthest:30,Edition:"web-42-media-71-pages-50");
    foreach(var kind in new[]{"history","favorite"})
        db.Run("INSERT INTO shelf VALUES(?,?,?,?)",7,kind,kind=="favorite"?"42":b.Edition,Codec.Write(b));
    if(service.Export(path,code)!=2)throw new Exception();
    Console.WriteLine(Convert.ToBase64String(File.ReadAllBytes(path)));
}else{
    File.WriteAllBytes(path,Convert.FromBase64String(Console.ReadLine()));
    var plan=service.Preview(path,code);
    if(plan.Items.Length!=2 || !plan.Items.Any(i=>i.Kind=="favorite" && i.Id==42) ||
       !plan.Items.Any(i=>i.Kind=="history" && i.Id==42 && i.Page==11 && i.Furthest==30))throw new Exception();
    service.Apply(plan);
    if(service.Preview(path,code).Items.Length!=0)throw new Exception();
    Console.WriteLine("OK");
}
'@ | Set-Content "$out/Program.cs"
dotnet build "$out/Probe.csproj" -o "$out/host" -p:UseSharedCompilation=false -p:NuGetAudit=false --source "$HOME/.nuget/packages" | Out-Host
$env:NHSHELF_DAV_PROBE=$out
