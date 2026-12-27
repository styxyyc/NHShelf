# 在 SDK 隔离工程实际点击、横滑，并检查 ArkUI 组件树。
param([string]$ToolRoot='', [switch]$SkipBuild, [switch]$CheckOnly)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
if (!$SkipBuild -and !$CheckOnly) {
  & "$PSScriptRoot/Preview.ps1" -View Detail -Tablet -Dark -ToolRoot $ToolRoot
}
$argumentsList=@('./tests/navigation-ui.mjs')
if ($CheckOnly) { $argumentsList+='--check' }
& $HarmonyNode @argumentsList
if ($LASTEXITCODE) { throw 'SDK navigation assertions failed' }
