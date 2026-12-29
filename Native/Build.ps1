#Requires -Version 7.0
[CmdletBinding()]
param([switch]$Tests)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root '.build/cargo'
$output = Join-Path $root '.build/native'
$priorFlags = $env:CARGO_ENCODED_RUSTFLAGS
$homePath = if ($env:CARGO_HOME) { $env:CARGO_HOME } else { Join-Path $HOME '.cargo' }
# A timestamp in the DLL would also invalidate the digest embedded in NHShelf.exe.
$flags = @("--remap-path-prefix=$root=/NHShelf","--remap-path-prefix=$homePath=/cargo",
           '-Ctarget-feature=+crt-static','-Clink-arg=/Brepro')
if ($priorFlags) { $flags += $priorFlags }
Push-Location $PSScriptRoot
try {
    $env:CARGO_ENCODED_RUSTFLAGS = $flags -join [char]31
    $argsForCargo = @('--locked','--release','--target','x86_64-pc-windows-msvc','--target-dir',$target)
    if ($Tests) {
        cargo test @argsForCargo
        if ($LASTEXITCODE) { throw 'Pixel decoder tests failed.' }
    }
    cargo build --manifest-path "$root/Core/Cargo.toml" @argsForCargo
    if ($LASTEXITCODE) { throw 'Shared core could not be built.' }
    cargo build @argsForCargo
    if ($LASTEXITCODE) { throw 'Pixel decoder could not be built.' }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    Copy-Item -LiteralPath (Join-Path $target 'x86_64-pc-windows-msvc/release/nhshelf_core.dll') -Destination $output -Force
    Copy-Item -LiteralPath (Join-Path $target 'x86_64-pc-windows-msvc/release/nhshelf_pixels.dll') -Destination $output -Force
} finally {
    $env:CARGO_ENCODED_RUSTFLAGS = $priorFlags
    Pop-Location
}
