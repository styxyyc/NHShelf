param([Parameter(Mandatory)][string]$CoreDll)
$ErrorActionPreference = "Stop"
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
$temp = [IO.Directory]::CreateTempSubdirectory("NHShelfWebDavCheck").FullName
Copy-Item -LiteralPath $CoreDll -Destination "$temp/nhshelf_core.dll"
@"
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
<TargetFramework>net10.0-windows10.0.26100.0</TargetFramework>
<OutputType>Exe</OutputType><Nullable>annotations</Nullable><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
<ItemGroup>
<Compile Include="$repo/StudioWin/Backup/AccountBackup.cs;$repo/StudioWin/Backup/Envelope.cs;$repo/StudioWin/WebDav/WebDavBackup.cs"/>
<Compile Include="$repo/App/Core/Models.cs;$repo/App/Core/Sqlite.cs;$repo/App/Core/LocalBooks.cs;$repo/App/Core/PublicationLanguage.cs;$repo/App/Core/Catalog.cs;$repo/App/Core/Transport.cs;$repo/App/Core/NetworkPolicy.cs;$repo/App/Core/RustCore.cs"/>
<Using Include="System.Text.Json"/><Using Include="System.Text.RegularExpressions"/>
<FrameworkReference Include="Microsoft.AspNetCore.App"/>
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
using Shelf.WebDav;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using System.Reflection;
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
try {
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
using var caKey=RSA.Create(2048);
var caRequest=new CertificateRequest("CN=NHShelf test CA",caKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
caRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
var now=DateTimeOffset.UtcNow;
using var ca=caRequest.CreateSelfSigned(now.AddHours(-1),now.AddHours(2));
using var serverKey=RSA.Create(2048);
var csr=new CertificateRequest("CN=127.0.0.1",serverKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
var san=new SubjectAlternativeNameBuilder();
san.AddIpAddress(IPAddress.Loopback);csr.CertificateExtensions.Add(san.Build());
csr.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
using var issued=csr.Create(ca,now.AddMinutes(-5),now.AddHours(1),RandomNumberGenerator.GetBytes(16));
using var ephemeral=issued.CopyWithPrivateKey(serverKey);
using var cert=X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx),null);
var builder=WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k=>{
    k.Listen(IPAddress.Loopback,0,l=>l.UseHttps(cert));
    k.Listen(IPAddress.Loopback,0,l=>l.UseHttps(cert));
});
await using var app=builder.Build();
string second="",name="",sentinel="synthetic-only";
int escaped=0,requests=0,puts=0;
byte[] payload=null;
bool conflict=false,redirect=false,unsafeXml=false,wrongAuth=false;
XNamespace d="DAV:";
XElement Row(string path,bool folder=false)=>new XElement(d+"response",
    new XElement(d+"href",path),new XElement(d+"propstat",
        new XElement(d+"prop",new XElement(d+"resourcetype",folder?new XElement(d+"collection"):null),
            new XElement(d+"getcontentlength",payload?.Length??100)),
        new XElement(d+"status","HTTP/1.1 200 OK")));
