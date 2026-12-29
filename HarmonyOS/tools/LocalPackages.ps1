param([string]$Node, [string]$CommandRoot)
# Only a local file: type declaration is needed. No registry is required.
& $Node "$CommandRoot/ohpm/bin/pm-cli.js" install --registry https://127.0.0.1:1/ --lockfile_stable_order
if ($LASTEXITCODE -or -not (Test-Path -LiteralPath 'entry/oh_modules/libnhcbz_ohos.so/index.d.ts') -or -not (Test-Path -LiteralPath 'entry/oh_modules/libnhocr.so/index.d.ts') -or -not (Test-Path -LiteralPath 'entry/oh_modules/libnhshelf.so/index.d.ts')) {
  throw 'Could not install local native declarations'
}
