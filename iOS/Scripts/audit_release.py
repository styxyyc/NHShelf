#!/usr/bin/env python3
"""Audit a local unsigned NHshelf handoff. Rebuild only byte-verified project files."""
from argparse import ArgumentParser
from hashlib import sha256
from pathlib import Path, PurePosixPath
import json
import os
import plistlib
import re
import shutil
import stat
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from urllib.parse import unquote, urlsplit
from screen_labels import names, pad_only
from select_simulators import family_for
from test_inventory import declared_cases, verified_cases
from icon_catalog import check_bundle, check_universal_assets

ROOT = Path(__file__).resolve().parents[1]
CONFIG = (ROOT/"Config/Shared.xcconfig").read_text()


def setting(key):
    match, = re.findall(rf"^{key}\s*=\s*(\S+)\s*$",CONFIG,re.M)
    return match


VERSION = setting("MARKETING_VERSION")
BUILD = setting("CURRENT_PROJECT_VERSION")
BUNDLE = setting("NHSHELF_BUNDLE_ID")
MINIMUM = setting("IPHONEOS_DEPLOYMENT_TARGET")
NAME = f"NHshelf-{VERSION}-{BUILD}-unsigned.ipa"
ZIP = "NHshelf-iOS27-源码.zip"


def require(condition, name):
    if not condition:
        raise SystemExit(f"核验未通过 · {name}")


def digest(file):
    return sha256(file.read_bytes()).hexdigest()


def members(package, parent):
    files = set()
    for info in package.infolist():
        path = PurePosixPath(info.filename)
        require(str(path) == info.filename and "\\" not in info.filename and
                not path.is_absolute() and path.is_relative_to(parent) and
                not any(part in {".",".."} for part in path.parts) and not info.is_dir()
                and not stat.S_ISLNK(info.external_attr>>16) and not info.flag_bits & 1
                and info.filename not in files, "压缩包结构")
        files.add(info.filename)
    require(package.testzip() is None,"压缩包 CRC")
    return files


def extract(package, folder):
    # The shell entry points in a complete source zip must stay executable.
    for item in package.infolist():
        target = Path(package.extract(item,folder))
        target.chmod(0o755 if item.external_attr >> 16 & 0o111 else 0o644)


def expected_sources():
    known = {".gitignore","AGENTS.md","README.md","README.en.md","Config/Info.plist","Config/Shared.xcconfig",
             "Config/ExportOptions.plist","NHShelf.xcodeproj/project.pbxproj",
             "NHShelf.xcodeproj/xcshareddata/xcschemes/NHShelf.xcscheme"}
    for folder in ("NHShelf","Scripts","Tests","UITests","Docs"):
        for path in (ROOT/folder).rglob("*"):
            relative = path.relative_to(ROOT)
            if not path.is_file() or any(p.startswith(".") or p=="__pycache__" for p in relative.parts):
                continue
            if path.suffix in {".swift",".py",".sh",".png",".md",".xcprivacy"} or path.name=="Contents.json":
                known.add(str(relative))
    return known


def sources(file, temp, build):
    project = temp/"NHShelf-iOS"
    with ZipFile(file) as src:
        names = members(src,project.name)
        required = {project.name+"/"+s for s in expected_sources()}
        require(names==required,"源码、资源、测试、配置与白名单文件集合")
        for name in names:
            path = ROOT/PurePosixPath(name).relative_to(project.name)
            require(path.resolve().is_relative_to(ROOT) and path.is_file() and not path.is_symlink()
                    and src.read(name) == path.read_bytes(), name)
            if path.suffix==".sh":
                require(src.getinfo(name).external_attr >> 16 & 0o111, "脚本权限 "+path.name)
        print(f"PASS  源码包 {len(names)} 项，含工程、共享方案、测试、脚本、资源、使用说明。所有文件与主工程逐字节一致，无本机签名配置与构建缓存",flush=True)
        if build:
            extract(src,temp)
    if build:
        require(shutil.disk_usage(temp).free > 5*1024**3, "隔离构建空间")
        def run(label, cmd):
            log = temp/"build.log"
            with log.open("w") as output:
                result = subprocess.run(cmd,cwd=project,stdout=output,stderr=subprocess.STDOUT,
                                        env=dict(os.environ,PYTHONDONTWRITEBYTECODE="1"))
            if result.returncode:
                contents = log.read_text(errors="replace").splitlines()
                errors = [line for line in contents if "error:" in line or "FAILED" in line]
                for line in (errors or contents)[-12:]:
                    print(line.replace(str(temp),"<隔离构建>")[:280])
            require(result.returncode==0, label)
            print("PASS  解压源码 · "+label,flush=True)
        run("工程与资源检查",["python3","-B","Scripts/validate.py"])
        run("独立编译模拟器与真机应用",["Scripts/xcode.sh","build"])
        run("独立编译应用内测试和 UI 测试",["xcodebuild","-quiet","-jobs","2","-project","NHShelf.xcodeproj",
            "-scheme","NHShelf","-configuration","Debug","-derivedDataPath",str(project/".build/AppDerivedData"),
            "-destination","generic/platform=iOS Simulator","build-for-testing"])
        released = project/".build/AppDerivedData/Build/Products/Release-iphoneos/NHShelf.app"
        metadata(released)
        print("PASS  重建产品版本和图标一致，未连接开发者账号",flush=True)


