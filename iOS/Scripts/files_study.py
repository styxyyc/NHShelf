"""Exercise system Files or accessibility settings on fresh iOS installations."""
from argparse import ArgumentParser
import base64
from contextlib import nullcontext
from hashlib import sha256
import json
from pathlib import Path
import plistlib
import shutil
import signal
import subprocess
import sys
import time
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED

from bridge_sync import GUARD, ROOT, TARGETS, checked, device, exclusive, require, stop

SOURCE = "dev.nhshelf.fixtures.documents"
TEST = "-only-testing:NHShelfUITests/NHShelfUITests/testSystemFolderPicker"
MOTION = "-only-testing:NHShelfUITests/NHShelfUITests/testSystemReduceMotion"
MOTION_SCREENS = {f"Motion-{scene}":scene for scene in ("Continue","Preview","Reader","Explore","Profile",
                                                      "TouchSearch","TouchRead","TouchSettings","TouchReturn")}
STEPS = ["copyCBZ","copyZIP","NH-CBZ","folder","menu","NH-ZIP"]
CAPTURES = {"大字文件入口":"Actions-AX", "大字文件末项":"Actions-End", "系统文件入口":"Actions",
            "兼容单本选择":"Copy", "系统目录选择":"Folder", "目录打开后":"Opened", "兼容导入完成":"Imported"}


def build_source(work):
    # Never edit an existing installation or an archive of the actual reader.
    app = work/"TestDocuments.app"
    app.mkdir()
    info = {"CFBundleIdentifier":SOURCE,"CFBundleExecutable":"TestDocuments","CFBundlePackageType":"APPL",
            "CFBundleName":"NH-Folder-Test-1","CFBundleDisplayName":"NH-Folder-Test-1",
            "CFBundleInfoDictionaryVersion":"6.0","CFBundleVersion":"1","CFBundleShortVersionString":"1.0",
            "MinimumOSVersion":"27.0","LSRequiresIPhoneOS":True,"UIDeviceFamily":[1,2],
            "CFBundleSupportedPlatforms":["iPhoneSimulator"],"UIFileSharingEnabled":True,
            "LSSupportsOpeningDocumentsInPlace":True,"UILaunchScreen":{},
            "UIApplicationSceneManifest":{"UIApplicationSupportsMultipleScenes":False,"UISceneConfigurations":{}},
            "UISupportedInterfaceOrientations":["UIInterfaceOrientation"+name for name in
                                                ("Portrait","LandscapeLeft","LandscapeRight","PortraitUpsideDown")]}
    (app/"Info.plist").write_bytes(plistlib.dumps(info))
    for name, pages in [("NH-CBZ.cbz",[1,2]),("NH-ZIP.zip",[2,3])]:
        with ZipFile(app/name,"x",ZIP_DEFLATED) as archive:
            for j,index in enumerate(pages,1):
                archive.write(ROOT/f"NHShelf/Resources/Tide-{index}.png",f"{j:02}.png")
    sdk = subprocess.check_output(["xcrun","--sdk","iphonesimulator","--show-sdk-path"],text=True).strip()
    subprocess.run(["xcrun","--sdk","iphonesimulator","swiftc","-sdk",sdk,"-swift-version","6",
                    "-target","arm64-apple-ios27.0-simulator","-parse-as-library","-module-cache-path",str(work/"modules"),
                    str(ROOT/"Scripts/TestDocuments.swift"),"-o",str(app/"TestDocuments")], check=True)
    subprocess.run(["codesign","--sign","-","--timestamp=none",str(app)],check=True)
    return app


def verify_source(udid, app):
    root = Path(checked("get_app_container",udid,SOURCE,"data")).resolve(strict=True)
    require(udid in root.parts, "fixture installation mismatch")
    for name in ("NH-CBZ.cbz","NH-ZIP.zip"):
        item = root/"Documents"/name
        require(item.is_file() and item.resolve().is_relative_to(root) and not item.is_symlink(),"missing fixture file")
        require(sha256(item.read_bytes()).digest()==sha256((app/name).read_bytes()).digest(),"external file changed")


def start_source(udid, app):
    checked("bootstatus",udid,"-b")
    checked("install",udid,str(app))
    checked("launch",udid,SOURCE)
    time.sleep(4)
    verify_source(udid,app)
    checked("terminate",udid,SOURCE)
    print("PASS  外部应用已在自己的文稿目录提供合成 CBZ 和 ZIP，逐份校验通过",flush=True)


