"""Check iPad hover, distinguishing XCUI pointer input from a state-only probe."""
from argparse import ArgumentParser
import base64
from contextlib import nullcontext
import json
import os
from pathlib import Path
import shutil
import signal
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from bridge_sync import GUARD, ROOT, TARGETS, checked, device, exclusive, require, stop
from compare_ui import edit
from files_study import attachments
from upgrade_sim import BUNDLE, FIXTURE, PRODUCT, product

METHOD = "-only-testing:NHShelfUITests/NHShelfUITests/testPointerPreview"
SHOTS = {"Pointer-"+name:"Pointer-"+name for name in ("Before","Over","After")}


def fixture(root, state_only):
    if state_only:
        # Feed just the entering/leaving bit in a temporary source tree. Keep
        # the normal delay, eligibility, anchor and rendering paths intact.
        edit(root,"NHShelf/Design/Style.swift","    var hovered: Card?",
             "    var hovered: Card?\n    var probeInside = false")
        view = "NHShelf/Design/PointerPreview.swift"
        edit(root,view,"            .task(id: inside)",'''            .onChange(of: navigation.probeInside) { _, value in
                if card.id.key == "sample-1" { inside = value && !voiceOver }
            }
            .task(id: inside)''')
        anchor = "}.animation(reduce ? nil : .easeOut(duration:0.13),value: navigation.hovered?.id)"
        edit(root,view,anchor,anchor+'''
        .overlay(alignment:.bottomTrailing) {
            Button("模拟指针状态") { navigation.probeInside.toggle() }
                .padding().background(.ultraThickMaterial).accessibilityIdentifier("pointer-state")
        }''')
    probe = (ROOT/"Scripts/ProbePointer.swift").read_text()
    with (root/"UITests/NHShelfUITests.swift").open("a") as out:
        out.write("\n"+probe.replace("PROBE_INPUT","true" if state_only else "false"))


def run(root, command, number, args):
    log = root.parent/"test.log"
    with log.open("w") as stream:
        code = subprocess.run(command,cwd=root,stdout=stream,stderr=subprocess.STDOUT).returncode
    lines = log.read_text(errors="replace").splitlines()
    for row in lines:
        if any(m in row for m in ("error:", "NH_POINTER ", "Executed 1 test,", "** TEST", "正在测试")):
            print(row.replace(str(root.parent),"<临时安装>")[:255],flush=True)
    if number<0:
        require(not code, "build-for-testing")
        return True
    if args.device_hub:
        report = root.parent/("test"+str(number)+".xcresult")
    else:
        paths = list((root/".build/TestRuns").glob("ipad-*.xcresult"))
        require(len(paths)==1,"expected one iPad report")
        report = paths[0]
    passed = (not code and any("Executed 1 test, with 0 failures" in s for s in lines)
              and any("NH_POINTER adjacent cover " in s for s in lines))
    if passed and args.output:
        attachments(report,"iPad",args.output,SHOTS)
    elif not passed and args.device_hub and report.is_dir():
        attachments(report,"iPad",None,SHOTS)
    return passed


def interactive(root, base, args):
    installed = json.loads(checked("list","runtimes","-j"))["runtimes"]
    runtime = max((r for r in installed if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                   and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
    with device(TARGETS[1],runtime["identifier"],purpose="Pointer") as udid:
        checked("bootstatus",udid,"-b")
        app = root.parent/"derived"/PRODUCT
        product(app,"1.5.0","6")
        checked("install",udid,str(app))
        checked("launch",udid,BUNDLE,*FIXTURE,"-ResetTestShelf")
        print("Device Hub → NHshelf Pointer",os.getpid(),"→ Device → Simulate Trackpad or Mouse",flush=True)
        for number in range(12):
            key = input("r 运行指针用例，s 查看本次模拟器，回车关闭并清理 > ").strip()
            if key=="s":
                image, thumb = root.parent/("current"+str(number)+".png"),root.parent/"preview.jpg"
                checked("io",udid,"screenshot",str(image))
                subprocess.run(["sips","-Z","680","-s","format","jpeg",str(image),"--out",str(thumb)],
                               stdout=subprocess.DEVNULL,check=True)
                print("WINDOW_PREVIEW","Pointer",base64.b64encode(thumb.read_bytes()).decode(),flush=True)
                continue
            if key!="r":
                break
            command = ["xcodebuild",*base,"-destination","platform=iOS Simulator,id="+udid,
                       "-resultBundlePath",str(root.parent/("test"+str(number)+".xcresult")),METHOD,
                       "test-without-building"]
            if run(root,command,number,args):
                return True
        return False


def main():
    p = ArgumentParser(description=__doc__)
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--state-only",action="store_true",help="simulate entry/exit in a temporary copy, no mouse events")
    mode.add_argument("--device-hub",action="store_true",help="use a new disposable iPad for Device Hub pointer settings")
    p.add_argument("--output",type=Path,help="new path for passing screenshots")
    p.add_argument("--build-only",action="store_true")
    args = p.parse_args()
    if args.output and args.output.exists():
        p.error("output directory already exists")
    if args.device_hub and not args.build_only and not sys.stdin.isatty():
        p.error("interactive terminal required")
    require(shutil.disk_usage(ROOT).free>6*1024**3,"temporary space")
    with (nullcontext() if args.build_only else exclusive()), TemporaryDirectory(prefix="NHshelfPointer-") as t:
        archive=Path(t)/"src.zip"
        subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(archive)],cwd=ROOT,
                       stdout=subprocess.DEVNULL,check=True)
        with ZipFile(archive) as src:
            src.extractall(t)
        root=Path(t)/"NHShelf-iOS"
        fixture(root,args.state_only)
        base=["-project","NHShelf.xcodeproj","-scheme","NHShelf",
              "-derivedDataPath",str(Path(t)/"derived"),"-jobs","2"]
        if args.build_only or args.device_hub:
            base += ["-configuration","Debug","-parallel-testing-enabled","NO"]
            run(root,["xcodebuild",*base,"-destination","generic/platform=iOS Simulator","build-for-testing"],-1,args)
            if args.build_only:
                print("PASS  指针测试编译")
                return
            passed=interactive(root,base,args)
        else:
            passed=run(root,[sys.executable,"-B","Scripts/run_tests.py","ipad",*base,METHOD],0,args)
        require(passed,"pointer test failed")
        print("PASS  仅模拟进入与离开状态，未发送指针事件" if args.state_only else "PASS  iPad 模拟器系统指针及点击")


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()