def metadata(app):
    info = plistlib.loads((app/"Info.plist").read_bytes())
    require(info["CFBundleShortVersionString"]==VERSION and info["CFBundleVersion"]==BUILD and
            info["CFBundleIdentifier"]==BUNDLE and info["CFBundleExecutable"]=="NHShelf",
            "版本与标识")
    require(info["CFBundleSupportedPlatforms"]==["iPhoneOS"] and
            sorted(info["UIDeviceFamily"])==[1,2] and info["MinimumOSVersion"]==MINIMUM,
            "iOS 和 iPadOS 版本与设备类别")
    for key in ["NSFaceIDUsageDescription","NSPhotoLibraryAddUsageDescription","CFBundleDocumentTypes"]:
        require(info.get(key),key)
    for group in ("UISupportedInterfaceOrientations","UISupportedInterfaceOrientations~ipad"):
        require({"UIInterfaceOrientationPortrait","UIInterfaceOrientationLandscapeLeft",
                 "UIInterfaceOrientationLandscapeRight"}.issubset(info[group]),group)
    check_bundle(info)
    check_universal_assets(app/"Assets.car")
    return info


def check_public_payload(name, data):
    # Unstripped build products can include the developer's absolute paths.
    # Only check the deliverable archive, never dSYMs kept on the host.
    markers = ("/Users/", "/Volumes/", "/private/var/", "/var/folders/",
               "/var/mobile/", "PRIVATE KEY-----", "Config/Local.xcconfig")
    for marker in markers:
        require(marker.encode() not in data and marker.encode("utf-16le") not in data,
                "安装包包含本机路径或签名材料 · "+name)


def ipa(file,temp):
    app = temp/"Payload/NHShelf.app"
    with ZipFile(file) as bundle:
        names = members(bundle,"Payload/NHShelf.app")
        require(bundle.getinfo("Payload/NHShelf.app/NHShelf").external_attr >> 16 & stat.S_IXUSR,
                "可执行权限")
        extract(bundle,temp)
    for name in sorted(names):
        check_public_payload(name, (temp/name).read_bytes())
    print("PASS  IPA 逐项检查构建路径、私钥标记和本地签名配置")
    binary = app/"NHShelf"
    info = metadata(app)
    resources = ROOT/"NHShelf/Resources"
    expected = {"AppIcon60x60@2x.png","AppIcon76x76@2x~ipad.png","Assets.car","Info.plist","NHShelf",
                "PkgInfo","PrivacyInfo.xcprivacy"}|{p.name for p in resources.glob("*.png")}
    require(names=={"Payload/NHShelf.app/"+name for name in expected},"应用文件异常，需检查构建产物")
    for path in resources.glob("*.png"):
        require(digest(path)==digest(app/path.name),path.name)
    privacy = "PrivacyInfo.xcprivacy"
    require(plistlib.loads((resources/privacy).read_bytes())==plistlib.loads((app/privacy).read_bytes()),privacy)
    arch = subprocess.check_output(["xcrun","lipo","-archs",binary],text=True).split()
    detail = subprocess.check_output(["xcrun","vtool","-show-build",binary],text=True).split()
    require(arch==["arm64"] and detail[detail.index("platform")+1]=="IOS" and
            detail[detail.index("minos")+1]==MINIMUM,"Mach-O")
    signed = subprocess.run(["/usr/bin/codesign","-d","--verbose=2",app],text=True,capture_output=True,
                            env=dict(os.environ,LC_ALL="C"))
    require(signed.returncode!=0 and "not signed at all" in signed.stderr and
            "LC_CODE_SIGNATURE" not in subprocess.check_output(["xcrun","otool","-l",binary],text=True),
            "预期为未签名真机包")
    data = binary.read_bytes()
    require(all(tag not in data for tag in (b"-ResetTestShelf",b"-TestHundred",b"-TestVeryLongPreview",b"probe-meter",
            b"NH_RESPONSE",b"NH-Pan-Trace.json",b"NH_PAN_PASS",b"NH_EDGE ",b"NH_SWITCH ",b"NH_CONTROL ",
            b"NH_PROMPT ",b"NH_AX_ISSUE ",b"testAuditReadingPath",
            b"NHShelfUITests",b"testProfileJapanese",b"-TestLargeShelf",b"-TestLongExploreTags")),"含调试入口")
    print(f"PASS  {VERSION} ({BUILD}) · {BUNDLE} · {arch[0]} · {info['DTSDKName']} · iOS / iPadOS {MINIMUM}+")
    print(f"PASS  IPA {len(names)} 项，CRC、二进制权限、双向横屏与竖屏、5 款图标的两类设备和三种外观、预览资源、隐私清单、4 张原图均通过")
    print("PASS  未签名，无证书描述文件、代码签名、测试插件和性能测量入口。不能直接安装")


