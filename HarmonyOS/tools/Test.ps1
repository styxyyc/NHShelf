param([string]$ToolRoot='', [string]$Reference='', [string]$Python='')
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
if (-not $Reference) { $Reference = './tests/reference' }
if (-not (Test-Path -LiteralPath (Join-Path $Reference 'QA/Pages-100.cbz'))) {
  throw '缺少测试资料，请使用完整源码包或指定 -Reference 指向 R2'
}
$ref = (Resolve-Path -LiteralPath $Reference).Path
$env:NHSHELF_REFERENCE=$ref
$bench=Join-Path $ref 'NHShelf-Recs-5.4.2-iOS/benchmark'
[IO.Directory]::CreateDirectory((Join-Path $PWD 'test-output')) | Out-Null
$sum = 0
foreach ($case in @('startup','core','reopen','network','activity','readWindow','explore','volumes','backup','vision','study')) {
  $log = "test-output/$case.log"
  & $HarmonyNode --disable-warning=ExperimentalWarning --import ./tests/loader.mjs "./tests/$case.mjs" *> $log
  if ($LASTEXITCODE) { Get-Content -LiteralPath $log -Tail 24; throw "Failed $case" }
  $last = Get-Content -LiteralPath $log -Tail 1 -Encoding utf8
  if ($case -ne 'study') {
    if ($last -notmatch '^Total (\d+)') { throw "Missing result $case" }
    $sum += [int]$Matches[1]
  }
  "$case  $last"
}
$rank=(Resolve-Path -LiteralPath 'test-output/rankings').Path
& $HarmonyNode ./tests/compare.mjs *> "$rank/positions.txt"
if ($LASTEXITCODE) {throw 'Ranking comparison failed'}
Get-Content "$rank/positions.txt"
if ($Python) {
  foreach ($split in @('dev','holdout','all')){
    & $Python -B -X utf8 "$bench/evaluate.py" "$ref/QA/ios-1.4-ranking.json" "$rank/harmony.json" --split $split *> "$rank/metrics-$split.txt"
    if ($LASTEXITCODE){Get-Content "$rank/metrics-$split.txt" -Tail 9;throw 'Evaluation failed'}
  }
}
"Host assertions passed in $sum groups. Offline only."
