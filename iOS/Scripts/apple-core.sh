#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../../Core"
export CARGO_TARGET_DIR="$PWD/target"
cargo build --locked --release --target aarch64-apple-ios --target aarch64-apple-ios-sim
mkdir -p target/apple
for target in aarch64-apple-ios aarch64-apple-ios-sim; do
    ln -sf libnhshelf_core.a "target/$target/release/libnhshelf_apple.a"
done
cp nhshelf.h target/apple/
printf 'module NHShelfRust { header "nhshelf.h" link "nhshelf_apple" export * }\n' > target/apple/module.modulemap
version=$(sed -n 's/^version = "\(.*\)"/\1/p' Cargo.toml | head -1)
printf '#define NHSHELF_CORE_VERSION "%s"\n' "$version" >> target/apple/nhshelf.h
cat > target/apple/Core.xcconfig <<'CONFIG'
OTHER_SWIFT_FLAGS = $(inherited) -D NHSHELF_DISCOVERY
SWIFT_INCLUDE_PATHS = $(inherited) "$(SRCROOT)/../Core/target/apple"
LIBRARY_SEARCH_PATHS[sdk=iphoneos*] = $(inherited) "$(SRCROOT)/../Core/target/aarch64-apple-ios/release"
LIBRARY_SEARCH_PATHS[sdk=iphonesimulator*] = $(inherited) "$(SRCROOT)/../Core/target/aarch64-apple-ios-sim/release"
CONFIG