def profile_links(folder):
    # Hash navigation in the local gallery needs the exact device AND
    # topic. A mistyped link otherwise silently opens the first screen.
    page = (folder/"画面对照.html").read_text()
    data, = re.findall(r"^const data=(\{.*\});$",page,re.M)
    groups = json.loads(data)
    require(set(groups)=={"iphone","ipad"},"导航对照设备")
    topics = set()
    for device,rows in groups.items():
        require(rows and rows[0]["id"]=="home","导航对照首页")
        for row in rows:
            key = device+"-"+row["id"]
            require(key not in topics and re.fullmatch("[a-z0-9-]+",key) and
                    row["title"] and row["note"] and len(row["images"]) in {2,3},key)
            topics.add(key)
            for label,name in row["images"]:
                path = (folder/name).resolve()
                require(label and path.is_relative_to(folder) and path.is_file() and path.suffix==".png",name)
    return topics


def local_reports(root):
    gallery = root/"验证/导航与动画"
    topics = profile_links(gallery)
    links = 0
    for path in root.rglob("*"):
        if not path.is_file() or path.name==".DS_Store":
            continue
        require(path.suffix in {".md",".txt",".html",".json",".png",".zip",".ipa"}, path.name)
        if path.suffix not in {".md",".txt",".html",".json"}:
            continue
        text = path.read_text()
        require(not any(mark in text for mark in ("/Users/","/private/var/","/var/mobile/","file:///",
                                                   "<!-- IOS_TABLE -->","-----BEGIN PRIVATE KEY-----")),
                f"{path.name} 中的本机路径或未完成内容")
        if path.suffix==".json":
            json.loads(text)
        if path.suffix!=".md":
            continue
        require(not re.search(r"@[A-Z][A-Z_0-9]+@",text), f"{path.name} 中有未填的验收记录")
        for target in re.findall(r"\]\(([^)\n]+)\)",text):
            if target.startswith("https://"):
                continue
            ref = urlsplit(target)
            require(not ref.scheme and not ref.netloc and not ref.query and ref.path,target)
            name = (path.parent/unquote(ref.path)).resolve()
            require(name.is_relative_to(root) and (name.is_file() or name == root/"SHA256SUMS.txt"),target)
            if ref.fragment and name.name=="实测截图.html":
                mode, divider, slug = ref.fragment.partition("-vs-")
                require(slug in names.values() if divider else ref.fragment in names.values(),target)
                if divider:
                    family = {"iphone":"iPhone","ipad":"iPad"}.get(mode)
                    require(family and (root/"对照"/f"{family}-{slug}.png").is_file(),target)
            if ref.fragment and name.name=="画面对照.html":
                require(name.parent==gallery and ref.fragment in topics,target)
            if ref.fragment and name.name=="漫画翻译对照.html":
                require(re.fullmatch(r"(?:iphone|ipad)-(?:D[1-7]|H[1-5])",ref.fragment),target)
            links += 1
    print(f"PASS  交付说明的 {links} 个本机链接、JSON 解析、文件类型和本机路径检查")


def original_screens(root):
    """The ten reference images are exact copies of the accepted 1.4 captures."""
    rows = (root/"验证/原版截图摘要.txt").read_text().splitlines()
    expected = {f"对照/{device}-{slug}.png" for device in ("iPhone","iPad")
                for slug in ("Discover","Detail-Compact","Explore-Controls","Favorites","Reader")}
    numbers = {file:checksum for checksum,file in (row.split("  ",1) for row in rows)}
    require(set(numbers)==expected and len(rows)==len(expected),"原版对照清单")
    require({str(f.relative_to(root)) for f in (root/"对照").glob("*.png")}==expected,"对照截图范围")
    baseline = root.parent/"1.4.0-5"
    checks = {}
    if (baseline/"SHA256SUMS.txt").is_file():
        checks = {k:v for v,k in (s.split("  ",1) for s in (baseline/"SHA256SUMS.txt").read_text().splitlines())}
    for file, checksum in numbers.items():
        require(digest(root/file)==checksum,file)
        if checks:
            original = "Simulator/"+Path(file).name
            require(checks.get(original)==checksum and digest(baseline/original)==checksum,original)
    print("PASS  10 张 1.4.0 原图及逐张 SHA-256" + ("，与历史包和历史清单一致" if checks else "，仅核对本次附带摘要"))


