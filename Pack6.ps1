#Requires -Version 7.0
param([Parameter(Mandatory)][string]$Compiler,[Parameter(Mandatory)][string]$Crt)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$out='dist6/NHShelf-6.1.3'
if(Test-Path $out){throw 'Use a clean output directory'}
dotnet publish StudioWin -c Release -r win-x64 --self-contained true -p:IsolatedPreview=false -p:ShelfChecks=false -p:NuGetAudit=false -o $out
if($LASTEXITCODE){throw 'publish failed'}
foreach($name in 'NHShelf.exe','NHShelf.pri','nhshelf_pixels.dll','nhshelf_core.dll','Microsoft.WindowsAppRuntime.dll'){
 if(!(Test-Path "$out/$name")){throw $name}
}
if(Get-ChildItem $out -File -Recurse | Where-Object Name -Match 'demo|sample|voyage|books.json|\.pdb$|\.cbz$'){throw 'Check unexpected payload'}
Copy-Item "$Crt/*.dll" $out
$notices=New-Item -ItemType Directory "$out/licenses" -Force
Copy-Item LICENSE,docs/Windows6.md $out
Copy-Item Core/NOTICE.md "$notices/Core.md"
Copy-Item Native/NOTICE.md "$notices/Pixels.md"
$deps=Get-Content StudioWin/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
foreach($key in $deps.libraries.Keys){
 if($key -notmatch '^Microsoft\.(WindowsAppSDK|NETCore.App.Runtime.win-x64|WindowsDesktop.App.Runtime.win-x64|AspNetCore.App.Runtime.win-x64|Windows.SDK.BuildTools|WindowsAppRuntime)'){continue}
 $folder=Join-Path ($deps.packageFolders.Keys|Select-Object -First 1) $key
 Get-ChildItem $folder -File | Where-Object Name -Match '^(license|notice|third-party-notices)\.(txt|md)$' | ForEach-Object {Copy-Item $_.FullName "$notices/$($key.Replace('/','-'))-$($_.Name)"}
}
$stem="$out-Windows-x64"
[IO.Compression.ZipFile]::CreateFromDirectory((Resolve-Path $out).Path,"$PSScriptRoot/$stem.zip",[IO.Compression.CompressionLevel]::Fastest,$true)
& $Compiler /Q Installer6.iss
if($LASTEXITCODE){throw 'installer failed'}
Get-FileHash "$stem.zip","$stem-Setup.exe" | ForEach-Object { "$($_.Hash.ToLower())  $(Split-Path $_.Path -Leaf)" } | Set-Content dist6/SHA256SUMS.txt -Encoding ascii
