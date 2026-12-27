#!/bin/bash
# Build only with the installed Apple toolchain. No developer-account actions or uploads.
set -euo pipefail
cd "$(dirname "$0")/.."
action="${1:-doctor}"
if [[ -z "${DEVELOPER_DIR:-}" && -d /Applications/Xcode.app/Contents/Developer ]]; then
    export DEVELOPER_DIR=/Applications/Xcode.app/Contents/Developer
fi
printf 'macOS %s · %s\n' "$(sw_vers -productVersion)" "$(uname -m)"
if ! version=$(xcodebuild -version 2>/dev/null); then
    echo "尚未找到完整 Xcode。请安装 macOS 26.6 或以上及 Xcode 27，在 Xcode 中完成首次启动。"
    exit 2
fi
printf '%s\n' "$version"
sdk=$(xcrun --sdk iphoneos --show-sdk-version 2>/dev/null || true)
if [[ -z "$sdk" || "${sdk%%.*}" -lt 27 ]]; then
    echo "需要 iOS 27 或更高版本 SDK，当前为 ${sdk:-未安装}。"
    exit 2
fi
printf 'iOS SDK %s\n' "$sdk"
derived="$PWD/.build/DerivedData"
if [[ "$action" == "archive" || "$action" == "ipa" || "$action" == "unsigned" ]]; then
    derived="$PWD/.build/ArchiveDerivedData"
elif [[ "$action" == build || "$action" == run-* ]]; then
    # Keep runnable products separate from XCTest's hosted test plug-ins.
    derived="$PWD/.build/AppDerivedData"
fi
common=(-project NHShelf.xcodeproj -scheme NHShelf -derivedDataPath "$derived")
mkdir -p .build
case "$action" in
    doctor)
        xcodebuild -list -project NHShelf.xcodeproj
        echo 'iPhone 17 Pro Max · iPad Air 11 英寸（M4）'
        xcrun simctl list devices available --json | python3 -B Scripts/select_simulators.py test -
        ;;
    build)
        xcodebuild "${common[@]}" -configuration Debug -destination 'generic/platform=iOS Simulator' build
        xcodebuild "${common[@]}" -configuration Release -destination 'generic/platform=iOS' CODE_SIGNING_ALLOWED=NO build
        ;;
    run-iphone|run-ipad)
        family=${action#run-}
        target=$(xcrun simctl list devices available --json | python3 -B Scripts/select_simulators.py "$family" -)
        udid=${target#* }
        xcodebuild "${common[@]}" -configuration Debug -destination "platform=iOS Simulator,id=$udid" build
        app="$derived/Build/Products/Debug-iphonesimulator/NHShelf.app"
        bundle_id=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$app/Info.plist")
        xcrun simctl bootstatus "$udid" -b
        xcrun simctl install "$udid" "$app"
        xcrun simctl launch --terminate-running-process "$udid" "$bundle_id" -AppleLanguages '(zh-Hans)' -AppleLocale zh_CN
        # Xcode 27 presents an already booted simulator in Device Hub.
        open -b com.apple.dt.Devices "devices://device/open?id=$udid"
        ;;
    test|iphone|ipad)
        shift
        for flag in "$@"; do
            [[ "$flag" == -only-testing:* ]] || { echo "仅支持 -only-testing: 选择测试"; exit 64; }
        done
        exec python3 -B Scripts/run_tests.py "$action" "${common[@]}" "$@"
        ;;
    unsigned)
        destination="$PWD/.build/Unsigned-$(date +%Y%m%d-%H%M%S)-$$"
        mkdir -p "$destination"
        xcodebuild "${common[@]}" -configuration Release -destination 'generic/platform=iOS' \
            -archivePath "$destination/NHShelf.xcarchive" CODE_SIGNING_ALLOWED=NO archive
        python3 Scripts/unsigned_ipa.py "$destination/NHShelf.xcarchive"
        ;;
    archive|ipa)
        # Explicit opt-in. A real Team and local signing identities are required.
        settings=$(xcodebuild "${common[@]}" -configuration Release -destination 'generic/platform=iOS' -showBuildSettings)
        if ! grep -Eq '^[[:space:]]*DEVELOPMENT_TEAM = [A-Za-z0-9]+' <<< "$settings"; then
            echo "请先在 Xcode 的 Signing & Capabilities 中选择 Team，设置唯一 Bundle Identifier，并在真机运行一次。"
            exit 3
        fi
        destination="$PWD/.build/Release-$(date +%Y%m%d-%H%M%S)-$$"
        mkdir -p "$destination"
        xcodebuild "${common[@]}" -configuration Release -destination 'generic/platform=iOS' \
            -archivePath "$destination/NHShelf.xcarchive" archive
        echo "归档目录 $destination"
        if [[ "$action" == ipa ]]; then
            xcodebuild -exportArchive -archivePath "$destination/NHShelf.xcarchive" \
                -exportOptionsPlist Config/ExportOptions.plist -exportPath "$destination/Export"
            python3 Scripts/verify_ipa.py "$destination/Export"
        fi
        ;;
    *)
        echo "用法  Scripts/xcode.sh doctor | build | run-iphone | run-ipad | test | iphone | ipad | unsigned | archive | ipa"
        exit 64
        ;;
esac
