# Rebuild the offline CPU engine. Does not fetch any dependencies.
param([switch]$EngineOnly, [string]$ToolRoot='', [string]$HostCompiler='', [int]$Jobs=8)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
$ndk=Join-Path $CommandRoot 'sdk/default/openharmony/native'
$cm=Join-Path $ndk 'build-tools/cmake/bin'
$vendor=Join-Path $ProjectRoot 'native/vendor/ncnn-20261020.tar.gz'
$hash='fa4410cdeec9894624ade47b68871d6cb188f59134850f06aa8d0bc04bba83cd'
if ((Get-FileHash -LiteralPath $vendor).Hash -ne $hash) { throw 'Unexpected offline ncnn archive' }
$work=Join-Path $ProjectRoot 'build/o'
$src=Join-Path $work 'v'
[void][IO.Directory]::CreateDirectory($src)
if ((Get-Item $src).LinkType) {throw 'Unexpected link'}
tar -xzf $vendor -C $src
if ($LASTEXITCODE) {throw 'Failed to extract ncnn'}
$Jobs=[Math]::Min(14,[Math]::Max(1,$Jobs))
if ($HostCompiler) {
  if (-not (Test-Path -LiteralPath "$HostCompiler/clang++.exe")) {throw 'Pass the llvm-mingw bin folder with -HostCompiler'}
  $env:Path="$cm;$HostCompiler;$env:Path"
  $dir=Join-Path $work 'host'
  $target='ocr_probe'
  $extra=@('-DCMAKE_C_COMPILER=clang','-DCMAKE_CXX_COMPILER=clang++','-DCMAKE_RC_COMPILER=llvm-rc')
} else {
  $env:Path="$cm;$env:Path"
  $dir=Join-Path $work 'arm'
  $target='nhocr'
  $extra=@("-DCMAKE_TOOLCHAIN_FILE=$ndk/build/cmake/ohos.toolchain.cmake",'-DOHOS_ARCH=arm64-v8a','-DOHOS_STL=c++_static')
}
& "$cm/cmake.exe" -S "$ProjectRoot/native/ocr" -B $dir -G Ninja -DCMAKE_BUILD_TYPE=Release "-DNCNN_SRC=$src" @extra
if ($LASTEXITCODE) {throw 'Native configure failed'}
if ($EngineOnly) {$target='ncnn'}
& "$cm/cmake.exe" --build $dir --target $target -j $Jobs
if ($LASTEXITCODE) {throw 'Native build failed'}
if (!$HostCompiler -and !$EngineOnly) {
  $so=Join-Path $dir 'libnhocr.so'
  $meta=& "$ndk/llvm/bin/llvm-readelf.exe" -dhWl $so | Out-String
  if ($LASTEXITCODE -or $meta -notmatch 'AArch64' -or $meta -notmatch 'libace_napi.z.so' -or $meta -match 'RPATH|RUNPATH|libc\+\+_shared|GNU_STACK.*RWE') {throw 'Unexpected shared object'}
  $libs=Join-Path $ProjectRoot 'entry/libs/arm64-v8a'
  [void][IO.Directory]::CreateDirectory($libs)
  Copy-Item -LiteralPath $so -Destination $libs -Force
  Get-FileHash -LiteralPath "$libs/libnhocr.so" | Format-List Hash,Path
}
