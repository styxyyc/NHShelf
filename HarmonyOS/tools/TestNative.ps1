# Windows only. Compile the exact two product bindings into host-only Node-API modules.
# The app never packages these DLLs or the test adapters.
param([Parameter(Mandatory)][string]$HostCompiler, [Parameter(Mandatory)][string]$Model,
      [string]$ToolRoot='', [switch]$ReuseEngines, [switch]$BindingsOnly)
. "$PSScriptRoot/Environment.ps1" -ToolRoot $ToolRoot
$HostCompiler=(Resolve-Path -LiteralPath $HostCompiler).Path
$Model=(Resolve-Path -LiteralPath $Model).Path
$work=Join-Path $ProjectRoot 'test-output'
[void][IO.Directory]::CreateDirectory($work)
if ((Get-Item -LiteralPath $work).LinkType) {throw 'Unexpected test path'}
$env:Path="$HostCompiler;$env:Path"
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
if (!$ReuseEngines) {
  & "$PSScriptRoot/BuildOCR.ps1" -HostCompiler $HostCompiler -ToolRoot $ToolRoot
  & "$PSScriptRoot/BuildNative.ps1" -HostCompiler $HostCompiler -Model $Model -ToolRoot $ToolRoot
}
& "$env:JAVA_HOME/bin/java.exe" "-Djava.awt.headless=true" tools/QaPixels.java
if($LASTEXITCODE){throw 'Could not decode fixture'}
& ./build/o/host/ocr_probe.exe entry/src/main/resources/rawfile/ocr test-output/plate1.rgba test-output/plate2.rgba test-output/plate3.rgba test-output/plate4.rgba > test-output/qa-ocr.tsv
if($LASTEXITCODE){throw 'OCR probe failed'}
$ndk=Join-Path $CommandRoot 'sdk/default/openharmony/native/sysroot/usr/include'
$exports=(& "$HostCompiler/llvm-readobj.exe" --coff-exports $HarmonyNode) | ForEach-Object {
  if ($_ -match '^\s*Name: (napi_\w+)$') {$Matches[1]}
}
if ($LASTEXITCODE -or $exports -notcontains 'napi_module_register') {throw 'Node-API missing'}
@('LIBRARY node.exe','EXPORTS')+$exports | Set-Content -Encoding ascii -LiteralPath "$work/node.def"
& "$HostCompiler/llvm-dlltool.exe" -m i386:x86-64 -d "$work/node.def" -l "$work/node.a"
if ($LASTEXITCODE) {throw 'Node-API import library'}
$flags=@('-std=c++17','-O2','-DBUILDING_NODE_EXTENSION','-idirafter',$ndk,'-shared','-static','-pthread',"$work/node.a")
& "$HostCompiler/clang++.exe" @flags native/ocr/binding.cpp build/o/host/CMakeFiles/ocr_probe.dir/recognition.cpp.obj build/o/host/engine/src/libncnn.a -o "$work/nhocr.node"
if ($LASTEXITCODE) {throw 'Cannot link ocr binding'}
$gg='build/n/host/engine/ggml/src'
& "$HostCompiler/clang++.exe" @flags native/binding.cpp build/n/host/CMakeFiles/translation_probe.dir/translator.cpp.obj build/n/host/engine/src/libllama.a "$gg/ggml.a" "$gg/ggml-cpu.a" "$gg/ggml-base.a" -o "$work/nhshelf.node"
if ($LASTEXITCODE) {throw 'Cannot link translation binding'}
& $HarmonyNode -e "for (const name of ['nhocr','nhshelf']) console.log(name, Object.getOwnPropertyNames(require('./test-output/'+name+'.node')))"
if ($LASTEXITCODE) {throw 'Cannot load both native bindings'}
if (!$BindingsOnly) {
  & $HarmonyNode --disable-warning=ExperimentalWarning --import ./tests/vision-host.mjs ./tests/end-to-end.mjs $Model
  if ($LASTEXITCODE) {throw 'Offline vision integration failed'}
}
