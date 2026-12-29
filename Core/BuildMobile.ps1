param([string]$AndroidNdk, [string]$OhosNative, [switch]$LinkOnly, [ValidateSet('arm64-v8a','x86_64')][string]$AndroidAbi='arm64-v8a')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$oldFlags = $env:CARGO_ENCODED_RUSTFLAGS
Push-Location $PSScriptRoot
try {
    if (!$LinkOnly) {
        $registry = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $HOME '.cargo' }
        $flags = @("--remap-path-prefix=$PSScriptRoot=/Core","--remap-path-prefix=$registry=/cargo")
        if ($oldFlags) { $flags += $oldFlags }
        $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]31
    }
    if ($AndroidNdk) {
        $target = if ($AndroidAbi -eq 'x86_64') { 'x86_64-linux-android' } else { 'aarch64-linux-android' }
        if (!$LinkOnly) { cargo rustc --locked --release --target $target --crate-type staticlib }
        $out = "target/jniLibs/$AndroidAbi"
        New-Item -ItemType Directory -Force $out | Out-Null
        & "$AndroidNdk/toolchains/llvm/prebuilt/windows-x86_64/bin/clang++.exe" "--target=${target}34" -std=c++17 -shared -fPIC -static-libstdc++ "-Wl,--no-undefined" "-Wl,-z,max-page-size=16384" android/bridge.cpp "target/$target/release/libnhshelf_core.a" -ldl -lm -llog -o "$out/libnhcbz_jni.so"
    }
    if ($OhosNative) {
        $target = 'aarch64-unknown-linux-ohos'
        if (!$LinkOnly) { cargo rustc --locked --release --target $target --crate-type staticlib }
        & "$OhosNative/llvm/bin/clang++.exe" --target=aarch64-linux-ohos "--sysroot=$OhosNative/sysroot" -std=c++17 -shared -fPIC -static-libstdc++ "-Wl,--no-undefined" "-Wl,-z,max-page-size=16384" ohos/bridge.cpp "target/$target/release/libnhshelf_core.a" "-lace_napi.z" -ldl -lm -o target/libnhcbz_ohos.so
        $libs = '../HarmonyOS/entry/libs/arm64-v8a'
        New-Item -ItemType Directory -Force $libs | Out-Null
        Copy-Item target/libnhcbz_ohos.so $libs
    }
} finally { $env:CARGO_ENCODED_RUSTFLAGS = $oldFlags; Pop-Location }
