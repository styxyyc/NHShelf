"""Check clean launch and in-place upgrade from build 5 or a 1.5 preview, one temporary device at a time."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import os
import plistlib
import re
import shutil
import signal
import struct
import subprocess
import tempfile
import time
from zipfile import ZipFile

from compare_ui import exclusive
from upgrade import ROOT, BASELINE, unpack

PREVIEW = ROOT.parent/"Builds/1.5.0-5.1/NHshelf-iOS27-源码.zip"
PREVIEW_DIGEST = "e5009ad6ec48f92cb7ee6c28715e530847675ac3f54ed2b6095aad32134cbac5"
REVISION = ROOT.parent/"Builds/1.5.0-5.2/NHshelf-iOS27-源码.zip"
REVISION_DIGEST = "a18581009058c4fc0eae6caa9f780feb8f73d5cf654444d6f6d92662c76f9a13"
CANDIDATE = ROOT.parent/"Builds/1.5.0-5.3/NHshelf-iOS27-源码.zip"
CANDIDATE_DIGEST = "fa9d26842a5c50589004c4b26244a4105711daad2db66ffe42f315282db9242f"
PRODUCT = "Build/Products/Debug-iphonesimulator/NHShelf.app"
BUNDLE = "dev.nhshelf.reader"
TARGETS = ["iPhone-17-Pro-Max", "iPad-Air-11-inch-M4"]
ARGS = ["-AppleLanguages", "(zh-Hans)", "-AppleLocale", "zh_CN"]
FIXTURE = ["-NHShelfUITests", *ARGS]


def checked(*args, **options):
    return subprocess.check_output(["xcrun", "simctl", *args], text=True, timeout=120, **options).strip()


def require(result, message):
    if not result:
        raise RuntimeError(message)


def product(app, version, build):
    with (app/"Info.plist").open("rb") as stream:
        info = plistlib.load(stream)
    require((info["CFBundleIdentifier"], info["CFBundleShortVersionString"], info["CFBundleVersion"]) ==
            (BUNDLE, version, build), "unexpected simulator product")
    # In Xcode debug builds the executable can be just a launcher. Verify
    # the installed application code too, across both upgrades.
    code = [app/info["CFBundleExecutable"]]
    debug = app/"NHShelf.debug.dylib"
    if debug.is_file():
        code.append(debug)
    return {f.name:sha256(f.read_bytes()).hexdigest() for f in code}


def wait_until(read, valid, reason):
    until = time.monotonic() + 35
    while time.monotonic() < until:
        try:
            value = read()
            if valid(value):
                return value
        except (FileNotFoundError, json.JSONDecodeError):
            pass
        time.sleep(0.35)
    raise RuntimeError(reason)


def launch(udid, *args):
    start = time.monotonic()
    line = checked("launch",udid,BUNDLE,*args)
    pid = line.rsplit(" ",1)[-1]
    require(pid.isdecimal(), "no application PID")
    time.sleep(4)
    cmd = subprocess.check_output(["ps","-p",pid,"-o","comm="],text=True)
    require(("/"+udid+"/") in cmd and "/NHShelf.app/NHShelf" in cmd,"app exited during launch")
    return start


def inspect(udid, upgraded):
    container = Path(checked("get_app_container",udid,BUNDLE,"data"))
    require(udid in container.parts,"unexpected data container")
    root = container/"Library/Application Support/NHShelf-UITests"
    data = root/"Data/NHShelf/demo"
    def ready(s):
        entries = s.get("entries",{})
        return (len(s.get("linkedFolders",[])) == 1 and sum(k.startswith("mounted-") for k in entries) == 3
                and any(k.startswith("local-") and v["downloaded"] for k,v in entries.items())
                and ("roundFinished" in entries["sample-0"]) == upgraded)
    library = wait_until(lambda:json.loads((data/"Library.json").read_bytes()),ready,"migration not committed")
    entries = library["entries"]
    require(entries["sample-0"]["page"] == 2 and entries["sample-3"]["page"] == 4,"changed progress")
    require(entries["sample-3"]["favorite"] and entries["sample-5"]["favorite"],"changed favorites")
    if upgraded:
        require(entries["sample-0"]["roundFinished"] is False,"wrong completion")
    files = [*sorted((data/"Books").glob("local-*/*.page")),
             *sorted((root/"Documents/demo/导入作品").glob("*.cbz")),data/"Recovery.key"]
    require(len(files)==4 and files[-1].stat().st_size == 32,"missing CBZ, pages or local recovery material")
    return (sorted(entries),library["linkedFolders"][0]["bookmark"],library["settings"],
            [sha256(f.read_bytes()).digest() for f in files])


def cover_fractions(shot, family, phase, directory):
    # Fixed sample grid of this demo only. A live PID or a static tab bar
    # doesn't prove the visible books have appeared. Avoid the badges and
    # the navigation area. sips emits uncompressed 24 or 32-bit BMP on macOS.
    sample = directory/"cover.bmp"
    subprocess.run(["sips","-Z","280","-s","format","bmp",str(shot),"--out",str(sample)],
                   stdout=subprocess.DEVNULL,check=True)
    image = sample.read_bytes()
    offset, = struct.unpack_from("<I",image,10)
    width,signed_height,planes,bits,method = struct.unpack_from("<iiHHI",image,18)
    size, height = bits//8, abs(signed_height)
    stride = (width*size+3)//4*4
    require(image[:2]==b"BM" and planes==1 and bits in (24,32) and method in (0,3) and
            100<width<height==280 and offset+stride*height<=len(image),"unexpected thumbnail format")
    require(family in TARGETS and phase in ("升级","独立","提高对比度"),"unknown demo scene")
    phone = family==TARGETS[0]
    require(phone==(width<160),"unexpected simulator width")
    if phase=="提高对比度":
        # At AX5 the grid has become a list. Sample two different covers.
        boxes = ([(.05,y,.12,y+.045) for y in (.607,.783)] if phone else
                 [(.04,y,.085,y+.035) for y in (.397,.518)])
    elif phone:
        boxes = [(x,.45,x+.18,.55) for x in (.09,.405,.72)]
        if phase=="升级":
            boxes.append((.09,.685,.27,.79))
    else:
        boxes = [(x,.33,x+.14,.45) for x in (.06,.30,.54,.78)]
    result = []
    for left,top,right,bottom in boxes:
        count = total = 0
        for y in range(round(height*top),round(height*bottom)):
            base = offset + (y if signed_height<0 else height-1-y)*stride
            for x in range(round(width*left),round(width*right)):
                i = base+x*size
                rgb = image[i:i+3]
                count += max(rgb)-min(rgb)>26
                total += 1
        result.append(round(count/total,4))
    return result


def capture_page(temp, screenshots, udid, name, launched):
    if screenshots is None:
        return
    family,phase = name.rsplit("-",1)
    deadline = time.monotonic()+35
    attempts = 0
    while True:
        attempts += 1
        snap = temp / f"{name}-{attempts}.png"
        checked("io",udid,"screenshot","--type=png",str(snap))
        observed = time.monotonic()-launched
        with snap.open("rb") as photo:
            require(photo.read(8)==b"\x89PNG\r\n\x1a\n","invalid simulator frame")
        values = cover_fractions(snap,family,phase,temp)
        # Includes simctl overhead, the existing startup check and data validation.
        # This is an observation time, not an in-app latency measurement.
        print("NH_COVERS",name,attempts,round(observed,3),values,flush=True)
        if min(values)>.18:
            break
        require(time.monotonic()<deadline,"visible demo covers not ready for "+name)
        time.sleep(.45)
    screenshots.mkdir(parents=True,exist_ok=True)
    with (screenshots/f"{name}.png").open("xb") as out, snap.open("rb") as photo:
        shutil.copyfileobj(photo,out)


def unpack_preview(archive, directory, *, revision=False, candidate=False):
    # Never pass an arbitrary project to xcodebuild.
    require(not (candidate and revision),"only one preview at a time")
    digest, build = (REVISION_DIGEST, "5.2") if revision else (PREVIEW_DIGEST, "5.1")
    if candidate:
        digest, build = CANDIDATE_DIGEST, "5.3"
    require(sha256(archive.read_bytes()).hexdigest() == digest, f"需要已交付的 1.5.0 ({build}) 预览源码包")
    with ZipFile(archive) as snapshot:
        require(snapshot.testzip() is None,"预览源码包损坏")
        snapshot.extractall(directory)
    print(f"PASS  1.5.0 ({build}) 预览源码 SHA-256",digest,flush=True)
    return directory/"NHShelf-iOS"


def exercise(temp, family, runtime, old, current, screenshots, origin):
    identifier = "com.apple.CoreSimulator.SimDeviceType."+family
    # Block termination only across acquisition. The exit path always knows
    # exactly which UUID this invocation created.
    guard = {signal.SIGTERM,signal.SIGINT,signal.SIGHUP}
    previous = signal.pthread_sigmask(signal.SIG_BLOCK,guard)
    udid = None
    try:
        udid = checked("create",f"NHshelf Upgrade {os.getpid()}",identifier,runtime)
        require(re.fullmatch(r"[A-F0-9a-f-]{36}",udid),"simctl did not return a UUID")
        print(f"本轮临时设备 {family} {udid}",flush=True)
        signal.pthread_sigmask(signal.SIG_SETMASK,previous)
        checked("bootstatus",udid,"-b")
        checked("install",udid,str(old))
        require(product(Path(checked("get_app_container",udid,BUNDLE,"app")),*origin) ==
                product(old,*origin), "incorrect baseline installation")
        launch(udid,*FIXTURE,"-ResetTestShelf","-MountTestBooks","-OpenTestCBZ")
        before = inspect(udid,origin[0] == "1.5.0")
        print("PASS ",family,f"{origin[0]} ({origin[1]}) 首次启动，含 3 部挂载作品及 1 部导入作品",flush=True)
        checked("terminate",udid,BUNDLE)
        # No uninstall, reset flag or second mount when launching build 6.
        checked("install",udid,str(current))
        digest = product(Path(checked("get_app_container",udid,BUNDLE,"app")),"1.5.0","6")
        require(digest==product(current,"1.5.0","6"),"incorrect installed binary")
        for index in range(2):
            started = launch(udid,*FIXTURE)
            after = inspect(udid,True)
            require(before==after,"entry keys, settings, bookmark or stored bytes changed")
            if index==1:
                capture_page(temp,screenshots,udid,f"{family}-升级",started)
            checked("terminate",udid,BUNDLE)
        print("PASS ",family,"1.5.0 (6) 覆盖安装、迁移和再次冷启。核对页码、收藏、挂载书签、阅读设置、2 页内容、CBZ 和本机恢复材料",flush=True)
        started = launch(udid,*ARGS)
        print("PASS ",family,"无测试参数的独立启动和进程存活",flush=True)
        capture_page(temp,screenshots,udid,f"{family}-独立",started)
        if screenshots:
            # Never change accessibility settings on a shared device.
            checked("terminate",udid,BUNDLE)
            for setting,choice in (("increase_contrast","enabled"), ("appearance","dark"),
                                   ("content_size","accessibility-extra-extra-extra-large")):
                checked("ui",udid,setting,choice)
                require(checked("ui",udid,setting) == choice,"failed to change "+setting)
            started = launch(udid,*ARGS)
            capture_page(temp,screenshots,udid,f"{family}-提高对比度",started)
            print("PASS ",family,"仅在本轮隔离设备上开启提高对比度、深色和最大辅助字号并复开",flush=True)
    finally:
        signal.pthread_sigmask(signal.SIG_BLOCK,guard)
        try:
            if udid and re.fullmatch(r"[A-F0-9a-f-]{36}",udid):
                try:
                    subprocess.run(["xcrun","simctl","shutdown",udid],check=False,timeout=90)
                finally:
                    checked("delete",udid)
                    require(udid not in checked("list","devices","-j"),"failed to remove own simulator")
                    print("PASS  已清理本轮临时设备",udid,flush=True)
        finally:
            signal.pthread_sigmask(signal.SIG_SETMASK,previous)


def main():
    p = argparse.ArgumentParser()
    source = p.add_mutually_exclusive_group()
    source.add_argument("--baseline",type=Path,default=BASELINE)
    source.add_argument("--preview",type=Path,nargs="?",const=PREVIEW,
                        help="upgrade from the verified 1.5.0 (5.1) prerelease instead of 1.4.0 (5)")
    source.add_argument("--revision",type=Path,nargs="?",const=REVISION,
                        help="upgrade from the verified 1.5.0 (5.2) prerelease")
    source.add_argument("--candidate",type=Path,nargs="?",const=CANDIDATE,
                        help="upgrade from the verified 1.5.0 (5.3) prerelease")
    p.add_argument("--screenshots",type=Path)
    p.add_argument("--devices",choices=("iphone","ipad","test"),default="test",
                   help="repeat only one family if necessary, default both")
    args = p.parse_args()
    current = ROOT/".build/AppDerivedData"/PRODUCT
    print("独立 Debug 模拟器产物 SHA-256",product(current,"1.5.0","6"))
    require(shutil.disk_usage(ROOT).free>6*1024**3,"insufficient temporary space")
    candidates = json.loads(checked("list","runtimes","-j"))["runtimes"]
    runtime = max((r for r in candidates if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                   and int(r["version"].split(".")[0]) >= 27),key=lambda r:tuple(map(int,r["version"].split("."))))
    with exclusive(), tempfile.TemporaryDirectory(prefix="nhshelf-ios-upgrade-") as work:
        temp = Path(work)
        if args.candidate:
            origin = ("1.5.0","5.3")
            old = unpack_preview(args.candidate,temp,candidate=True)
        elif args.revision:
            origin = ("1.5.0","5.2")
            old = unpack_preview(args.revision,temp,revision=True)
        elif args.preview:
            origin = ("1.5.0","5.1")
            old = unpack_preview(args.preview,temp)
        else:
            origin = ("1.4.0","5")
            old = unpack(args.baseline,temp)
        with (temp/"xcode.log").open("w") as out:
            # The older simulator app is built only for this upgrade check.
            # Don't materialize an IDE index or saturate every compiler worker.
            arch = ["ARCHS=arm64"] if os.uname().machine=="arm64" else []
            build = subprocess.run(["xcodebuild","-project","NHShelf.xcodeproj","-scheme","NHShelf",
                                    "-jobs","2","OTHER_SWIFT_FLAGS=$(inherited) -j2","COMPILER_INDEX_STORE_ENABLE=NO",*arch,
                                    "-derivedDataPath",str(temp/"products"),"-configuration","Debug",
                                    "-destination","generic/platform=iOS Simulator","build"],cwd=old,stdout=out,stderr=subprocess.STDOUT)
        if build.returncode:
            print((temp/"xcode.log").read_text()[-1800:])
            build.check_returncode()
        prior = temp/"products"/PRODUCT
        baseline = product(prior,*origin)
        require(baseline != product(current,"1.5.0","6"),"identical application code in both builds")
        print("基线 Debug 模拟器产物 SHA-256",baseline)
        families = {"iphone":TARGETS[:1],"ipad":TARGETS[1:],"test":TARGETS}
        for family in families[args.devices]:
            exercise(temp,family,runtime["identifier"],prior,current,args.screenshots,origin)


def stop(signum, frame):
    raise SystemExit(128+signum)


if __name__=="__main__":
    for item in (signal.SIGINT,signal.SIGHUP,signal.SIGTERM):
        signal.signal(item,stop)
    main()
