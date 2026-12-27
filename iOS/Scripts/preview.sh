#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
output="${1:-Docs/Previews}"
mkdir -p .build/modules "$output"
xcrun --sdk macosx swiftc -swift-version 6 -module-cache-path .build/modules NHShelf/*.swift NHShelf/*/*.swift Scripts/Preview.swift -o .build/preview
.build/preview "$output"
