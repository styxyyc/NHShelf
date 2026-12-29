#Requires -Version 7.0
[CmdletBinding()]
param(
    [string] $OutputDirectory = 'dist\NHShelf-5.7.0-LAN',
    [string[]] $PackageSource = @(),
    [string] $ReportDirectory = 'verification\run',
    [switch] $Tests,
    [switch] $ThemeMatrix,
    [switch] $Compatibility,
    [switch] $BrowserTests,
    [switch] $TrayShell,
    [switch] $Smoke
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location $PSScriptRoot
try {
    $feed = @()
    foreach($source in $PackageSource){ $feed += @('--source',$source) }
    if ($PackageSource.Count) { $feed += @('-p:NuGetAudit=false') }
    $outPath = [IO.Path]::GetFullPath($OutputDirectory,$PSScriptRoot)
    $reports = [IO.Path]::GetFullPath($ReportDirectory,$PSScriptRoot)
    $file = Join-Path $outPath 'NHShelf.exe'
    if ((Test-Path -LiteralPath $file) -and ([Diagnostics.FileVersionInfo]::GetVersionInfo($file)).FileVersion -notlike '5.7.0.*') {
        throw 'Choose a separate output directory, away from old NHShelf launchers.'
    }
    if($Tests -or $ThemeMatrix -or $TrayShell -or $Smoke -or $Compatibility -or $BrowserTests) {
        New-Item -ItemType Directory -Force -Path $reports | Out-Null
    }

    function Invoke-NHShelfSuite([string]$Name) {
        [string[]]$cli = @()
        if ($Name -ne 'native') { $cli = @(('--' + $Name)) }
        $log = Join-Path $reports ($Name+'.txt')
        Write-Host "Running $Name"
        & $checks @cli 2>&1 | Tee-Object -FilePath $log | Select-Object -Last 2
        if($LASTEXITCODE -ne 0 -or (Get-Content -LiteralPath $log -First 1) -ne "SUITE $Name"){
            throw "Failed or mismatched $Name run. See $log"
        }
    }
    & (Join-Path $PSScriptRoot 'Native/Build.ps1') -Tests:$Tests
    # User keys and the actual library are deliberately outside this build path.
    if ($Tests -or $ThemeMatrix -or $TrayShell -or $Compatibility -or $BrowserTests) {
        dotnet restore Checks --locked-mode @feed
        dotnet build Checks -c Release --no-restore --warnaserror
        $checks = Join-Path $PSScriptRoot 'Checks\bin\Release\net10.0-windows\win-x64\NativeChecks.exe'
        if ($Tests) {
            $oldNative = $env:NHSHELF_DISABLE_NATIVE
            try {
                $env:NHSHELF_DISABLE_NATIVE='0'
                Invoke-NHShelfSuite 'pixels'
                $env:NHSHELF_DISABLE_NATIVE='1'
                Invoke-NHShelfSuite 'pixel-fallback'
            } finally { $env:NHSHELF_DISABLE_NATIVE=$oldNative }
            foreach ($name in 'themes','mobile','browse','collection','local-open','tray','transfer','interaction','network','layout','native','integrated','series','series-study','tracking-ui','experience','hover','scale','naming','naming-ui','sources','recommend','challenge','drift','bench','naming-bench') {
                Invoke-NHShelfSuite $name
            }
        }
        if ($ThemeMatrix) {
            Invoke-NHShelfSuite 'covers'
            Invoke-NHShelfSuite 'theme-layout'
            Invoke-NHShelfSuite 'visuals'
        }
        if ($TrayShell) { Invoke-NHShelfSuite 'tray-shell' }
        if ($Compatibility) { Invoke-NHShelfSuite 'compat' }
        if ($BrowserTests) {
            $oldReport = $env:NHSHELF_MOBILE_REPORT
            try {
                $env:NHSHELF_MOBILE_REPORT=Join-Path $reports 'mobile-browser.txt'
                node Checks/MobileBrowser.cjs
                if($LASTEXITCODE -ne 0){throw 'Mobile browser checks failed.'}
            }finally{ $env:NHSHELF_MOBILE_REPORT=$oldReport }
        }
    }

    dotnet restore App --locked-mode -r win-x64 -p:SelfContained=true @feed
    dotnet publish App -c Release -r win-x64 --no-restore --self-contained true -o $outPath --warnaserror
    if (!(Test-Path -LiteralPath $file)) {throw 'Missing executable.'}
    $modules = @('aspnetcorev2_inprocess.dll','D3DCompiler_47_cor3.dll','PenImc_cor3.dll','PresentationNative_cor3.dll','vcruntime140_cor3.dll','wpfgfx_cor3.dll','nhshelf_pixels.dll','nhshelf_core.dll')
    $actual = @(Get-ChildItem -LiteralPath $outPath -File -Filter '*.dll' | Select-Object -ExpandProperty Name)
    if (Compare-Object $modules $actual) { throw 'Published runtime modules do not match the Windows x64 release list.' }
    if ((Get-FileHash -LiteralPath (Join-Path $outPath 'nhshelf_pixels.dll')).Hash -ne
        (Get-FileHash -LiteralPath '.build/native/nhshelf_pixels.dll').Hash) { throw 'Stale decoder. Use a clean release directory.' }
    if(Get-ChildItem -LiteralPath $outPath -File | Where-Object Name -Match '(WebView|\.pdb$|\.sqlite|\.dpapi|\.json$)') {
        throw 'Use a clean release directory. Unexpected dependencies or private data detected.'
    }
    $icons=Join-Path $outPath 'icons'
    New-Item -ItemType Directory -Force -Path $icons | Out-Null
    Copy-Item -LiteralPath 'App/Native.ico' -Destination (Join-Path $icons 'NHShelf.ico')
    Copy-Item -LiteralPath 'App/NativeDark.ico' -Destination (Join-Path $icons 'NHShelf-Dark.ico')
    $licenseDir=Join-Path $outPath 'licenses'
    New-Item -ItemType Directory -Force -Path $licenseDir | Out-Null
    Copy-Item -LiteralPath 'Core/NOTICE.md' -Destination (Join-Path $licenseDir 'NHShelf-Core.txt')
    Copy-Item -LiteralPath 'Native/NOTICE.md' -Destination (Join-Path $licenseDir 'NHShelf-Pixels.txt')
    $assets=Get-Content 'App/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $roots=$assets.packageFolders.Keys
    foreach($name in @('sixlabors.imagesharp','microsoft.aspnetcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64','microsoft.netcore.app.runtime.win-x64')) {
        $found=$false
        foreach($root in $roots) {
            $packages=Join-Path $root $name
            if(!(Test-Path -LiteralPath $packages)){continue}
            $versions=Get-ChildItem -LiteralPath $packages -Directory | Where-Object {
                if($name -eq 'sixlabors.imagesharp'){ $_.Name -eq '3.1.12' } else { $_.Name -match '^10\.\d+\.\d+$' }
            } | Sort-Object { [version]$_.Name } -Descending
            foreach($version in $versions){
                if($name -ne 'sixlabors.imagesharp' -and $assets.project.frameworks.Values.downloadDependencies.Count -gt 0) {
                    $dependency=$assets.project.frameworks.Values.downloadDependencies | Where-Object name -EQ $name | Select-Object -First 1
                    if($dependency -and !$dependency.version.Contains($version.Name)){continue}
                }
                $licenses = Get-ChildItem -LiteralPath $version.FullName -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
                if(!$licenses){continue}
                foreach($notice in $licenses){
                    Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $licenseDir "$name-$($notice.BaseName).txt")
                }
                $found=$true
                break
            }
            if($found){break}
        }
        if(!$found){throw "Missing redistribution license for $name"}
    }
    foreach ($doc in 'GUIDE.zh-CN.md','GUIDE.en.md','THIRD-PARTY.md') {
        $source = Join-Path $PSScriptRoot "docs/$doc"
        if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $outPath }
    }
    @('@echo off','start "" "%~dp0NHShelf.exe" --demo') | Set-Content -LiteralPath (Join-Path $outPath 'Demo.cmd') -Encoding ascii
    if ($Tests -or $TrayShell -or $Smoke) {
        function Start-NHShelfTestWindow([string]$Arguments, [int]$Seconds) {
            $process=Start-Process -FilePath $file -WorkingDirectory $outPath -ArgumentList $Arguments -WindowStyle Hidden -PassThru
            if(!$process.WaitForExit($Seconds*1000)){ $process.Kill(); throw "Timed out running $Arguments" }
            if($process.ExitCode -ne 0){ throw "NHShelf exited with $($process.ExitCode) running $Arguments" }
        }
        if($TrayShell) {
            Start-NHShelfTestWindow '--self-check-tray' 90
            'PASS | Published EXE | embedded tray icon, register, hide twice, X to tray, restore, explicit exit, reload' |
                Set-Content -LiteralPath (Join-Path $reports 'smoke-tray.txt')
        } else { Start-NHShelfTestWindow '--self-check' 90 }
        'PASS | Published EXE | catalog, hover, themed home and embedded scenes, reading, unified favorites, follow, series, selection, queue, discovery, external ZIP, mobile resources, loopback pairing, local media, stop, preferences, restart' |
            Set-Content -LiteralPath (Join-Path $reports 'smoke.txt')
        if($Tests){
            $log = Join-Path $reports 'manager.txt'
            Start-NHShelfTestWindow ('--test "'+$log+'"') 240
            if(!(Select-String -Path $log -Pattern '^PASS' -Quiet)){throw "Manager suite failed. See $log"}
        }
    }
    Get-FileHash -LiteralPath $file -Algorithm SHA256 | Format-List
} finally {
    Pop-Location
}
