#!/bin/bash
# No access to a live catalog or a user's library. Only an explicitly provided
# synthetic cases file is read. Offline outputs may never overwrite a reference.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build/modules .build/study
compiler=(xcrun --sdk macosx swiftc -O -whole-module-optimization -swift-version 6 -parse-as-library -module-cache-path "$PWD/.build/modules")
core=(NHShelf/Core/{AppOptions,FeedbackEvent,Models,Language,Reading,Glossary,PageTextLayout,LocalSources,FileIdentity,Collections,Versions,ShelfMemory,Library,Exploration,Recommendations,RecommendationProfile,RecommendationRanker}.swift)
case "$#" in
  0)
    "${compiler[@]}" "${core[@]}" Scripts/RecommendationStress.swift -o .build/study/pressure
    .build/study/pressure
    ;;
  1)
    [[ $1 == parity ]] || exit 2
    tmp=$(mktemp -d "$PWD/.build/study/parity.XXXXXX")
    trap 'rm -rf "$tmp"' EXIT
    check() {
        xcrun --sdk macosx swiftc -swift-version 6 -parse-as-library -module-cache-path "$PWD/.build/modules" \
            "${core[@]}" Scripts/DiscoveryParity.swift "$@" -o "$tmp/check"
        "$tmp/check" > "$tmp/output.json"
        diff -u Tests/DiscoveryParity.json "$tmp/output.json"
    }
    check
    (cd ../Core && cargo rustc --offline --locked --lib --crate-type cdylib)
    cp ../Core/nhshelf.h "$tmp/"
    version=$(sed -n 's/^version = "\(.*\)"/\1/p' ../Core/Cargo.toml | head -1)
    printf '#define NHSHELF_CORE_VERSION "%s"\n' "$version" >> "$tmp/nhshelf.h"
    echo 'module NHShelfRust { header "nhshelf.h" export * }' > "$tmp/module.modulemap"
    check NHShelf/Core/AppleCore.swift -D NHSHELF_DISCOVERY -D DISCOVERY_PARITY -I "$tmp" \
        -L ../Core/target/debug -lnhshelf_core -Xlinker -rpath -Xlinker "$PWD/../Core/target/debug"
    echo "PASS Swift and nh_discovery match the Apple baseline"
    ;;
  2)
    "${compiler[@]}" "${core[@]}" Scripts/RecommendationStudy.swift -o .build/study/top
    .build/study/top "$1" "$2"
    ;;
  *)
    echo "Usage: Scripts/study.sh [parity | path/to/cases.json path/to/new-results.json]" >&2
    exit 2
    ;;
esac
