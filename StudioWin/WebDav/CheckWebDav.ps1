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
await app.StopAsync();
}catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
"@ | Set-Content "$temp/Program.cs"
dotnet run --project "$temp/Check.csproj" -p:UseSharedCompilation=false -p:NuGetAudit=false
if($LASTEXITCODE){throw "WebDAV check failed in $temp"}
