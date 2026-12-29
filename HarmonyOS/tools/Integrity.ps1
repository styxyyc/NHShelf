# 在导出的干净源码目录生成交付清单，默认只验证。
param([switch]$Generate)
$ErrorActionPreference='Stop'
$base=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$manifest=Join-Path $base 'SOURCE_SHA256SUMS.txt'
if ($Generate) {
  if (Test-Path -LiteralPath $manifest) { throw '已有清单，请使用新导出的目录。' }
  $rows = Get-ChildItem -LiteralPath $base -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath($base, $_.FullName).Replace('\','/')
    (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $relative
  }
  Set-Content -LiteralPath $manifest -Value $rows -Encoding utf8NoBOM
}
if (!(Test-Path -LiteralPath $manifest)) { throw '找不到源码交付清单。此检查供初次解压后使用。' }
$count=0
foreach ($row in Get-Content -LiteralPath $manifest -Encoding utf8) {
  if ($row -notmatch '^([0-9a-f]{64})  (.+)$') {throw '无效校验清单'}
  $expected=$Matches[1]
  $item=$Matches[2]
  $path=[IO.Path]::GetFullPath((Join-Path $base $item))
  if (!$path.StartsWith($base+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw '清单路径越界' }
  if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $expected) {
    throw "文件缺失或有改动 $item"
  }
  $count++
}
if (!$count) { throw '清单为空' }
"SHA-256 verified $count source files."
