# 从本次构建的未签名 HAP 读取真实字节码，搭配同批 loader.json 和资源测试路由。
# Previewer 没有 UIAbility 的沙箱路径，预期停在 B10-05。这里不能验证真机文件与网络。
param([string]$ToolRoot='')
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
$hap = (Resolve-Path 'entry/build/default/outputs/default/entry-default-unsigned.hap').Path
$intermediate = (Resolve-Path 'entry/build/default/intermediates').Path
$test = Join-Path $PWD 'test-output/launch-bytecode'
$dest = Join-Path $test 'entry/.preview/default/intermediates'
$abc = Join-Path $dest 'loader_out/default/ets/modules.abc'
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($abc)) | Out-Null
$archive = [IO.Compression.ZipFile]::OpenRead($hap)
try {
  $code = $archive.GetEntry('ets/modules.abc')
  if (!$code -or $code.Length -gt 16MB) { throw 'HAP 字节码大小异常' }
  [IO.Compression.ZipFileExtensions]::ExtractToFile($code,$abc,$true)
} finally { $archive.Dispose() }
$expected = (Get-FileHash -LiteralPath (Join-Path $intermediate 'loader_out/default/ets/modules.abc')).Hash
if ((Get-FileHash -LiteralPath $abc).Hash -ne $expected) { throw '当前编译目录与 HAP 不一致，请先重新构建。' }
foreach ($part in @('loader','res')) {
  $out = Join-Path $dest $part
  [IO.Directory]::CreateDirectory($out) | Out-Null
  Copy-Item -Path (Join-Path $intermediate "$part/*") -Destination $out -Recurse -Force
}
if (!(Test-Path -LiteralPath (Join-Path $dest 'loader/default/loader.json'))) { throw '缺少当前版本的模块映射。' }
& $HarmonyNode tools/Capture.mjs $test LaunchBytecode 720 1586 320 pages/Launch light phone
if ($LASTEXITCODE) {throw '预览器没有返回有效首帧。'}
$log=Get-Content -Raw -Encoding utf8 'test-output/previews/LaunchBytecode.log'
if ($log -match 'Error message:|Cannot find module|Uri error\. Uri error' -or
    $log -notmatch 'url: pages/Launch' -or $log -notmatch 'url: pages/Index' -or
    $log -notmatch 'B10-0[56]') {throw '请检查 LaunchBytecode.log，尚未确认到达书库上下文。'}
"Matched modules.abc SHA-256 $expected"
"SDK page load ok. Launch -> Index -> context. Device support and installation remain untested."
