#Requires -Version 7.0
# Use a portrait test emulator, offline, with only a fresh Pages-100.cbz on the shelf.
# This test changes that sample's progress and force-stops the debug app.
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Serial,
    [int]$Port = 5037,
    [string]$Adb = 'adb.exe',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\.local\reader-check')
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\Confirm-PageNumber.ps1"
$package = 'io.github.styxyyc.nhshelf'

function Invoke-TestDevice {
    $result = & $Adb -P $Port -s $Serial @args
    if ($LASTEXITCODE -ne 0) { throw "ADB failed with code $LASTEXITCODE" }
    $result
}

function Get-VisibleNodes {
    $temp = '/data/local/tmp/nhshelf-reader-ui.xml'
    Invoke-TestDevice shell uiautomator dump $temp | Out-Null
    [xml]$xml = (Invoke-TestDevice exec-out cat $temp) -join [Environment]::NewLine
    $xml.SelectNodes("//node[@package='$package']")
}

function Select-Control([string]$Label) {
    $found = Get-VisibleNodes | Where-Object { $_.text -eq $Label -or $_.'content-desc' -eq $Label } |
        Select-Object -First 1
    if (-not $found -or $found.bounds -notmatch '\[(\d+),(\d+)\]\[(\d+),(\d+)\]') {
        throw "Control not found: $Label"
    }
    $x = [int](([int]$Matches[1] + [int]$Matches[3]) / 2)
    $y = [int](([int]$Matches[2] + [int]$Matches[4]) / 2)
    Invoke-TestDevice shell input tap $x $y
    Start-Sleep -Milliseconds 730
}

function Read-Screen([string]$Name) {
    $path = Join-Path $OutputDirectory "$Name.png"
    $tmp = '/data/local/tmp/nhshelf-reader.png'
    Invoke-TestDevice shell screencap -p $tmp
    Invoke-TestDevice pull $tmp $path | Out-Null
    $path
}

function Confirm-VisiblePage([int]$Number, [string]$Prefix = 'page') {
    $tree = Get-VisibleNodes
    if (!($tree | Where-Object { $_.'content-desc' -eq "第 $Number 页" }) -or
        !($tree | Where-Object { $_.text -eq "$Number / 100" })) {
        throw "Page $Number is missing or toolbar disagrees"
    }
    Confirm-PageNumber (Read-Screen "$Prefix-$Number") $Number
}

function Set-Page([int]$Number, [string]$Prefix = 'page') {
    Select-Control '跳页'
    Invoke-TestDevice shell input text $Number
    Start-Sleep -Milliseconds 140
    Invoke-TestDevice shell input keyevent ENTER
    Start-Sleep -Milliseconds 830
    Confirm-VisiblePage $Number $Prefix
}

function Show-NextPage([int]$Expected) {
    $x = [int]($width * .83)
    $y = [int]($height * .5)
    Invoke-TestDevice shell input swipe $x $y ($width - $x) $y 360
    Start-Sleep -Milliseconds 790
    Confirm-VisiblePage $Expected
}

function Start-ReaderTestApp {
    $start = Invoke-TestDevice shell am start -W -n "$package/.MainActivity"
    if (-not ($start -match 'Status: ok')) { throw 'Could not start the debug app' }
    $start | Where-Object { $_ -match 'LaunchState:|TotalTime:' }
    Start-Sleep -Milliseconds 830
}

function Confirm-OfflineResume([int]$Number, [string]$Suffix = '') {
    $previous = Invoke-TestDevice shell pidof $package
    Invoke-TestDevice shell am force-stop $package
    $network = Invoke-TestDevice shell dumpsys connectivity | Select-String 'Active default network: none'
    if (-not $network) { throw 'Disable networking on the test emulator before running this test' }
    $network.Line.Trim()
    Start-ReaderTestApp
    $next = Invoke-TestDevice shell pidof $package
    if (!$next -or $next -eq $previous) { throw 'Expected a fresh process' }
    "PID $previous -> $next"
    Read-Screen "shelf$Suffix-$Number" | Out-Null
    Select-Control "继续阅读第 $Number 页"
    Confirm-VisiblePage $Number "restored$Suffix"
}

if ((Invoke-TestDevice shell getprop ro.kernel.qemu) -ne '1') { throw 'Use a dedicated emulator' }
$dimensions = (Invoke-TestDevice shell wm size | Select-Object -Last 1)
if ($dimensions -notmatch '(\d+)x(\d+)') { throw 'Unknown screen size' }
$width = [int]$Matches[1]
$height = [int]$Matches[2]
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
Start-ReaderTestApp
Select-Control '书架'
Select-Control '本机'
Select-Control 'Pages-100'
Select-Control '开始阅读'
Confirm-VisiblePage 1
Show-NextPage 2
Set-Page 10
Set-Page 100
Set-Page 68
Select-Control '从此页继续'
Invoke-TestDevice shell input keyevent BACK
Start-Sleep -Milliseconds 550
Invoke-TestDevice shell input keyevent BACK
Start-Sleep -Milliseconds 550
Select-Control '发现'
Confirm-OfflineResume 68
Set-Page 5 'look'
Select-Control '返回第 68 页'
Confirm-VisiblePage 68 'back'
Set-Page 5 'unconfirmed'
Confirm-OfflineResume 68 '-after-look'
Set-Page 5
Show-NextPage 6
Confirm-OfflineResume 6
