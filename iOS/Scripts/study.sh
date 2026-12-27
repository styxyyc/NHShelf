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
  2)
    "${compiler[@]}" "${core[@]}" Scripts/RecommendationStudy.swift -o .build/study/top
    .build/study/top "$1" "$2"
    ;;
  *)
    echo "Usage: Scripts/study.sh [path/to/cases.json path/to/new-results.json]" >&2
    exit 2
    ;;
esac
