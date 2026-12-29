param([string]$AndroidNdk, [string]$OhosNative, [switch]$LinkOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location $PSScriptRoot
try {
    if ($AndroidNdk) {
        $target = 'aarch64-linux-android'
        if (!$LinkOnly) { cargo rustc --locked --release --target $target --crate-type staticlib }
        $out = 'target/jniLibs/arm64-v8a'
        New-Item -ItemType Directory -Force $out | Out-Null
        & "$AndroidNdk/toolchains/llvm/prebuilt/windows-x86_64/bin/clang++.exe" --target=aarch64-linux-android34 -std=c++17 -shared -fPIC -static-libstdc++ "-Wl,--no-undefined" "-Wl,-z,max-page-size=16384" android/bridge.cpp "target/$target/release/libnhshelf_core.a" -ldl -lm -llog -o "$out/libnhcbz_jni.so"
    }
    if ($OhosNative) {
        $target = 'aarch64-unknown-linux-ohos'
        if (!$LinkOnly) { cargo rustc --locked --release --target $target --crate-type staticlib }
        & "$OhosNative/llvm/bin/clang++.exe" --target=aarch64-linux-ohos "--sysroot=$OhosNative/sysroot" -std=c++17 -shared -fPIC -static-libstdc++ "-Wl,--no-undefined" ohos/bridge.cpp "target/$target/release/libnhshelf_core.a" "-lace_napi.z" -ldl -lm -o target/libnhcbz_ohos.so
    }
} finally { Pop-Location }
