"""Exercise the iPad system resize handle in a disposable installation."""
from argparse import ArgumentParser
import base64
from contextlib import nullcontext
import json
from pathlib import Path
import re
import shutil
import signal
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from bridge_sync import GUARD, ROOT, TARGETS, checked, device, exclusive, require, stop
from files_study import build_source, start_source, verify_source

SUITE = "-only-testing:NHShelfUITests/NHShelfUITests/testResizableWindow"
NAMES = {"Window-"+i for i in ("Wide","Narrow","Reader","Spread","Return","Continue","Profile","Query","ProfileEnd","Search")}


def captures(report, dest, preview, args):
    wanted = NAMES
    if args.drop:
        wanted = {"Window-DropStart","Window-DropResult","Window-DropSecond","Window-DropRestart"}
    elif args.large:
        wanted = {"Window-Large"+i for i in ("Card","Hint","Reader","Preview","Profile","Query","End")}
    with TemporaryDirectory(prefix="NHWindowCaptures-") as tmp:
        work = Path(tmp)
        folder = work/"attachments"
        subprocess.run(["xcrun","xcresulttool","export","attachments","--path",str(report),
                        "--output-path",str(folder)],stdout=subprocess.DEVNULL,check=True)
        names = {}
        for test in json.loads((folder/"manifest.json").read_text()):
            for a in test["attachments"]:
                name = a.get("suggestedHumanReadableName","").split("_")[0]
                source = folder/Path(a["exportedFileName"]).name
                if name.startswith(("Probe-","Window-")) and source.suffix in {".png",".jpg",".heic"}:
                    names[name] = source
        if dest:
            require(wanted.issubset(names),"incomplete window captures")
            dest.mkdir(parents=True,exist_ok=False)
            for n in sorted(wanted):
                target = dest/("iPad-"+n+".png")
                if names[n].suffix==".png":
                    shutil.copyfile(names[n],target)
                else:
                    subprocess.run(["sips","-s","format","png",str(names[n]),"--out",str(target)],
                                   check=True,stdout=subprocess.DEVNULL)
                require(target.read_bytes().startswith(b"\x89PNG\r\n\x1a\n"),"capture format")
        if preview:
            for n in list(names)[-11:]:
                thumb = work/"small.jpg"
                subprocess.run(["sips","-Z","640","-s","format","jpeg",str(names[n]),"--out",str(thumb)],
                               check=True,stdout=subprocess.DEVNULL)
                print("WINDOW_PREVIEW",n,base64.b64encode(thumb.read_bytes()).decode(),flush=True)


def test(temp, root, udid, args, index):
    base = "UITests/NHShelfUITests.swift"
    probe = "Scripts/ProbeWindow.swift"
    (root/base).write_text((ROOT/base).read_text()+"\n"+(ROOT/probe).read_text().replace("PROBE_WINDOW_UDID",udid))
    report = temp/("iPad-"+str(index)+".xcresult")
    commands = ["xcodebuild","-project","NHShelf.xcodeproj","-scheme","NHShelf",
                "-derivedDataPath",str(temp/"derived"),"-configuration","Debug","-jobs","2",
                "-parallel-testing-enabled","NO","OTHER_SWIFT_FLAGS=$(inherited) -j2"]
    if args.build_only:
        commands += ["-destination","generic/platform=iOS Simulator","build-for-testing"]
    else:
        case = "testResizableWindow"
        if args.drop:
            case = "testExternalFileDrop"
        elif args.large:
            case = "testLargeWindow"
        elif args.touch:
            case = "testTouchWindow"
        flag = SUITE.replace("testResizableWindow",case)
        commands += ["-destination","platform=iOS Simulator,id="+udid,"-resultBundlePath",str(report),flag,"test"]
    log = temp/"log.txt"
    with log.open("w") as out:
        build = subprocess.run(commands,cwd=root,stdout=out,stderr=subprocess.STDOUT)
    lines = log.read_text(errors="replace").splitlines()
    for line in lines:
        if any(w in line for w in ("error:","NH_WINDOW","warning: /","** TEST","Executed 1 test")):
            print(line.replace(str(temp),"<临时安装>")[:225],flush=True)
    if args.build_only:
        return not build.returncode
    passed = (not build.returncode and any(line.endswith("NH_WINDOW_PASS") for line in lines) and
              any("Executed 1 test, with 0 failures" in line for line in lines))
    if passed or (args.inspect and report.is_dir()):
        captures(report,args.output if passed else None,args.inspect and not passed,args)
    if not passed:
        for line in [l for l in lines if " t =" in l][-9:]:
            print(line[:185])
    return passed


def main():
    p = ArgumentParser(description=__doc__)
    p.add_argument("--build-only",action="store_true")
    p.add_argument("--output",type=Path,help="fresh directory for verified NHshelf demo screens only")
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--touch",action="store_true",help="resize, swipe and search with on-screen keys only")
    mode.add_argument("--large",action="store_true",help="use the narrow window with the largest accessibility size")
    mode.add_argument("--drop",action="store_true",help="exercise a real cross-window ZIP drag from a local fixture")
    p.add_argument("--inspect",action="store_true",help="inspect a failed synthetic UI step in a terminal before retrying")
    args = p.parse_args()
    if args.output and args.output.exists():
        p.error("output path must not exist")
    if args.inspect and not sys.stdin.isatty():
        p.error("inspection requires a terminal")
    require(shutil.disk_usage(ROOT).free>6*1024**3,"temporary space")
    runtimes = json.loads(checked("list","runtimes","-j"))["runtimes"]
    runtime = max((r for r in runtimes if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                   and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
    access = nullcontext() if args.build_only else exclusive()
    with access,TemporaryDirectory(prefix="NHshelf-window-") as work:
        temp = Path(work)
        snapshot = temp/"src.zip"
        subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(snapshot)],
                       cwd=ROOT,check=True,stdout=subprocess.DEVNULL)
        with ZipFile(snapshot) as source:
            source.extractall(temp)
        root = temp/"NHShelf-iOS"
        provider = build_source(temp) if args.drop else None
        if args.build_only:
            require(test(temp,root,"NO_SIMULATOR",args,0),"build failed")
            print("PASS  iPad 窗口测试插件编译")
            return
        # Windowed Apps is a persistent OS preference. Never change it on
        # either of the regular test destinations.
        with device(TARGETS[1],runtime["identifier"],purpose="Window") as udid:
            if provider:
                start_source(udid,provider)
            for index in range(10):
                if test(temp,root,udid,args,index):
                    if provider:
                        verify_source(udid,provider)
                        print("PASS  iPad 两个不同应用之间拖入两页 ZIP、重启阅读及原件核验")
                    elif args.touch:
                        print("PASS  窗口触屏操作 · 手势翻页、收放工具、设置检索和关闭、放大镜和屏幕数字键")
                    elif args.large:
                        print("PASS  窄窗最大辅助字号 · 续读往返、试读保留进度、设置输入与关闭")
                    else:
                        print("PASS  Windowed Apps · 并排详情、窄窗口阅读、拉宽还原双页、键盘操作与收回")
                    return
                if not args.inspect or input("按 r 重测本次安装，按回车退出并清理。").strip()!="r":
                    break
            raise SystemExit("iPad 窗口测试未通过")


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()