def reports(root, *, include_retests=False):
    original_screens(root)
    groups = json.loads((root/"Simulator/results.json").read_text())
    require(len(groups)==2,"模拟器结果")
    identities = {family_for(item["device"]["modelName"]) for item in groups}
    require(identities=={"iphone","ipad"},"设备型号")
    expected = declared_cases(ROOT)
    pictures = set()
    count = 0
    retries = 0
    for item in groups:
        tests = verified_cases(item, expected, include_retests=include_retests)
        retries += item["failedTests"]
        require(set(tests)==expected and len(tests)==item["totalTestCount"] and
                all(r["result"]=="Passed" and r["seconds"]>=0 for r in tests.values()),"测试方法逐项核验")
        family = "iPhone" if family_for(item["device"]["modelName"])=="iphone" else "iPad"
        labels = set(names) - (pad_only if family=="iPhone" else set())
        require({family+"-"+names[label]+".png" for label in labels} == set(item["screenshots"]),family+" 截图清单")
        for filename,details in item["screenshots"].items():
            pictures.add(filename)
            require(filename == family+"-"+names[details["label"]]+".png" and
                    min(details["width"],details["height"])>0,filename)
            require(Path(filename).name==filename and digest(root/"Simulator"/filename)==details["sha256"],filename)
        count += len(tests)
    require({p.name for p in (root/"Simulator").glob("*.png")}==pictures,"附加截图")
    for name in ("漫画翻译对照.html","实测截图.html","验收.md","逐项验收.md","翻译专项.md",
                 "变更说明.md","安装与升级.md","响应对照.md","回归明细.md","系统实测.md","界面对照.md"):
        require((root/name).is_file() and (root/name).stat().st_size>500,name)
    print(f"PASS  两台模拟器各 {len(expected)} 项，完整轮通过 {count-retries}，失败 {retries}，跳过 0，"
          f"复测通过 {retries}。最终 {count} 项都有通过记录，截图逐张核对 {len(pictures)} 张")
    local_reports(root)


def sums(root,write):
    output = root/"SHA256SUMS.txt"
    files = {}
    for path in sorted(root.rglob("*")):
        require(not path.is_symlink(),"交付中不允许符号链接")
        if path.is_file() and path!=output and path.name!=".DS_Store":
            name = str(path.relative_to(root))
            require(not set("\n\r\\").intersection(name),name)
            files[name] = digest(path)
    if write:
        with output.open("x",encoding="utf-8") as stream:
            for name,checksum in files.items():
                stream.write(f"{checksum}  {name}\n")
    if output.exists():
        rows = output.read_text().splitlines()
        entries = {path:checksum for checksum,path in (line.split("  ",1) for line in rows)}
        require(files==entries and len(rows)==len(entries),"SHA-256 或文件列表有变动")
        print(f"PASS  SHA-256 逐项核对 {len(files)} 项")


def main():
    p = ArgumentParser(description=__doc__)
    p.add_argument("release",type=Path)
    p.add_argument("--rebuild",action="store_true",help="compile a verified extraction in a temporary folder")
    p.add_argument("--reports",action="store_true",help="check the test reports, screen captures and handoff documents")
    p.add_argument("--include-retests",action="store_true",
                   help="verify full results plus one subsequent passing run of exactly the failed methods")
    p.add_argument("--write-sums",action="store_true",help="create a new checksum file after verification")
    args = p.parse_args()
    root = args.release.resolve()
    require(root.is_dir() and root.name==f"{VERSION}-{BUILD}","版本目录")
    require(list(root.glob("*.ipa"))==[root/NAME] and list(root.glob("*.zip"))==[root/ZIP],
            "交付目录应包含唯一一份未签名 IPA 和源码 ZIP")
    with TemporaryDirectory(prefix="NHRelease-") as work:
        ipa(root/NAME,Path(work))
        sources(root/ZIP,Path(work),args.rebuild)
    for name in (NAME,ZIP):
        print("SHA-256",digest(root/name),name)
    if args.reports or args.write_sums:
        reports(root, include_retests=args.include_retests)
    sums(root,args.write_sums)


if __name__=="__main__":
    main()

