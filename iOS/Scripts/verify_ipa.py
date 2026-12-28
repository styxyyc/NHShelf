"""Inspect only an archive produced by the local Xcode export step."""
from pathlib import Path
from plistlib import load
import subprocess
import sys
from release_content import check_release_content
from icon_catalog import check_bundle
import tempfile

files = list(Path(sys.argv[1]).glob("*.ipa"))
if len(files) != 1:
    raise SystemExit("找不到唯一的 IPA 导出文件")
with tempfile.TemporaryDirectory() as tmp:
    subprocess.run(["/usr/bin/ditto", "-x", "-k", str(files[0]), tmp], check=True)
    app = Path(tmp) / "Payload/NHShelf.app"
    with (app / "Info.plist").open("rb") as handle:
        info = load(handle)
    check_bundle(info)
    check_release_content(app, info)
    version = tuple(map(int, info["MinimumOSVersion"].split(".")))
    if set(info["UIDeviceFamily"]) != {1, 2} or version[0] != 27 or any(version[1:]):
        raise SystemExit("设备系列或最低系统版本异常")
    if not (app / "embedded.mobileprovision").is_file():
        raise SystemExit("导出内容缺少开发描述文件")
    subprocess.run(["/usr/bin/codesign", "--verify", "--strict", "--deep", str(app)], check=True)
    print(f"IPA 已检查签名和设备系列，仍需在目标设备安装验证。文件位于 {files[0]}")
