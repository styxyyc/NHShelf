param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfBackupCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Backup/AccountBackup.cs;$repo/StudioWin/Backup/Envelope.cs;$repo/App/Core/ShelfFiles.cs"/>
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
using Shelf.Backup;
using NativeShelf.Core;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
static void Check(bool ok,string test){
    if(!ok)throw new Exception(test);
    Console.WriteLine("PASS "+test);
}
static Sqlite Create(string root){
    var db=new Sqlite(Path.Combine(root,"winui-v1.sqlite"));
    db.Run("CREATE TABLE shelf(owner INTEGER,kind TEXT,edition TEXT,data BLOB,PRIMARY KEY(owner,kind,edition))");
    return db;
}
static void Put(Sqlite db,int owner,string kind,SavedBook b){
    db.Run("INSERT OR REPLACE INTO shelf VALUES(?,?,?,?)",owner,kind,kind=="history"?b.Edition:b.Card.Id.ToString(),Codec.Write(b));
}
var root=Directory.CreateTempSubdirectory("BackupSource").FullName;
var dest=Directory.CreateTempSubdirectory("BackupTarget").FullName;
using var a=Create(root);
using var b=Create(dest);
var book=new SavedBook(new Card(42,"Synthetic",Thumbnail:"galleries/71/thumb.jpg",NumPages:50),[],DateTimeOffset.UtcNow,
    Page:11,Furthest:30,Edition:"web-42-media-71-pages-50");
Put(a,7,"history",book);
Put(a,7,"favorite",book);
Put(a,7,"history",book with{Edition="LOCAL",LocalPath="private-file.cbz"});
Put(a,8,"favorite",book with{Card=new Card(33,"other-profile")});
a.Run("INSERT INTO shelf VALUES(7,'vote','42',?)","excluded-private-data"u8.ToArray());
var src=new AccountBackup(root,7,default);
var target=new AccountBackup(dest,7,default);
var code=AccountBackup.NewRecoveryCode();
var path=Path.Combine(root,"one.nhbackup");
Check(src.Export(path,code)==2,"filtered export without accounts table");
var bytes=File.ReadAllBytes(path);
Check(bytes.AsSpan().StartsWith("NHSF1"u8)&&bytes.AsSpan().IndexOf("Synthetic"u8)<0,"encrypted envelope");
try{src.Export(path,code);throw new Exception();}catch(IOException){Check(bytes.SequenceEqual(File.ReadAllBytes(path)),"no overwrite");}
try{target.Preview(path,AccountBackup.NewRecoveryCode());throw new Exception();}catch(InvalidDataException){Check(true,"wrong code rejected");}
var damaged=Path.Combine(root,"bad.nhbackup"); bytes[^1]^=1;File.WriteAllBytes(damaged,bytes);
try{target.Preview(damaged,code);throw new Exception();}catch(CryptographicException){Check(true,"tampering rejected");}
try{new AccountBackup(dest,8,default).Preview(path,code);throw new Exception();}catch(InvalidDataException){Check(true,"cross-account rejected");}
var plan=target.Preview(path,code);
Check(plan.Items.Length==2&&b.Get("SELECT owner FROM shelf",r=>r.Number()).Count==0,"preview read only");
var progress=Path.Combine(dest,"account-7","progress",book.Edition+".json");
Directory.CreateDirectory(Path.GetDirectoryName(progress));
File.WriteAllText(progress,"invalid");
try{target.Apply(plan);throw new Exception();}catch(JsonException){
    Check(b.Get("SELECT owner FROM shelf",r=>r.Number()).Count==0&&File.ReadAllText(progress)=="invalid","progress error rolls back database");
}
File.WriteAllText(progress,"{\"RTL\":true,\"Mode\":2}");
target.Apply(plan);
Check((bool)JsonNode.Parse(File.ReadAllBytes(progress))["RTL"],"reader preferences preserved");
Check(JsonNode.Parse(File.ReadAllBytes(progress))["Page"].GetValue<int>()==11&&target.Preview(path,code).Items.Length==0,"restore + reader progress + idempotence");
var stale=target.Preview(path,code);
Put(b,7,"history",book with{Page=12,Furthest=41});
try{target.Apply(stale);throw new Exception();}catch(InvalidOperationException){Check(true,"stale preview rejected");}
var merge=target.Preview(path,code);
target.Apply(merge);
var kept=b.Get("SELECT data FROM shelf WHERE owner=7 AND kind='history'",r=>Codec.Read<SavedBook>(r.Bytes())).Single();
Check(kept.Page==12&&kept.Furthest==41,"newer local position retained");
using var session=new CancellationTokenSource();
var client=new AccountBackup(dest,7,session.Token);
var cancelled=client.Preview(path,code);session.Cancel();
try{client.Apply(cancelled);throw new Exception();}catch(OperationCanceledException){Check(true,"session cancellation");}
// Only the original 5.8 CLI in this isolated test process uses an environment variable.
Environment.SetEnvironmentVariable("NHSHELF_RECOVERY_CODE",code);
var json=Path.Combine(root,"source.json");
var snapshot=new {Items=new Dictionary<string,object>{{"42",new{Id=42,Pages=50,Cover="galleries/71/cover.jpg"}}},
    Visits=new[]{new{Id=42,Page=9,Furthest=49,Total=50}},Favorites=Array.Empty<int>()};
File.WriteAllBytes(json,JsonSerializer.SerializeToUtf8Bytes(snapshot));
var exported=Envelope.Open(path,code).ToJsonString();
Check(!exported.Contains("private-file")&&!exported.Contains("other-profile")&&!exported.Contains("excluded-private-data"),"no other owner, paths or private rows");
var applied=Path.Combine(root,"applied.json");
ShelfFiles.Exchange(["--apply-shelf","account-7",json,path,applied]);
var old=JsonNode.Parse(File.ReadAllBytes(applied));
Check((int)old["Visits"][0]["Page"]==11&&(int)old["Favorites"][0]==42,"5.8 reads WinUI");
var legacy=Path.Combine(root,"legacy.nhbackup");
ShelfFiles.Exchange(["--export-shelf","account-7","legacy",json,"-",legacy]);
Environment.SetEnvironmentVariable("NHSHELF_RECOVERY_CODE",null);
var imported=target.Preview(legacy,code);
Check(imported.Items.Single().Furthest==49,"WinUI reads 5.8 + Rust merges furthest");
target.Apply(imported);
Check((int)JsonNode.Parse(File.ReadAllBytes(progress))["Furthest"]==49,"merged progress written");
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "Backup check failed in $temp"}
