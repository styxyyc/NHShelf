#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$QaDirectory = $env:NHSHELF_QA,
    [switch]$Clean,
    [switch]$WithDeviceTests,
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
$variables = @('JAVA_HOME', 'ANDROID_HOME', 'ANDROID_SDK_ROOT', 'GRADLE_USER_HOME',
    'GRADLE_RO_DEP_CACHE', 'ANDROID_USER_HOME', 'ANDROID_AVD_HOME', 'PATH',
    'ANDROID_SERIAL', 'ADB_SERVER_SOCKET', 'ANDROID_ADB_SERVER_PORT', 'ADB_SERVER_PORT', 'NHSHELF_QA')
$before = @{}
foreach ($item in $variables) { $before[$item] = [Environment]::GetEnvironmentVariable($item) }
Push-Location -LiteralPath $PSScriptRoot
try {
    # This workstation has a local toolchain. A clean checkout uses the caller's JDK and SDK.
    if (Test-Path -LiteralPath '.local\env.ps1') { . '.\.local\env.ps1' }
    $env:Path = $env:Path.Replace([string][char]34,'')
    if ($QaDirectory) {
        $env:NHSHELF_QA = (Resolve-Path -LiteralPath $QaDirectory).Path
    }
    if ($env:ANDROID_NDK_HOME) {
        & ../Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME
        & ../Core/BuildMobile.ps1 -AndroidNdk $env:ANDROID_NDK_HOME -AndroidAbi x86_64
    }
    $tasks = @('--no-daemon', '--console=plain')
    if ($Offline) { $tasks += '--offline' }
    if ($Clean) { $tasks += 'clean' }
    $tasks += @('assembleDebug', 'testDebugUnitTest', 'lintDebug')
    if ($WithDeviceTests) { $tasks += ':app:assembleDebugAndroidTest' }
    & .\gradlew.bat @tasks
    if ($LASTEXITCODE -ne 0) { throw "Gradle failed with code $LASTEXITCODE" }
    Get-FileHash -LiteralPath 'app\build\outputs\apk\debug\app-debug.apk' -Algorithm SHA256 | Format-List Hash,Path
} finally {
    foreach ($item in $variables) { [Environment]::SetEnvironmentVariable($item, $before[$item], 'Process') }
    Pop-Location
}
