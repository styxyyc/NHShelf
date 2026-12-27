#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir -p .build/modules
xcrun --sdk macosx swiftc -parse-as-library -module-cache-path "$PWD/.build/modules" \
    NHShelf/Core/ApplicationIcon.swift Scripts/AlternateIcons.swift -o "$tmp/icons"
"$tmp/icons"
