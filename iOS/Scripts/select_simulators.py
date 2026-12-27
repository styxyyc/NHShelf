"""Limit local runs, tests and exported captures to the two supported layouts."""
import json
import os
import re
import sys

TITLES = {"iphone": "iPhone 17 Pro Max", "ipad": "iPad Air 11 英寸（M4）"}
# These are owned by the individual isolated launch, upgrade and system
# interaction scripts, even when a device is already booted.
ISOLATED = tuple("nhshelf " + purpose + " " for purpose in
                 ("audit", "smoke", "upgrade", "sync", "window", "motion", "files", "pointer", "edges", "pan"))


def family_for(model):
    """Prefer the CoreSimulator identifier over a user-editable device name."""
    if model in ("com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro-Max", "iPhone 17 Pro Max"):
        return "iphone"
    if re.fullmatch(r"(?:com\.apple\.CoreSimulator\.SimDeviceType\.iPad-Air-11-inch-M4|iPad Air 11-inch \(M4\))", model):
        return "ipad"
    return None


def destinations(runtimes, families):
    available = {}
    for runtime, devices in runtimes.items():
        match = re.search(r"(?:iOS|iPadOS)-(\d+(?:-\d+)*)$", runtime)
        if not match:
            continue
        version = tuple(map(int, match[1].split("-")))
        if version[0] < 27:
            continue
        for device in devices:
            model = device.get("deviceTypeIdentifier") or device["name"]
            family = family_for(model)
            if family not in families or not device.get("isAvailable", False):
                continue
            expected = os.environ.get(f"NHSHELF_{family.upper()}_UDID", "").strip()
            if not expected and device.get("name", "").casefold().startswith(ISOLATED):
                continue
            if expected and device["udid"].lower() != expected.lower():
                continue
            rank = (version, device.get("state") == "Booted")
            available.setdefault(family, []).append((rank, device["udid"]))
    selected = {}
    for family in families:
        if family not in available:
            sys.exit(f"未找到可用的 {TITLES[family]} 模拟器。请检查 Xcode 中的 27+ 运行时、机型和指定的 UDID。")
        selected[family] = max(available[family])[1]
    return selected


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in ("test", *TITLES):
        sys.exit("用法：select_simulators.py test|iphone|ipad devices.json")
    requested = list(TITLES) if sys.argv[1] == "test" else [sys.argv[1]]
    with (sys.stdin if sys.argv[2] == "-" else open(sys.argv[2], encoding="utf-8")) as handle:
        selected = destinations(json.load(handle)["devices"], requested)
    for family, udid in selected.items():
        print(family, udid)
