# The SDK Previewer sends resolved component trees as well as screenshots.
param([string]$ToolRoot='', [switch]$SkipBuild,[switch]$CheckOnly)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
if (!$SkipBuild -and !$CheckOnly) {
  & "$PSScriptRoot/Preview.ps1" -View LettersManual -ToolRoot $ToolRoot
}
$argvList=@('./tests/preview-ui.mjs')
if ($CheckOnly) {$argvList+='--check'}
& $HarmonyNode @argvList
if ($LASTEXITCODE) {throw 'SDK UI assertions failed'}
