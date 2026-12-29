param(
  [ValidateSet('debug','release')][string]$Mode = 'release',
  [string]$ToolRoot = '',
  [switch]$Native,
  [switch]$Icons,
  [switch]$Clean
)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
if ($Native -or -not (Test-Path -LiteralPath 'entry/libs/arm64-v8a/libnhcbz_ohos.so')) {
  & "$ProjectRoot/../Core/BuildMobile.ps1" -OhosNative "$env:DEVECO_SDK_HOME/default/openharmony/native"
}
if ($Native -or -not (Test-Path -LiteralPath 'entry/libs/arm64-v8a/libnhshelf.so')) {
  & "$PSScriptRoot/BuildNative.ps1" -ToolRoot $ToolRoot
}
if ($Native -or -not (Test-Path -LiteralPath 'entry/libs/arm64-v8a/libnhocr.so')) {
  & "$PSScriptRoot/BuildOCR.ps1" -ToolRoot $ToolRoot
}
& "$PSScriptRoot/LocalPackages.ps1" -Node $HarmonyNode -CommandRoot $CommandRoot
if ($Icons) {
  & $HarmonyNode tools/icons.mjs
  if ($LASTEXITCODE -ne 0) { throw '图标生成失败' }
}
if ($Clean) {
  & $HarmonyNode $HvigorWrapper clean --no-daemon
  if ($LASTEXITCODE -ne 0) { throw 'Hvigor clean 出错' }
}
& $HarmonyNode $HvigorWrapper --mode module -p module=entry@default -p product=default -p "buildMode=$Mode" assembleHap --no-daemon --stacktrace
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$Generated = Get-ChildItem -Path 'entry/build/default/outputs/default' -File -Filter '*unsigned.hap'
if (-not $Generated) { throw '没有找到未签名 HAP' }
Get-FileHash -LiteralPath $Generated.FullName -Algorithm SHA256 | Format-List Hash,Path
