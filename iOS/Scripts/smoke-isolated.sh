#!/bin/bash
# Only for a clean install when reusing a device could change existing data.
set -euo pipefail
cd "$(dirname "$0")/.."
app="$PWD/.build/AppDerivedData/Build/Products/Debug-iphonesimulator/NHShelf.app"
bundle=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$app/Info.plist")
runtime=$(xcrun simctl list runtimes -j | python3 -c '
import json,sys
print(max((r for r in json.load(sys.stdin)["runtimes"] if r["isAvailable"]
           and r["identifier"].split(".")[-1].startswith("iOS-")
           and int(r["version"].split(".")[0])>=27),
          key=lambda r:tuple(map(int,r["version"].split("."))))["identifier"])')
udid=""
cleanup() {
    if [[ -n "$udid" ]]; then
        xcrun simctl shutdown "$udid" || true
        xcrun simctl delete "$udid" || { echo "请检查临时设备 $udid" >&2; exit 1; }
    fi
}
trap cleanup EXIT
trap 'exit 130' INT TERM HUP
udid=$(xcrun simctl create "NHShelf Smoke $$" com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro-Max "$runtime")
echo "本轮临时设备 $udid"
xcrun simctl bootstatus "$udid" -b
xcrun simctl install "$udid" "$app"
launch=$(xcrun simctl launch "$udid" "$bundle")
echo "$launch"
sleep 5
ps -p "${launch##* }" -o comm= | grep -F "/$udid/" | grep -F '/NHShelf.app/NHShelf'
