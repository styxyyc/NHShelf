# Release bytecode first, then offline SDK copies. No device, account or real library.
param([string]$ToolRoot='')
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
& "$PSScriptRoot/VerifyLaunch.ps1" -ToolRoot $ToolRoot
function Invoke-LaunchScene([string]$Name,[string]$Page,[string]$Actions='', [int]$Width=820,
  [int]$Height=1636,[int]$Dpi=320,[string]$Color='light',[string]$Form='phone') {
  & $HarmonyNode tools/Capture.mjs test-output/startup-app $Name $Width $Height $Dpi "pages/$Page" $Color $Form $Actions
  if ($LASTEXITCODE) {throw "$Name did not render"}
  if ($Actions) {
    $last=$Actions.Split('/').Count
    if (!(Test-Path -LiteralPath "test-output/previews/$Name-$last.jpg")) {throw "$Name missing final state"}
  }
}
& "$PSScriptRoot/Preview.ps1" -View Startup -ToolRoot $ToolRoot
Invoke-LaunchScene -Name PhoneLocal8 -Page Recovery -Actions '403,926'
Invoke-LaunchScene -Name PhoneRetry8 -Page Recovery -Actions '403,1051'
Invoke-LaunchScene -Name PhoneOffline8 -Page Launch -Actions '410,742/76,1525/409,1517/715,1524'
Invoke-LaunchScene -Name PadDark8 -Page Launch -Width 1680 -Height 1128 -Dpi 240 -Color dark -Form tablet
Invoke-LaunchScene -Name PadRecovery8 -Page Recovery -Width 1680 -Height 1128 -Dpi 240 -Form tablet
& "$PSScriptRoot/Preview.ps1" -View StoreError -Dark -ToolRoot $ToolRoot
Invoke-LaunchScene -Name RetryShelf8 -Page Launch -Width 824 -Color dark -Actions '412,901'
$summary=foreach($name in @('LaunchBytecode','Startup-phone-light','PhoneLocal8','PhoneRetry8','PhoneOffline8','RetryShelf8','PadDark8','PadRecovery8')){
  $data=[IO.File]::ReadAllText((Join-Path $ProjectRoot "test-output/previews/$name.log"))
  # Previewer 的并发日志会把下一行的时间拼到阶段码后面。阶段码固定两位。
  $codes=([regex]::Matches($data,'B10-(?:0[1-9]|1[0-2])(?:-TYPE|-REF|-RANGE)?') | ForEach-Object { $_.Value }) -join ' '
  $errors=([regex]::Matches($data,'Error message:')).Count
  if ($errors) {throw "$name runtime error"}
  if ($name -notin @('LaunchBytecode','PadRecovery8') -and $codes -notmatch 'B10-08.*B10-12') {throw "$name missing Home or Ready"}
  if ($name -eq 'PhoneLocal8' -and $codes -match 'B10-(09|11)') {throw 'Local start launched network or resume'}
  if ($name -eq 'RetryShelf8' -and $codes -notmatch 'B10-06.*B10-03.*B10-06.*B10-08') {throw 'Missing second attempt'}
  "$name    SDK 'Error message' records = $errors    $codes"
}
$summary|Set-Content -Encoding utf8 test-output/boot-traces.txt
$summary
