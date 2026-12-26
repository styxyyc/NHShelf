#Requires -Version 7.0
# Package a tested build. Only the files below may enter the distribution.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$folder = 'NHShelf-5.4.3-LAN'
$dist = Join-Path $PSScriptRoot 'dist'
$app = Join-Path $dist $folder
$archive = Join-Path $dist "$folder-Windows-x64.zip"
$manifest = Join-Path $dist 'SHA256SUMS.txt'
$files = @(
    'NHShelf.exe','Demo.cmd','GUIDE.zh-CN.md','GUIDE.en.md','THIRD-PARTY.md',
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
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -notlike '5.4.3.*') {
    throw 'Run Build.ps1 for NHShelf 5.4.3 first.'
}
foreach ($name in $files) {
    $item = Get-Item -LiteralPath (Join-Path $app $name)
    if ($item.PSIsContainer -or $item.LinkType -or !$item.Length) { throw "Invalid file: $name" }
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
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $manifest)) {
    throw 'Archive or checksums already exist. Keep prior releases outside dist before packaging again.'
}
$zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in $files) {
        $level = if ($name -eq 'NHShelf.exe') { 'NoCompression' } else { 'Optimal' }
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, (Join-Path $app $name), "$folder/$name", [IO.Compression.CompressionLevel]$level)
    }
} finally { $zip.Dispose() }
@($archive,$exe) | ForEach-Object {
    $hash = (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()
    $hash + '  ' + [IO.Path]::GetRelativePath($dist,$_).Replace('\','/')
} | Tee-Object -FilePath $manifest
