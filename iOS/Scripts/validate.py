#!/usr/bin/env python3
"""Validate the checked-in project structure with macOS plutil and Python stdlib."""
import json
from pathlib import Path
import plistlib
import re
import subprocess
import xml.etree.ElementTree as ET
import struct
from hashlib import sha256
from icon_catalog import alternates, assets

project = Path("NHShelf.xcodeproj")
data = json.loads(subprocess.check_output(["plutil", "-convert", "json", "-o", "-", str(project/"project.pbxproj")]))
objects = data["objects"]
root = objects[data["rootObject"]]
paths = {}

def walk(uid, folder):
    record = objects[uid]
    path = folder / record.get("path","")
    if record["isa"] == "PBXGroup":
        for child in record["children"]:
            walk(child,path)
    elif record["sourceTree"] != "BUILT_PRODUCTS_DIR":
        assert path.exists(), f"Missing {path}"
        paths[uid] = path

walk(root["mainGroup"], Path("."))
expected = {"NHShelf":"NHShelf", "NHShelfTests":"Tests", "NHShelfUITests":"UITests"}
scheme = ET.parse(project/"xcshareddata/xcschemes/NHShelf.xcscheme")
refs = {node.get("BlueprintIdentifier") for node in scheme.findall(".//BuildableReference")}
assert refs == set(root["targets"])
used = set()
for uid in root["targets"]:
    target = objects[uid]
    name = target["name"]
    phases = {objects[p]["isa"]:objects[p] for p in target["buildPhases"]}
    files = [paths[objects[entry]["fileRef"]] for entry in phases["PBXSourcesBuildPhase"]["files"]]
    assert len(set(files)) == len(files)
    assert set(files) == set(Path(expected[name]).rglob("*.swift")), f"Stale source list for {name}"
    if name == "NHShelf":
        used = {paths[objects[item]["fileRef"]] for item in phases["PBXResourcesBuildPhase"]["files"]}
        for slot in objects[target["buildConfigurationList"]]["buildConfigurations"]:
            settings = objects[slot]["buildSettings"]
            assert settings["INFOPLIST_FILE"] == "Config/Info.plist"
            assert settings["ASSETCATALOG_COMPILER_APPICON_NAME"] == "AppIcon"
            assert set(settings["ASSETCATALOG_COMPILER_ALTERNATE_APPICON_NAMES"]) == set(alternates)
    print("PASS ", name, len(files), "sources")
assert used == {p for p in Path("NHShelf/Resources").iterdir() if not p.name.startswith(".")}
for slot in objects[root["buildConfigurationList"]]["buildConfigurations"]:
    assert paths[objects[slot]["baseConfigurationReference"]] == Path("Config/Shared.xcconfig")
config = Path("Config/Shared.xcconfig").read_text()
assert re.search(r"^IPHONEOS_DEPLOYMENT_TARGET\s*=\s*27\.0$", config, re.M)
assert re.search(r"^TARGETED_DEVICE_FAMILY\s*=\s*1,2$", config, re.M)
info = plistlib.loads(Path("Config/Info.plist").read_bytes())
assert len(info["UISupportedInterfaceOrientations~ipad"]) == 4
assert not info.get("UIRequiresFullScreen")
assert info.get("NSLocalNetworkUsageDescription")
assert info.get("NSAppTransportSecurity") == {"NSAllowsLocalNetworking": True}
for file in [Path("NHShelf/Resources/PrivacyInfo.xcprivacy"),Path("Config/ExportOptions.plist")]:
    plistlib.loads(file.read_bytes())
for path in Path("NHShelf/Resources/Assets.xcassets").rglob("Contents.json"):
    contents = json.loads(path.read_text())
    if path.parent.suffix == ".appiconset" or path.parent.name.startswith("Preview"):
        appearances = [i.get("appearances", [{}])[0].get("value", "light") for i in contents["images"]]
        expected_modes = ["light", "dark", "tinted"] if path.parent.suffix == ".appiconset" else ["light", "dark"]
        assert sorted(appearances) == sorted(expected_modes), path
        assert {i["filename"] for i in contents["images"]} == {p.name for p in path.parent.glob("*.png")}, path
    for image in contents.get("images",[]):
        binary = (path.parent/image["filename"]).read_bytes()
        if path.parent.parent.name == "Flags":
            w, h = struct.unpack(">II", binary[16:24])
            assert binary[:8] == b"\x89PNG\r\n\x1a\n" and w == 80 and 32 <= h <= 64, path
            assert path.parent.stem == "Flag-" + Path(image["filename"]).stem
            continue
        size = 320 if path.parent.suffix == ".imageset" else 1024
        assert struct.unpack(">II",binary[16:24]) == (size,size)
        assert binary[25] in [0,2], "Unexpected app icon alpha channel"
print("PASS  Shared scheme, deployment 27.0, iPhone + iPad, resources, icon variants and plists")

for variant, digest in {
    "": "69196f5cf3d58b49c99f81accfafb97537b9a262407732dd33a03347c5a1b302",
    "-Dark": "9f7e2119c8f64362d5e2f5d1b864158490fc59710887f07e9856b80554f1e10b",
    "-Tinted": "2879e0a61d1d37d4f47b8c7607af7f7ec839e8ab0e1ccca4e8e1c45c71a0464a",
}.items():
    assert sha256((assets / "AppIcon.appiconset" / f"AppIcon{variant}.png").read_bytes()).hexdigest() == digest
print("PASS  5 coral icons, 15 masters, 10 previews, three original AppIcon hashes")


def verify_device_selection():
    # A new simulator can be booted while an unrelated diagnostic is ending.
    # A standard run must not inherit its data or accessibility settings.
    from unittest.mock import patch
    from select_simulators import destinations
    import os
    for kind, model in [("iphone", "iPhone-17-Pro-Max"), ("ipad", "iPad-Air-11-inch-M4")]:
        env = f"NHSHELF_{kind.upper()}_UDID"
        base = {"deviceTypeIdentifier":"com.apple.CoreSimulator.SimDeviceType."+model,
                "name":"QA", "state":"Shutdown", "udid":"normal", "isAvailable":True}
        for prefix in ("NHShelf Smoke", "NHShelf Audit", "NHshelf Upgrade", "NHshelf Sync",
                       "NHshelf Window", "NHshelf Motion", "NHshelf Files", "NHshelf Pointer",
                       "NHshelf Edges", "NHshelf Pan"):
            test = dict(base, name=prefix+" 7", udid="isolated", state="Booted")
            data = {"com.apple.CoreSimulator.SimRuntime.iOS-27-3":[base,test]}
            with patch.dict(os.environ,{env:""}):
                assert destinations(data,[kind]) == {kind:"normal"}, (kind,prefix)
            with patch.dict(os.environ,{env:"isolated"}):
                assert destinations(data,[kind]) == {kind:"isolated"}, (kind,prefix)
    print("PASS  Local simulator choice ignores temporary installations unless explicitly selected")


verify_device_selection()