def fixture_folder(udid):
    # Only called inside this script's disposable-device context. Obtain
    # the simulated On My Device folder from simctl, never a host location.
    groups = checked("get_app_container",udid,"com.apple.DocumentsApp","groups")
    locations = [row.split(None,1)[1] for row in groups.splitlines()
                 if row.split() and row.split()[0]=="group.com.apple.FileProvider.LocalStorage"]
    require(len(locations)==1,"Files group not available")
    container = Path(locations[0]).resolve(strict=True)
    require(udid in container.parts and container.parent.parts[-2:]==("Shared","AppGroup"),"fixture group mismatch")
    root = container/"File Provider Storage"
    require(root.is_dir() and not root.is_symlink(),"local Files directory not ready")
    return root/"NH-Folder-Test-2"


def stage_files(udid, app):
    # Keep a separate, plain Files folder. The simulated picker may direct a
    # shared application container back to the root instead of its contents.
    verify_source(udid,app)
    checked("launch",udid,"com.apple.DocumentsApp")
    try:
        until = time.monotonic()+20
        while True:
            try:
                dest = fixture_folder(udid)
                break
            except RuntimeError:
                if time.monotonic() >= until:
                    raise
                time.sleep(0.5)
    finally:
        checked("terminate",udid,"com.apple.DocumentsApp")
    dest.mkdir()
    for name in ("NH-CBZ.cbz","NH-ZIP.zip"):
        with (dest/name).open("xb") as f:
            f.write((app/name).read_bytes())
    verify_files(udid,app)
    print("PASS  已在临时设备本机位置准备独立样本目录，CBZ 和 ZIP 与来源逐一比对一致",flush=True)


def verify_files(udid, app):
    verify_source(udid,app)
    dest = fixture_folder(udid)
    require(dest.is_dir() and not dest.is_symlink(),"missing fixture folder")
    for name in ("NH-CBZ.cbz","NH-ZIP.zip"):
        file = dest/name
        require(file.is_file() and not file.is_symlink(),"missing fixture archive")
        require(sha256(file.read_bytes()).digest()==sha256((app/name).read_bytes()).digest(),"external archive changed")


def attachments(report, family, dest, captures):
    with TemporaryDirectory(prefix="NHFilesAttachments-") as tmp:
        out = Path(tmp)/"A"
        subprocess.run(["xcrun","xcresulttool","export","attachments","--path",str(report),"--output-path",str(out)],
                       stdout=subprocess.DEVNULL,check=True)
        rows = [a for t in json.loads((out/"manifest.json").read_text()) for a in t["attachments"]]
        found, previews = {},[]
        for a in rows:
            name = a.get("suggestedHumanReadableName","").split("_")[0]
            file = out/Path(a["exportedFileName"]).name
            if file.suffix.lower() in (".jpg",".jpeg",".heic",".png"):
                if name in captures and not a.get("isAssociatedWithFailure"):
                    found[captures[name]] = file
                if a.get("isAssociatedWithFailure") or name.startswith("Picker-"):
                    previews.append(file)
            elif not dest and file.suffix==".txt" and a.get("isAssociatedWithFailure"):
                lines = [s for s in file.read_text(errors="replace").splitlines() if any(w in s for w in
                         ("NH-","Apple","Accessibility","Motion","Display","Contrast","Transparency","辅助功能","动态","对比度","透明度","显示与文字","打开","取消","上一个","浏览","iPhone","iPad","Browse","On My ","DOCPicker","Open","ZIP","CBZ"))]
                for line in lines[:25]:
                    print(line.strip()[:205],flush=True)
        if dest:
            require(set(found)==set(captures.values()), "incomplete system test captures")
            dest.mkdir(exist_ok=True,parents=True)
            for name, file in found.items():
                target = dest/(family+"-"+name+".png")
                require(not target.exists(),"existing capture")
                if file.suffix==".png":
                    shutil.copyfile(file,target)
                else:
                    subprocess.run(["sips","-s","format","png",str(file),"--out",str(target)],stdout=subprocess.DEVNULL,check=True)
                require(target.read_bytes().startswith(b"\x89PNG\r\n\x1a\n"),"capture type")
        else:
            for file in (previews[:2] or list(found.values())[-1:]):
                thumb = Path(tmp)/"preview.jpg"
                subprocess.run(["sips","-Z","640","-s","format","jpeg",str(file),"--out",str(thumb)],
                               check=True,stdout=subprocess.DEVNULL)
                print("WINDOW_PREVIEW","Picker",base64.b64encode(thumb.read_bytes()).decode(),flush=True)



