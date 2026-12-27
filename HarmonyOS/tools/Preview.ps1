param(
  [ValidateSet('Discover','Shelf','Explore','Me','Detail','Reader','Panel','Temporary','Download','Live','Startup','Recovery','StoreError','Plate','Letters','Letters2','Letters3','Letters4','LettersManual','LettersStrip')]
  [string]$View='Discover',
  [switch]$Tablet,
  [switch]$Dark,
  [string]$ToolRoot='',
  [string]$Reference=''
)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
if (-not $Reference) { $Reference='./tests/reference' }
$env:NHSHELF_REFERENCE=(Resolve-Path -LiteralPath $Reference).Path
$env:NHSHELF_PREVIEW_UI='1'
$views=@('Panel','Shelf','Discover','Me','Detail','Reader','Temporary','Download','Explore','Live','Startup','Recovery','StoreError','Plate','Letters','Letters2','Letters3','Letters4','LettersManual','LettersStrip')
$env:NHSHELF_SCENE=$View
$id=[Array]::IndexOf($views,$View)
if ($id -lt 0) {
  $View=$views | Where-Object { $_ -ieq $View }
  $id=[Array]::IndexOf($views,$View)
}
$page = if ($View -eq 'Plate') { 'pages/Plate' } elseif ($View -eq 'Live') { 'pages/PreviewHome' } elseif ($View -eq 'Recovery') { 'pages/Recovery' } elseif ($View -in @('Startup','StoreError')) { 'pages/Launch' } else { 'pages/TestPanel' }
$device = if ($Tablet) { 'tablet' } else { 'phone' }
$color = if ($Dark) { 'dark' } else { 'light' }
$tag = "$View-$device-$color"
$location = if ($View -in @('Startup','Recovery','StoreError')) { 'test-output/startup-app' } else { 'test-output/preview-app' }
$root=Join-Path $PWD $location
$log=Join-Path $PWD "test-output/$tag.log"
$err=Join-Path $PWD "test-output/$tag.err"
$previewer = Join-Path $env:DEVECO_SDK_HOME 'default/openharmony/previewer/common/bin/Previewer.exe'
if (!(Test-Path -LiteralPath $previewer)) { throw '未发现本版本 SDK Previewer.exe' }
& $HarmonyNode --disable-warning=ExperimentalWarning --import ./tests/loader.mjs tools/PreparePreview.mjs
if ($LASTEXITCODE) { throw '准备调试样本失败' }
Push-Location $root
try { & "$PSScriptRoot/LocalPackages.ps1" -Node $HarmonyNode -CommandRoot $CommandRoot } finally { Pop-Location }
$hvargs=@(('"' + $HvigorWrapper + '"'),'--mode','module','-p','module=entry@default','-p','product=default',
  '-p','buildMode=debug','-p','previewMode=true','-p','buildRoot=.preview','-p','compileResInc=false',
  '-p',"previewer.replace.page=$page",'-p',"previewer.replace.srcPath=src/main/ets/$page.ets",
  '--no-incremental','PreviewBuild','--no-daemon','--stacktrace')
# PreviewBuild 会只保留入口页面，导致真实的跨页跳转被移除。启动回归用隔离的完整调试构建。
if ($location -eq 'test-output/startup-app') {
  $hvargs=@(('"' + $HvigorWrapper + '"'),'--mode','module','-p','module=entry@default','-p','product=default',
    '-p','buildMode=debug','-p','buildRoot=.preview','--no-incremental','assembleHap','--no-daemon','--stacktrace')
}
$proc=Start-Process -FilePath $HarmonyNode -WindowStyle Hidden -WorkingDirectory $root -PassThru -RedirectStandardOutput $log -RedirectStandardError $err -ArgumentList $hvargs
try {
  for ($i=0;$i -lt 240;$i++) {
    if ($proc.WaitForExit(500)) {break}
    if (Select-String -Path $log,$err -Pattern 'BUILD SUCCESSFUL|BUILD FAILED' -Quiet) { break }
  }
} finally {
  if (!$proc.HasExited -and !$proc.WaitForExit(1500)) { $proc.Kill(); $proc.WaitForExit() }
  $proc.Dispose()
}
if (!(Select-String -Path $log,$err -Pattern 'BUILD SUCCESSFUL' -Quiet)) {
  Get-Content -LiteralPath $log,$err -Tail 18
  throw "PreviewBuild 失败。查看 test-output/$tag.log 和 .err"
}
# 预览测试入口用 vp 宽度的个位标识场景，正式入口不受影响。
if ($View -eq 'Plate') {
  $width=1000
  $height=1500
  $dpi=320
} elseif ($Tablet) {
  $width=[Math]::Round((1120+$id)*1.5)
  $height=1128
  $dpi=240
} elseif ($View -eq 'Discover') {
  $width=880
  $height=1912
  $dpi=320
} elseif ($View -eq 'Live') {
  $width=984
  $height=1872
  $dpi=384
} else {
  $width=(400+$id)*2
  $height=1636
  $dpi=320
}
& $HarmonyNode tools/Capture.mjs $location $tag $width $height $dpi $page $color $device
$shot=Join-Path $PWD "test-output/previews/$tag.jpg"
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $shot)) { throw '官方预览器没有输出图像' }
if (Select-String -LiteralPath "test-output/previews/$tag.log" -SimpleMatch 'Error message:' -Quiet) {
  throw '预览运行时报告异常，检查 test-output/previews 日志'
}
"Previewer frame saved to $shot"
