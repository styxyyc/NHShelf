"""Derive Xcode and archive expectations from the Swift exporter's icon sets."""
from pathlib import Path
import json
import subprocess

assets = Path(__file__).resolve().parents[1] / "NHShelf/Resources/Assets.xcassets"
icons = {p.stem for p in assets.glob("*.appiconset")}
alternates = sorted(icons - {"AppIcon"})
previews = {p.stem[len("Preview"):] for p in assets.glob("Preview*.imageset")}
if icons != {"AppIcon", "SpineCoral", "TurnCoral", "StackCoral", "BoundCoral"} or previews != icons:
    raise SystemExit("需要 5 组珊瑚红图标及对应预览，请运行 Scripts/icons.sh")


def check_bundle(info):
    for key in ("CFBundleIcons", "CFBundleIcons~ipad"):
        group = info.get(key, {})
        if sorted(group.get("CFBundleAlternateIcons", {})) != alternates or not group.get("CFBundlePrimaryIcon"):
            raise SystemExit(f"{key} 图标不完整")


def check_universal_assets(path):
    records = json.loads(subprocess.check_output(["xcrun", "assetutil", "--info", str(path)]))
    expected = {(name, device, mode, 1024, 1024) for name in icons for device in ("phone", "pad")
                for mode in (None, "UIAppearanceDark", "ISAppearanceTintable")}
    expected.update(("Preview" + name, "universal", mode, 320, 320)
                    for name in icons for mode in (None, "UIAppearanceDark"))
    actual = [(r["Name"], r["Idiom"], r.get("Appearance"), r["PixelWidth"], r["PixelHeight"])
              for r in records if r.get("AssetType") == "Icon Image" or r.get("Name", "").startswith("Preview")]
    if len(actual) != len(expected) or set(actual) != expected:
        raise SystemExit(f"通用归档图标或预览不符，缺少 {expected - set(actual)}")
    print("PASS  5 组珊瑚红 iPhone 和 iPad 图标，浅色、深色、系统着色及 10 张预览")
