#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p .build/modules .build/local
python3 Scripts/validate.py
python3 Scripts/fixtures.py
# Parse all iOS source branches. The macOS SDK cannot type-check UIKit or Liquid Glass.
app=(NHShelf/*.swift NHShelf/*/*.swift)
env -u SDKROOT "$(xcrun --find swift-frontend)" -parse -target arm64-apple-ios27.0 "${app[@]}" Tests/*.swift UITests/*.swift
compiler=(xcrun --sdk macosx swiftc -swift-version 6 -module-cache-path "$PWD/.build/modules" -strict-concurrency=complete)
"${compiler[@]}" -parse-as-library -DDEBUG -enable-testing -emit-module -emit-library -module-name NHShelf \
    -emit-module-path .build/local/NHShelf.swiftmodule -o .build/local/libNHShelf.dylib "${app[@]}"
"${compiler[@]}" -I .build/local -L .build/local -lNHShelf Tests/*.swift Scripts/CheckMain.swift -o .build/local/check
.build/local/check "$@"
echo "PASS  Mac 上可编译的共享模块与 SwiftUI，iOS 专属分支仅语法解析"
if [[ "${1:-}" == "--stress-reader" ]]; then
    "${compiler[@]}" -parse-as-library -I .build/local -L .build/local -lNHShelf Scripts/ReaderFling.swift -o .build/local/reader-fling
    .build/local/reader-fling
fi
if [[ " $* " == *" --stress-sync "* ]]; then
    "${compiler[@]}" -parse-as-library -I .build/local -L .build/local -lNHShelf Scripts/SyncPressure.swift -o .build/local/sync-pressure
    .build/local/sync-pressure
fi
if [[ "${1:-}" == "--public-metadata" || "${1:-}" == "--public-rankings" || "${1:-}" == "--public-tags" ]]; then
    "${compiler[@]}" -parse-as-library -I .build/local -L .build/local -lNHShelf Scripts/PublicProbe.swift -o .build/metadata-probe
    .build/metadata-probe "$1"
fi
