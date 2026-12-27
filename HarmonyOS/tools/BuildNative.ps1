# Rebuild the offline CPU engine. Does not fetch any dependencies.
param([string]$ToolRoot='', [string]$HostCompiler='', [string]$Model='', [int]$Jobs=8)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
$ndk=Join-Path $CommandRoot 'sdk/default/openharmony/native'
$cm=Join-Path $ndk 'build-tools/cmake/bin'
$vendor=Join-Path $ProjectRoot 'native/vendor/llama-b94959a6.tar.gz'
$hash='8187bbdfefdde123f1e9ed1c8a4be4e16c13a306cfa5f3d42a0024973f3cad91'
if ((Get-FileHash -LiteralPath $vendor).Hash -ne $hash) { throw 'Unexpected offline llama.cpp archive' }
$work=Join-Path $ProjectRoot 'build/n'
$src=Join-Path $work 'v'
[void][IO.Directory]::CreateDirectory($src)
if ((Get-Item $src).LinkType) {throw 'Unexpected link'}
tar -xzf $vendor -C $src
if ($LASTEXITCODE) {throw 'Failed to extract llama.cpp'}
$Jobs=[Math]::Min(14,[Math]::Max(1,$Jobs))
if ($HostCompiler) {
  if (-not (Test-Path -LiteralPath "$HostCompiler/clang++.exe")) {throw 'Pass the llvm-mingw bin folder with -HostCompiler'}
  $env:Path="$cm;$HostCompiler;$env:Path"
  $dir=Join-Path $work 'host'
  $target='translation_probe'
  $extra=@('-DCMAKE_C_COMPILER=clang','-DCMAKE_CXX_COMPILER=clang++','-DCMAKE_RC_COMPILER=llvm-rc')
} else {
  $env:Path="$cm;$env:Path"
  $dir=Join-Path $work 'arm'
  $target='nhshelf'
  $extra=@("-DCMAKE_TOOLCHAIN_FILE=$ndk/build/cmake/ohos.toolchain.cmake",'-DOHOS_ARCH=arm64-v8a','-DOHOS_STL=c++_static')
}
& "$cm/cmake.exe" -S "$ProjectRoot/native" -B $dir -G Ninja -DCMAKE_BUILD_TYPE=Release "-DLLAMA_SRC=$src" @extra
if ($LASTEXITCODE) {throw 'Native configure failed'}
& "$cm/cmake.exe" --build $dir --target $target -j $Jobs
if ($LASTEXITCODE) {throw 'Native build failed'}
if ($HostCompiler) {
  if ($Model) {
    if ((Get-FileHash -LiteralPath $Model).Hash -ne '044b313d29342bd3b2c77cbb64023ca0d209bd9b3247763f9d162767ef2d746a') {throw 'Wrong model'}
    [Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
    & "$dir/translation_probe.exe" $Model
    if ($LASTEXITCODE) { throw 'Offline translation integration test failed' }
  }
} else {
  $so=Join-Path $dir 'libnhshelf.so'
  $meta=& "$ndk/llvm/bin/llvm-readelf.exe" -dhWl $so | Out-String
  if ($LASTEXITCODE -or $meta -notmatch 'AArch64' -or $meta -notmatch 'libace_napi.z.so' -or $meta -match 'RPATH|RUNPATH|libc\+\+_shared|GNU_STACK.*RWE') {throw 'Unexpected shared object'}
  $libs=Join-Path $ProjectRoot 'entry/libs/arm64-v8a'
  [void][IO.Directory]::CreateDirectory($libs)
  Copy-Item -LiteralPath $so -Destination $libs -Force
  Get-FileHash -LiteralPath "$libs/libnhshelf.so" | Format-List Hash,Path
}