app.Run(async context=>{
    var req=context.Request;var res=context.Response;
    requests++;
    if(req.Path=="/escape"){escaped++;res.StatusCode=403;return;}
    if(req.Headers.Authorization!="Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes("sample:"+sentinel))){
        wrongAuth=true;res.StatusCode=401;return;
    }
    if(redirect){res.StatusCode=307;res.Headers.Location=second+"/escape";return;}
    if(req.Method=="PROPFIND"){
        res.StatusCode=207;res.ContentType="application/xml";
        var xml=new XElement(d+"multistatus",Row("/shelf/",true));
        if(req.Headers["Depth"]=="1"){
            xml.Add(Row("/shelf/"+name),Row("/shelf/"+name),Row("/other/wrong.nhbackup"),
                Row(second+"/shelf/outside.nhbackup"),Row("/shelf/subdir/item.nhbackup"),
                Row("/shelf/bad%2Fitem.nhbackup"),Row("/shelf/test.txt"),Row("/shelf/folder.nhbackup",true));
        }else if(req.Headers["Depth"]!="0"){res.StatusCode=400;return;}
        await res.WriteAsync((unsafeXml?"<!DOCTYPE fixture>":"")+xml.ToString());return;
    }
    if(req.Method=="PUT"){
        puts++;
        if(req.Headers.IfNoneMatch!="*"){res.StatusCode=428;return;}
        if(conflict){res.StatusCode=412;return;}
        name=Path.GetFileName(req.Path.Value);
        using var buffer=new MemoryStream();await req.Body.CopyToAsync(buffer);
        payload=buffer.ToArray();res.StatusCode=201;return;
    }
    if(req.Method=="GET"&&req.Path=="/shelf/"+name){
        res.StatusCode=200;await res.Body.WriteAsync(payload);return;
    }
    res.StatusCode=405;
});
await app.StartAsync();
var urls=app.Urls.ToArray();
second=urls[1];
var address=new Uri(urls[0]+"/shelf");
// The temporary test process only trusts its ephemeral root. No OS trust store modification.
WebDavBackup Client(bool trust){
    var service=new WebDavBackup(address,"sample",sentinel);
    var transport=(SocketsHttpHandler)typeof(WebDavBackup).GetField("transport",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(service);
    transport.UseProxy=false;
    if(trust)transport.SslOptions.CertificateChainPolicy=new X509ChainPolicy{
        TrustMode=X509ChainTrustMode.CustomRootTrust,CustomTrustStore={ca},RevocationMode=X509RevocationMode.NoCheck
    };
    return service;
}
foreach(string bad in new[]{"http://127.0.0.1/","https://test@127.0.0.1/","https://127.0.0.1/?x=1"}){
    try{using var invalid=new WebDavBackup(new Uri(bad),"sample",sentinel);throw new Exception("unsafe endpoint");}
    catch(ArgumentException){}
}
Check(requests==0,"invalid endpoints rejected before network");
using(var invalid=Client(false)){
    try{await invalid.CheckAsync();throw new Exception("accepted self-signed root");}
    catch(HttpRequestException e){Check(e.InnerException is System.Security.Authentication.AuthenticationException && e.InnerException.InnerException==null && requests==0,"untrusted TLS rejected");}
}
using var dav=Client(true);
await dav.CheckAsync();
Check(requests==1&&!wrongAuth,"HTTPS PROPFIND depth zero");
var uploaded=await dav.UploadAsync(src,code);
Check(name==uploaded.Name&&payload.AsSpan().StartsWith("NHSF1"u8)&&
    !Encoding.UTF8.GetString(payload).Contains("Synthetic")&&!Encoding.UTF8.GetString(payload).Contains(code),"conditional encrypted PUT");
var original=payload.ToArray();
conflict=true;
try{await dav.UploadAsync(src,code);throw new Exception("conflict ignored");}
catch(IOException){Check(puts==2&&original.SequenceEqual(payload),"412 preserved existing backup without retry");}
conflict=false;
var files=await dav.ListAsync();
Check(files.Single().Name==name&&files.Single().Bytes==payload.Length,"list immediate backup children only");
unsafeXml=true;
try{await dav.ListAsync();throw new Exception("accepted DTD");}
catch(System.Xml.XmlException){Check(true,"DTD rejected");}
unsafeXml=false;
int previous=requests;
foreach(string bad in new[]{"../x.nhbackup","sub/x.nhbackup","a%2Fb.nhbackup",second+"/escape.nhbackup"}){
    try{await dav.DownloadPreviewAsync(bad,target,code);throw new Exception("unsafe name");}
    catch(ArgumentException){}
}
Check(requests==previous,"invalid remote names rejected locally");
redirect=true;
try{await dav.DownloadPreviewAsync(name,target,code);throw new Exception("followed redirect");}
catch(HttpRequestException e){Check(e.StatusCode==HttpStatusCode.TemporaryRedirect&&escaped==0,"cross-origin redirect not sent");}
try{await dav.UploadAsync(src,code);throw new Exception("redirected PUT");}
catch(HttpRequestException e){Check(e.StatusCode==HttpStatusCode.TemporaryRedirect&&escaped==0&&puts==2,"PUT redirect refused");}
redirect=false;
payload="<!DOCTYPE html>Login required"u8.ToArray();
try{await dav.DownloadPreviewAsync(name,target,code);throw new Exception("accepted login HTML");}
catch(InvalidDataException){Check(true,"login page refused");}
payload=original.ToArray();
payload[^1]^=1;
try{await dav.DownloadPreviewAsync(name,target,code);throw new Exception("accepted damaged ciphertext");}
catch(CryptographicException){Check(true,"damaged encrypted content refused");}
payload=original.ToArray();
try{await dav.DownloadPreviewAsync(name,target,AccountBackup.NewRecoveryCode());throw new Exception("wrong code");}
catch(InvalidDataException){Check(true,"incorrect recovery code rejected");}
try{await dav.DownloadPreviewAsync(name,new AccountBackup(dest,8,default),code);throw new Exception("wrong profile");}
catch(InvalidDataException){Check(true,"wrong account rejected");}
var preview=await dav.DownloadPreviewAsync(name,target,code);
Check(preview.Items.Length==2&&b.Get("SELECT owner FROM shelf",r=>r.Number()).Count==0,"download preview does not apply");
target.Apply(preview);
Check((await dav.DownloadPreviewAsync(name,target,code)).Items.Length==0,"confirmed restore");
using var stop=new CancellationTokenSource();stop.Cancel();
try{await dav.ListAsync(stop.Token);throw new Exception("not cancelled");}
catch(OperationCanceledException){Check(true,"cancellation");}
try{await dav.DownloadPreviewAsync(name,target,code,sync:true);throw new Exception("legacy snapshot used");}
catch(InvalidOperationException){Check(true,"ordinary backup has no sync ancestry");}
var initial=src.Preview(null,null,true);
Check(initial.Outgoing.Length==2 && initial.Items.Length==0 && a.Get("SELECT owner FROM shelf WHERE kind='dav-sync-v1'",r=>r.Number()).Count==0,"read-only initial sync");
var first=await dav.UploadSyncAsync(initial,code);
src.Apply(initial);
var firstBytes=payload.ToArray();
var clear=Envelope.Open(WriteFixture(firstBytes),code);
string WriteFixture(byte[] bytes){var file=Path.Combine(root,"test.nhbackup");File.WriteAllBytes(file,bytes);return file;}
Check(first.Name!=uploaded.Name && clear["records"].AsArray().Count==2 && !clear.ToString().Contains(sentinel) && !clear.ToString().Contains(code) && !clear.ToString().Contains("private-file"),"new encrypted sync file without credentials or local books");
Put(b,7,"history",book with{Page=20});
try{await dav.DownloadPreviewAsync(name,target,code,sync:true);throw new Exception("unrelated overwrite");}
catch(InvalidOperationException){Check(true,"first contact conflict blocked");}
Put(b,7,"history",book);
var alt=book with{Card=new Card(42,"Alternate",Thumbnail:"galleries/72/thumb.jpg",NumPages:50),Edition="web-42-media-72-pages-50",Page=9};
Put(b,7,"history",alt);
var join=await dav.DownloadPreviewAsync(name,target,code,sync:true);
Check(join.Outgoing.Length==1 && join.Items.Length==0,"same work separate edition");
await dav.UploadSyncAsync(join,code);
target.Apply(join);
Put(a,7,"history",book with{Page=37,Furthest=37});
var both=await dav.DownloadPreviewAsync(name,src,code,sync:true);
Check(both.Items.Single().Page==9 && both.Outgoing.Length==1,"two-way preview");
var priorName=name;
conflict=true;
try{await dav.UploadSyncAsync(both,code);throw new Exception("overwrite");}
catch(IOException){Check(name==priorName && a.Get("SELECT edition FROM shelf WHERE edition=?",r=>r.Text(),alt.Edition).Count==0,"conditional failure keeps both sides");}
conflict=false;
await dav.UploadSyncAsync(both,code);
src.Apply(both);
Check(name!=priorName && (await dav.DownloadPreviewAsync(name,src,code,sync:true)).Items.Length==0,"new name and idempotent preview");
var updated=await dav.DownloadPreviewAsync(name,target,code,sync:true);
Check(updated.Items.Single().Page==37,"v1 revision round trip");
await dav.UploadSyncAsync(updated,code);
target.Apply(updated);
var latest=payload;
payload=firstBytes;
try{await dav.DownloadPreviewAsync(name,target,code,sync:true);throw new Exception("old accepted");}
catch(InvalidOperationException){Check(true,"stale ancestry rejected");}
payload=latest;
b.Run("DELETE FROM shelf WHERE owner=7 AND kind='favorite'");
var removed=await dav.DownloadPreviewAsync(name,target,code,sync:true);
Check(removed.Skipped==1 && removed.Items.Length==0 && removed.Outgoing.Length==0,"absence does not infer deletion or restore");
Put(b,7,"favorite",book);
var before=puts;
try{await dav.UploadSyncAsync(removed,code);throw new Exception("stale local");}
catch(InvalidOperationException){Check(before==puts,"stale preview blocked before PUT");}
Put(a,7,"history",book with{Page=44,Furthest=44});
Put(b,7,"history",book with{Page=40,Furthest=40});
var bChange=await dav.DownloadPreviewAsync(name,target,code,sync:true);
await dav.UploadSyncAsync(bChange,code);
target.Apply(bChange);
var concurrent=await dav.DownloadPreviewAsync(name,src,code,sync:true);
var position=concurrent.Ledger["records"].AsArray().Single(x=>x["edition"].GetValue<string>()=="media-71-pages-50");
Check(position["value"]["furthest"].GetValue<int>()==44 && position["revision"].GetValue<long>()==3,"Rust concurrent progress and watermark");
await dav.UploadSyncAsync(concurrent,code);
Put(a,7,"history",book with{Page=47,Furthest=47});
try{src.Apply(concurrent);throw new Exception("stale apply");}
catch(InvalidOperationException){Check(Codec.Read<SavedBook>(a.Get("SELECT data FROM shelf WHERE edition=?",r=>r.Bytes(0),book.Edition).Single()).Page==47,"post-upload change preserved");}
Put(a,7,"history",book with{Card=new Card(45,"Missing media",NumPages:50),Edition="web-45-pages-50"});
try{src.Preview(null,null,true);throw new Exception("missing media accepted");}
catch(SyncBoundary){Check(true,"ambiguous version blocked");}
await app.StopAsync();
}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "WebDAV check failed in $temp"}
