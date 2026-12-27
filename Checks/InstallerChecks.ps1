#Requires -Version 7.0
# Launched by PrivateDesktop.ps1 only. Exercise the published per-user installer,
# never an existing installation. No launch task, Explorer icons or real profile.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Report)
$ErrorActionPreference='Stop'
if(!$IsWindows -or $env:NHSHELF_TEST_DESKTOP -notmatch '^NHShelfTest_[0-9a-f]{32}$' -or
    [NHShelfTestDesktop]::Current() -cne $env:NHSHELF_TEST_DESKTOP){throw 'Use the private desktop runner.'}
$root=(Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$reports=(Resolve-Path -LiteralPath (Join-Path $root 'verification')).Path
$d=Get-Item -LiteralPath $Report -Force
if(!$d.PSIsContainer -or $d.Parent.FullName -ne $reports -or $d.LinkType){throw 'Use an isolated report folder.'}
$key='Software\Microsoft\Windows\CurrentVersion\Uninstall\{7A7D663D-0DC0-435A-8530-55C5890839BD}_is1'
$registration='HKCU:\'+$key
foreach($where in @("HKCU:\$key","HKLM:\$key","HKLM:\$($key.Replace('Software\','Software\WOW6432Node\'))")){
    if(Test-Path -LiteralPath $where){throw 'Existing NHShelf setup registration. Exiting without changes.'}
}
$dist=Join-Path $root 'dist'
$source=Join-Path $dist 'NHShelf-5.6.2-LAN'
$installer=Join-Path $dist 'NHShelf-5.6.2-LAN-Windows-x64-Setup.exe'
$hash=(Get-FileHash -LiteralPath $installer).Hash.ToLowerInvariant()
if("$hash  $([IO.Path]::GetFileName($installer))" -notin (Get-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt'))){throw 'Installer not in the release manifest.'}
$target=Join-Path $d.FullName ('安装测试 '+[Guid]::NewGuid().ToString('N'))
if(Test-Path -LiteralPath $target){throw 'Target must be empty.'}
$exe=Join-Path $target 'NHShelf.exe'
$uninstaller=Join-Path $target 'unins000.exe'
function Invoke-SetupCheck([string]$file,[string]$flags) {
    $p=Start-Process -FilePath $file -ArgumentList $flags -WindowStyle Hidden -PassThru
    if(!$p.WaitForExit(120000)){throw "Timeout starting $file"}
    if($p.ExitCode -ne 0){throw "Exit $($p.ExitCode) from $file"}
}
function Assert-SetupTarget {
    $dir=Get-Item -LiteralPath $target -Force
    if($dir.LinkType -or $dir.Parent.FullName -ne $d.FullName -or
        (Get-Item -LiteralPath $uninstaller -Force).LinkType){throw 'Unexpected destination.'}
    $entry=Get-ItemProperty -LiteralPath $registration
    if($entry.DisplayVersion -ne '5.6.2' -or $entry.InstallLocation.TrimEnd('\') -ne $target -or
        $entry.UninstallString.Trim('"') -ne $uninstaller){throw 'Unexpected uninstall registration.'}
}
$common='/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
try {
    foreach($language in 'zh','en'){
        $log=Join-Path $Report ("install-$language.log")
        Invoke-SetupCheck $installer "$common /NOCLOSEAPPLICATIONS /NOICONS /MERGETASKS=!desktopicon /LANG=$language /DIR=""$target"" /LOG=""$log"""
        Assert-SetupTarget
        $n=0
        foreach($item in (Get-ChildItem -LiteralPath $source -File -Recurse)){
            $installed=Join-Path $target ([IO.Path]::GetRelativePath($source,$item.FullName))
            if((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash){
                throw "Installer mismatch: $($item.Name)"
            }
            $n++
        }
        if($n -ne 21){throw "Unexpected payload: $n files"}
        "PASS $language installer has a current-user uninstall entry, $n payload files match the portable build"
        if($language -eq 'zh'){
            # A user-owned file is intentionally left here to check uninstall behavior.
            $marker=Join-Path $target 'Scenes\user-content.txt'
            [void](New-Item -ItemType Directory -Path (Split-Path -Parent $marker))
            [IO.File]::WriteAllText($marker,'preserve')
        }
    }
    Invoke-SetupCheck $exe '--self-check'
    'PASS installed EXE self-check after English reinstallation over Chinese setup'
} finally {
    if((Test-Path -LiteralPath $registration) -and (Test-Path -LiteralPath $uninstaller)){
        Assert-SetupTarget
        Invoke-SetupCheck $uninstaller "$common /LOG=""$Report\uninstall.log"""
        for($i=0;$i -lt 100 -and (Test-Path -LiteralPath $uninstaller);$i++){Start-Sleep -Milliseconds 100}
        if((Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath $exe) -or (Test-Path -LiteralPath $uninstaller)){
            throw 'Uninstall did not remove the application or its registration.'
        }
        'PASS uninstall removed program and its temporary registration'
    }
}
if([IO.File]::ReadAllText($marker) -ne 'preserve' -or @(Get-ChildItem -LiteralPath $target -Recurse -File).Count -ne 1){
    throw 'Uninstall did not preserve precisely the test-owned file.'
}
'PASS reinstall and uninstall retained the user-created file'
