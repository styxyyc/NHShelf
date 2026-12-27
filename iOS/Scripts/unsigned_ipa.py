"""Package a locally built, unsigned iOS archive. This is an input for signing, not an installable app."""
from pathlib import Path
from plistlib import loads
from zipfile import ZipFile, ZIP_DEFLATED
from hashlib import sha256
import stat
import subprocess
import sys
from icon_catalog import check_bundle, check_universal_assets

archive = Path(sys.argv[1]).resolve()
source = archive / "Products/Applications/NHShelf.app"
info = loads((source / "Info.plist").read_bytes())
app_id = info["CFBundleIdentifier"]
exe = info["CFBundleExecutable"]
version = info["CFBundleShortVersionString"]
build = info["CFBundleVersion"]
if info["CFBundleSupportedPlatforms"] != ["iPhoneOS"] or set(info["UIDeviceFamily"]) != {1, 2}:
    raise SystemExit("需要兼容 iPhone 和 iPad 的真机归档。")
if info["MinimumOSVersion"] not in ("27", "27.0", "27.0.0"):
    raise SystemExit("请检查最低系统版本。")
if any((source / name).exists() for name in ("embedded.mobileprovision", "_CodeSignature", "PlugIns", "NHShelf.debug.dylib")):
    raise SystemExit("归档含签名或调试内容，请改用正确的导出方式。")
if exe != "NHShelf" or not (source / "PrivacyInfo.xcprivacy").is_file() or not (source / "Assets.car").is_file():
    raise SystemExit("可执行程序、隐私清单或资源缺失。")
check_bundle(info)
check_universal_assets(source / "Assets.car")
if not info.get("NSPhotoLibraryAddUsageDescription"):
    raise SystemExit("缺少相册添加用途说明。")
for name in ("Shelf.png", "Tide-1.png", "Tide-2.png", "Tide-3.png"):
    if (source / name).read_bytes() != (Path("NHShelf/Resources") / name).read_bytes():
        raise SystemExit(f"演示原图被构建工具改写或缺失 {name}")
binary = source / exe
archs = subprocess.check_output(["xcrun", "lipo", "-archs", str(binary)], text=True).split()
platform = subprocess.check_output(["xcrun", "vtool", "-show-build", str(binary)], text=True).splitlines()
if archs != ["arm64"] or not any(line.strip() == "platform IOS" for line in platform):
    raise SystemExit("只接受原生 arm64 iOS 归档。")
ipa = archive.parent / f"NHshelf-{version}-{build}-unsigned.ipa"
payload = {}
for path in sorted(source.rglob("*")):
    if path.is_symlink():
        raise SystemExit("应用含符号链接，请改用 Xcode 导出。")
    if path.is_file() and path.name != ".DS_Store":
        payload["Payload/NHShelf.app/" + str(path.relative_to(source))] = path
with ZipFile(ipa, "x", compression=ZIP_DEFLATED) as package:
    for name, path in payload.items():
        package.write(path, name)
with ZipFile(ipa) as package:
    if package.testzip() is not None or set(payload) != set(package.namelist()):
        raise SystemExit("IPA 目录或校验码有误。")
    if not (package.getinfo("Payload/NHShelf.app/" + exe).external_attr >> 16) & stat.S_IXUSR:
        raise SystemExit("可执行权限丢失。")
    for name, path in payload.items():
        if package.read(name) != path.read_bytes():
            raise SystemExit(f"归档与 IPA 不匹配 {name}")
print(f"PASS  {app_id} · arm64 · iPhone 和 iPad · 27.0+ · {len(payload)} 个文件")
print("未签名的 IPA，仅供后续签名，不能直接安装。", ipa)
print("SHA-256", sha256(ipa.read_bytes()).hexdigest())
