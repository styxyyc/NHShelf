#requires -Version 7.0
# pwsh -File ./PackPreview6.ps1 53c888c
# Input is a clean, self-contained preview publish directory named after the commit.
[CmdletBinding()]
param(
    [Parameter(Mandatory,Position=0)][ValidatePattern('^[a-f0-9]{7,40}$')][string]$BuildTag,
    [string]$PreviewRoot = "$PSScriptRoot/../../Preview/WinUI3",
    [string]$Compiler = "$PSScriptRoot/../../Archive/Windows/History/NHShelf-5.6.1/.build/toolkit/Inno/ISCC.exe",
    [string]$OutputDirectory,
    [string]$BusinessHash,
    [string]$PixelsHash = '1F2B5552E470334C3FFB41FD1B4C35A21CB35E267B525F53C20D5649F9FD12BE'
)
$ErrorActionPreference='Stop'
$BuildTag=$BuildTag.ToLowerInvariant()
$source=(Resolve-Path -LiteralPath "$PreviewRoot/$BuildTag").Path
if(!$OutputDirectory){$OutputDirectory="$source-Installer"}
$target=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$name="NHShelf-Preview-$BuildTag-Setup.exe"
if(Test-Path -LiteralPath "$target/$name"){throw "Refusing to replace $target/$name"}
if(($target+'\').StartsWith($source+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Output inside payload'}

function Get-PayloadManifest {
    $entries=Get-ChildItem -LiteralPath $source -Force -Recurse
    foreach($entry in $entries){
        $path=[IO.Path]::GetRelativePath($source,$entry.FullName)
        if(($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            $entry.Name -match '^(test|demo|sample|probe|screenshots?|reports?|logs?)([._-]|$)'){
            throw "Unexpected entry $path"
        }
        if($entry.PSIsContainer){continue}
        if($entry.Extension -notin '.dll','.mui','.winmd','.xbf','.pri','.png','.ico' -and
           $entry.Name -notmatch '^(NHShelf\.deps\.json|NHShelf\.runtimeconfig\.json|workloads(\.\w+)?\.json|map\.html|(NHShelf|createdump|RestartAgent)\.exe)$'){
            throw "Unexpected file $path"
        }
        "$((Get-FileHash -LiteralPath $entry.FullName).Hash)  $path"
    }
}

foreach($file in 'NHShelf.exe','NHShelf.dll','NHShelf.pri','NHShelf.deps.json','NHShelf.runtimeconfig.json',
        'Main.xbf','App.xbf','coreclr.dll','hostfxr.dll','Microsoft.WindowsAppRuntime.dll','Microsoft.UI.Xaml.dll',
        'nhshelf_core.dll','nhshelf_pixels.dll'){
    if(!(Get-Item -LiteralPath "$source/$file").Length){throw "Missing $file"}
}
$manifest=Get-PayloadManifest
$business=(Get-FileHash -LiteralPath "$source/NHShelf.dll").Hash
if($BusinessHash -and $business -ne $BusinessHash){throw 'Business DLL mismatch'}
$core=(Get-FileHash -LiteralPath "$source/nhshelf_core.dll").Hash
if((Get-FileHash -LiteralPath "$source/nhshelf_pixels.dll").Hash -ne $PixelsHash){throw 'Pixels DLL mismatch'}
$bytes=[IO.File]::ReadAllBytes("$source/NHShelf.dll")
if(![Text.Encoding]::ASCII.GetString($bytes).Contains("NHShelfCoreSha256@$core")){throw 'Core DLL mismatch'}
# .NET user strings can start at either byte alignment.
$strings=[Text.Encoding]::Unicode.GetString($bytes)+[Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1)
if(!$strings.Contains('NHShelf.Preview.') -or $strings.Contains('NHShelf.WinUI') -or
    $strings -match '--(?!startup-check)[a-z-]+-check|--file-entry|--demo'){
    throw 'Expected isolated preview without test entries'
}

$stage=New-Item -ItemType Directory -Path "$PSScriptRoot/dist6/pack-$([guid]::NewGuid())" -Force
& $Compiler /Q "/DBuildTag=$BuildTag" "/DPayload=$source" "/O$stage" "$PSScriptRoot/Preview6.iss"
if($LASTEXITCODE){throw "ISCC failed $LASTEXITCODE"}
if(Compare-Object $manifest (Get-PayloadManifest)){throw 'Payload changed during compile'}
[IO.Directory]::CreateDirectory($target) | Out-Null
[IO.File]::Move("$stage/$name","$target/$name")
[IO.File]::WriteAllLines("$target/$BuildTag-payload.sha256",[string[]]$manifest)
"Files $($manifest.Count), NHShelf.dll $business, Core $core, Pixels $PixelsHash"
Get-FileHash -LiteralPath "$target/$name"
