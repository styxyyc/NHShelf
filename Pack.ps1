#Requires -Version 7.0
# Package a tested build. Only the files below may enter the distribution.
[CmdletBinding()]
param([string] $Compiler)
$ErrorActionPreference = 'Stop'
$folder = 'NHShelf-5.8.0-LAN'
$dist = Join-Path $PSScriptRoot 'dist'
$app = Join-Path $dist $folder
$archive = Join-Path $dist "$folder-Windows-x64.zip"
$manifest = Join-Path $dist 'SHA256SUMS.txt'
$installer = Join-Path $dist "$folder-Windows-x64-Setup.exe"
$files = @(
    'NHShelf.exe','Demo.cmd','GUIDE.zh-CN.md','GUIDE.en.md','THIRD-PARTY.md',
    'aspnetcorev2_inprocess.dll',
    'D3DCompiler_47_cor3.dll',
    'PenImc_cor3.dll',
    'PresentationNative_cor3.dll',
    'vcruntime140_cor3.dll',
    'wpfgfx_cor3.dll',
    'nhshelf_pixels.dll','nhshelf_core.dll',
    'licenses/NHShelf-Pixels.txt','licenses/NHShelf-Core.txt',
    'icons/NHShelf.ico','icons/NHShelf-Dark.ico',
    'licenses/microsoft.aspnetcore.app.runtime.win-x64-LICENSE.txt',
    'licenses/microsoft.aspnetcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt',
    'licenses/microsoft.netcore.app.runtime.win-x64-LICENSE.txt',
    'licenses/microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt',
    'licenses/microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt',
    'licenses/sixlabors.imagesharp-LICENSE.txt'
)
foreach ($item in @($dist,$app,(Join-Path $app 'icons'),(Join-Path $app 'licenses'))){
    $d = Get-Item -LiteralPath $item
    if (!$d.PSIsContainer -or $d.LinkType) { throw "Expected a regular directory: $item" }
}
$exe = Join-Path $app 'NHShelf.exe'
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -notlike '5.8.0.*') {
    throw 'Run Build.ps1 for NHShelf 5.8.0 first.'
}
foreach ($name in $files) {
    $item = Get-Item -LiteralPath (Join-Path $app $name)
    if ($item.PSIsContainer -or $item.LinkType -or !$item.Length) { throw "Invalid file: $name" }
}
foreach ($pair in @{'licenses/NHShelf-Pixels.txt'='Native/NOTICE.md';'licenses/NHShelf-Core.txt'='Core/NOTICE.md';'nhshelf_pixels.dll'='.build/native/nhshelf_pixels.dll';'nhshelf_core.dll'='.build/native/nhshelf_core.dll'}.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $app $pair.Key)).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $pair.Value)).Hash) {
        throw 'Rebuild the native module and third-party notices before packaging.'
    }
}
foreach ($name in 'GUIDE.zh-CN.md','GUIDE.en.md','THIRD-PARTY.md') {
    if ((Get-FileHash -LiteralPath (Join-Path $app $name)).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot "docs/$name")).Hash) {
        throw "Outdated $name. Rebuild before packaging."
    }
}
foreach ($pair in @{'NHShelf.ico'='Native.ico';'NHShelf-Dark.ico'='NativeDark.ico'}.GetEnumerator()) {
    if ((Get-FileHash -LiteralPath (Join-Path $app "icons/$($pair.Key)")).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot "App/$($pair.Value)")).Hash) {
        throw 'Shortcut icons are out of date. Rebuild before packaging again.'
    }
}
# Existing releases are never overwritten.
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $manifest) -or (Test-Path -LiteralPath $installer)) {
    throw 'Archive or checksums already exist. Keep prior releases outside dist before packaging again.'
}
$packages=@($archive)
if($Compiler){
    $iscc=(Get-Item -LiteralPath $Compiler -ErrorAction Stop).FullName
    if([IO.Path]::GetFileName($iscc) -ine 'ISCC.exe'){throw 'Specify the path to Inno Setup ISCC.exe.'}
    $sources=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Installer.iss') |
        Where-Object {$_ -match '^Source:'} | ForEach-Object {
            if($_ -notmatch '^Source: "\{#Payload\}\\([^"]+)";'){throw 'Unexpected installer source.'}
            $Matches[1].Replace('\','/')
        }
    if(Compare-Object $files $sources){throw 'Installer inputs must match the ZIP payload.'}
    & $iscc '/Qp' (Join-Path $PSScriptRoot 'Installer.iss')
    if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $installer)){throw 'Installer compilation failed.'}
    $packages+=$installer
}
$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in $files) {
        $level = 'Optimal'
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, (Join-Path $app $name), "$folder/$name", [IO.Compression.CompressionLevel]$level)
    }
} finally { $zip.Dispose() }
($packages+@($files | ForEach-Object { Join-Path $app $_ })) | ForEach-Object {
    $hash = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()
    $hash + '  ' + [IO.Path]::GetRelativePath($dist,$_).Replace('\','/')
} | Tee-Object -FilePath $manifest