def run(root, udid, family, attempt, args):
    work = root.parent
    suite = "UITests/NHShelfUITests.swift"
    content = (ROOT/suite).read_text()
    if args.motion:
        probe = (ROOT/"Scripts/ProbeMotion.swift").read_text()
        content += "\n" + probe.replace("PROBE_MOTION_UDID",udid or "BUILD_ONLY")
    (root/suite).write_text(content)
    captures = MOTION_SCREENS if args.motion else CAPTURES
    marker = "MOTION PASSED " if args.motion else "MOUNT PASSED "
    steps = ["touch","system","reading","explore","profile"] if args.motion else STEPS
    flag = "" if args.motion else " -D MOUNT_FIXTURE"
    report = work/(family+str(attempt)+".xcresult")
    command = ["xcodebuild","-project","NHShelf.xcodeproj","-scheme","NHShelf","-configuration","Debug",
               "-derivedDataPath",str(work/"derived"),"-jobs","2","-parallel-testing-enabled","NO",
               "OTHER_SWIFT_FLAGS=$(inherited) -j2"+flag]
    if args.build_only:
        command += ["-destination","generic/platform=iOS Simulator","build-for-testing"]
    else:
        command += ["-destination","platform=iOS Simulator,id="+udid,"-resultBundlePath",str(report),MOTION if args.motion else TEST,"test"]
    log = work/"testlog"
    with log.open("w") as output:
        task = subprocess.run(command,cwd=root,stdout=output,stderr=subprocess.STDOUT)
    lines = log.read_text(errors="replace").splitlines()
    for line in lines:
        if any(w in line for w in ("error:",marker,"MOUNT TARGET ","** TEST","Executed 1 test")):
            print(line.replace(str(work),"<临时安装>")[:240],flush=True)
    if args.build_only:
        return not task.returncode
    done = [s.split(marker,1)[1].strip() for s in lines if marker in s]
    passed = (not task.returncode and done==steps and any("Executed 1 test, with 0 failures" in s for s in lines))
    if passed and args.output:
        attachments(report,family,args.output,captures)
    if not passed:
        for line in [s for s in lines if " t =" in s][-12:]:
            print(line.strip()[:174])
        if args.inspect and report.is_dir():
            attachments(report,family,None,captures)
    return passed


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--build-only",action="store_true")
    parser.add_argument("--app-folder",action="store_true",help="try a shared app directory instead of staging an ordinary local folder")
    parser.add_argument("--motion",action="store_true",help="test touch-only reading, then Reduce Motion, Increase Contrast and Reduce Transparency in Settings")
    parser.add_argument("--devices",choices=["iphone","ipad","test"],default="test")
    parser.add_argument("--output",type=Path,help="new directory for verified synthetic screenshots")
    parser.add_argument("--inspect",action="store_true",help="view failed test on a terminal and retry this installation")
    args = parser.parse_args()
    if args.motion and args.app_folder:
        parser.error("--app-folder is for Files only")
    if args.output and args.output.exists():
        parser.error("output directory already exists")
    if args.inspect and not sys.stdin.isatty():
        parser.error("interactive terminal required")
    require(shutil.disk_usage(ROOT).free>6*1024**3, "temporary space")
    lock = nullcontext() if args.build_only else exclusive()
    with lock,TemporaryDirectory(prefix="NHshelfFiles-") as temp:
        work = Path(temp)
        provider = None if args.motion else build_source(work)
        snapshot = work/"src.zip"
        subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(snapshot)],cwd=ROOT,
                       stdout=subprocess.DEVNULL,check=True)
        with ZipFile(snapshot) as archive:
            archive.extractall(work)
        root = work/"NHShelf-iOS"
        if args.build_only:
            require(run(root,None,"build",0,args),"build-for-testing failed")
            print("PASS  系统减弱动态测试编译" if args.motion else "PASS  文件提供样本和 MOUNT_FIXTURE 系统文件选取测试编译")
            return
        installed = json.loads(checked("list","runtimes","-j"))["runtimes"]
        runtime = max((r for r in installed if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                       and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
        for model, family in zip(TARGETS,["iPhone","iPad"]):
            if args.devices not in {"test",family.lower()}:
                continue
            with device(model,runtime["identifier"],purpose="Motion" if args.motion else "Files") as udid:
                if args.motion:
                    checked("bootstatus",udid,"-b")
                else:
                    start_source(udid,provider)
                    if not args.app_folder:
                        stage_files(udid,provider)
                for attempt in range(10):
                    if run(root,udid,family,attempt,args):
                        if args.motion:
                            print("PASS ",family,"触屏搜索、翻页和收起屏幕键盘通过。系统减弱动态已生效，预览返回、续读翻页、探索折返及待读通过",flush=True)
                        else:
                            (verify_source if args.app_folder else verify_files)(udid,provider)
                            print("PASS ",family,"系统选取 6 条路径，首次与重启各打开 6 次，外部两份档案均未修改",flush=True)
                        break
                    if not args.inspect or input("按 r 重测本次安装，按回车退出并清理。").strip()!="r":
                        raise SystemExit("System test failed")
                else:
                    raise SystemExit("Retry limit reached")


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()

