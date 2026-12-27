"""Inspect navigation edges and motion on an offline, newly-created demo install."""
from argparse import ArgumentParser
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import base64
import json
import os
import shutil
import signal
import subprocess
import sys
import time

from bridge_sync import GUARD, TARGETS, ROOT, checked, device, exclusive, require, stop
from files_study import attachments
from upgrade_sim import PREVIEW, unpack_preview

SHOTS = dict((s,s) for s in ("Discover Profile Scrolled Returned Account Pop Shelf Explore ExploreLeft ExploreBack ExploreCancel Downloads Revisit "
                              "Appearance Theme Dark DarkDiscover DarkRevisit Landscape Portrait Recent Privacy SearchReturn SearchWide SearchRestored").split())
TEST = "-only-testing:NHShelfUITests/NHShelfUITests/testProfileEdges"


def current_load():
    # Do not persist process names, arguments, identifiers or paths.
    # Report CPU in core equivalents. One busy core contributes 1.0.
    sample = subprocess.check_output(["ps","-Ao","pcpu=,comm="],text=True,errors="replace")
    total, sim = 0.0,0.0
    for line in sample.splitlines():
        fields = line.split(None,1)
        if len(fields)!=2:
            continue
        value = float(fields[0].replace(",","."))/100
        total += value
        if any(m in fields[1] for m in ("CoreSimulator","iPhoneSimulator","Simulator.app/")):
            sim += value
    return {"allCores":round(total,2),"simCores":round(sim,2),
            "minuteLoad":round(os.getloadavg()[0],2)}


def settle(first):
    # New devices can have CPU-heavy setup and indexing well after bootstatus.
    # Bound the delay, apply the same rule to all builds and keep every run.
    start = time.monotonic()
    readings, quiet = [],0
    while True:
        item = current_load()
        elapsed = time.monotonic()-start
        item["elapsed"] = round(elapsed,1)
        readings.append(item)
        ok = item["simCores"] <= 1.2 and item["allCores"] <= 0.55*(os.cpu_count() or 1)
        quiet = quiet+1 if ok else 0
        stable = quiet >= (3 if first else 1) and (not first or elapsed>=30)
        if stable or elapsed >= (180 if first else 60):
            print("采样前",item,"稳定" if stable else "达到等待上限",flush=True)
            return {"readings":readings,"stable":stable}
        if (len(readings)-1)%4==0:
            print("等待初始负载回落",item,flush=True)
        time.sleep(6)


def xcode(root, tail, *, without_preload=False, legacy=False):
    flags = "OTHER_SWIFT_FLAGS=$(inherited) -j2"
    if without_preload:
        flags += " -D EXPLORE_NO_PRELOAD"
    if legacy:
        flags += " -D LEGACY_EDGES"
    command = ["xcodebuild","-project","NHShelf.xcodeproj","-scheme","NHShelf","-configuration","Debug",
               "-derivedDataPath",str(root.parent/"derived"),"-jobs","2","-parallel-testing-enabled","NO",
               flags,*tail]
    result = subprocess.run(command,cwd=root,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,errors="replace")
    lines = result.stdout.splitlines()
    for line in lines:
        if any(w in line for w in ("error:","NH_EDGE ","NH_EDGE_GEO ","** TEST","Executed 1 test","** BUILD","ProbeEdges.swift:")):
            print(line.replace(str(root.parent),"<临时>")[:240],flush=True)
    if result.returncode:
        for line in [s for s in lines if " t =" in s][-10:]:
            print(line.strip()[:150],flush=True)
        raise RuntimeError("Xcode test failed")
    return lines


def inspect_shots(folder, family):
    names = ["Landscape","During-Account-Start","During-Account-Middle","During-Pop-Middle",
             "During-Privacy-Middle","During-SearchReturn-Middle","During-ExploreLeft-Release",
             "During-ExploreBack-Release","During-ExploreCancel-Release","SearchReturn","SearchWide"]
    names.extend(["During-ExploreLeft-Outgoing", "During-ExploreBack-Outgoing"])
    with TemporaryDirectory(prefix="NHReview-") as temp:
        for key in names:
            src = folder/(family+"-"+key+".png")
            if not src.is_file():
                continue
            out = Path(temp)/"review.jpg"
            subprocess.run(["sips","-Z","604","-s","format","jpeg",str(src),"--out",str(out)],
                           stdout=subprocess.DEVNULL,check=True)
            print("画面",key,flush=True)
            print("WINDOW_PREVIEW",key,base64.b64encode(out.read_bytes()).decode(),flush=True)


def verify_prompts(readings):
    required = ["Profile","Dark","DarkRevisit"]
    require([r["screen"] for r in readings]==required, "missing settings prompt")
    for row in readings:
        require(row["id"]=="settings-prompt", "wrong label")
        for key in ("dark","light","ratio"):
            row[key] = float(row[key])
        require(0<=row["dark"]<row["light"]<=1 and
                abs(row["ratio"]-(row["light"]+.05)/(row["dark"]+.05))<.001,
                "inconsistent luminance range")
        require(row["ratio"]>=4.5, row["screen"]+" 搜索提示对比度偏低")
    return readings


def verify_departure(record, key):
    """The incoming book alone can pass the movement/blank-screen checks."""
    # In the 144-column cover grid a new card 22..53 columns away from
    # center should still have an outgoing neighbour. Ignore the inter-card
    # gap and require visible artwork in a strip inside the OLD poster.
    move = record["movement"][key]
    points = [row["trailingPoints"] for row in move["samples"]
              if row["error"] <= 19 and 22 <= abs(row["dx"]) <= 53
              and move["startMS"] < row["ms"] < move["restingMS"]]
    require(points and key+"-Outgoing" in record["detailMS"],key+" 没有采到退场位置")
    require(min(points) >= 24,key+" 旧封面过早消失")
    return points


def measure(root, family, udid, attempt, args):
    work = root.parent
    report = work/f"{family}{attempt}.xcresult"
    video = work/f"{family}{attempt}.mov"
    output = work/f"{family}{attempt}"
    print("正在测试",family,"仅记录本次临时设备的画面",flush=True)
    start = time.time()
    movie = subprocess.Popen(["xcrun","simctl","io",udid,"recordVideo","--codec=h264","--mask=ignored",str(video)],
                             stdout=subprocess.DEVNULL,stderr=subprocess.PIPE,text=True)
    try:
        lines = xcode(root,["-destination","platform=iOS Simulator,id="+udid,"-resultBundlePath",str(report),
                            TEST,"test-without-building"])
    finally:
        if movie.poll() is None:
            movie.send_signal(signal.SIGINT)
        try:
            _, detail = movie.communicate(timeout=45)
        except subprocess.TimeoutExpired:
            movie.terminate()
            movie.wait(timeout=15)
            raise
    if movie.returncode:
        print(detail.replace(str(work),"<临时>")[:300])
    require(movie.returncode==0 and video.stat().st_size>0,"recordVideo")
    require(any("Executed 1 test, with 0 failures" in s for s in lines),"missing UI test")
    if args.without_preload:
        require(any("NH_NO_PRELOAD_OK" in line for line in lines), "missing preload switch")
    marks = [line.split("NH_EDGE ",1)[1].split() for line in lines if "NH_EDGE " in line]
    require([m[0] for m in marks]==list(SHOTS),"incomplete timeline")
    still_names = dict(SHOTS)
    if family == "iPad" and not args.preview:
        still_names["LandscapeTabs"] = "LandscapeTabs"
    attachments(report,family,output,still_names)
    anchors = [float(line.split("NH_SWITCH ",1)[1].strip())-start for line in lines if "NH_SWITCH " in line]
    require(len(anchors)==2,"expected the two timestamps around the appearance tap")
    tap = anchors[1]-anchors[0]
    require(0<tap<3, f"appearance tap interval {tap:.3f}s outside (0,3), cannot calibrate recording")
    times = {k:round(float(t)-start,3) for k,t in marks}
    times["switchMidpoint"] = sum(anchors)/2
    control, = [json.loads(s.split("NH_CONTROL ",1)[1]) for s in lines if "NH_CONTROL " in s]
    require(len(control)==8 and all(0<x<1 for x in control),"missing control frame")
    times.update({f"point{i}":v for i,v in enumerate(control)})
    (work/"times.json").write_text(json.dumps(times))
    subprocess.run([str(work/"frames"),str(video),str(output),family,str(work/"times.json")],check=True)
    record = json.loads((output/(family+".json")).read_text())
    if not args.preview:
        prompts = [json.loads(s.split("NH_PROMPT ",1)[1]) for s in lines if "NH_PROMPT " in s]
        print("搜索提示取色", family, [(t["screen"],round(float(t["ratio"]),2)) for t in prompts],flush=True)
        record["prompts"] = verify_prompts(prompts)
        (output/(family+".json")).write_text(json.dumps(record,sort_keys=True,separators=(",",":"))+"\n")
    print("同步校准",family,record["recordingOffsetMS"],"毫秒",flush=True)
    depths, = [json.loads(s.split("NH_EDGE_GEO ",1)[1]) for s in lines if "NH_EDGE_GEO " in s]
    if args.review:
        inspect_shots(output,family)
    if not args.preview and family=="iPhone":
        require(0<=depths[0]<48 and max(map(abs,depths[1:]))<=2,"landscape search alignment")
    require(set(record["movement"])=={"ExploreLeft","ExploreBack","ExploreCancel"},"missing gesture")
    for name,track in sorted(record["movement"].items()):
        marks=[(row["dx"],row["error"]) for row in track["samples"] if row["error"]<=19]
        print("横移",name,"采样",len(marks),"中间位置",track["intermediate"],flush=True)
    if not args.preview:
        for name,track in record["movement"].items():
            require(len(track["intermediate"])>=3 and name+"-Release" in record["detailMS"],name+" 瞬移或画面不足")
        for name in ("ExploreLeft", "ExploreBack"):
            print("旧封面退场",name,verify_departure(record,name),flush=True)
        require(not record["possibleBlankFrames"],"possible blank frames")
    require(set(record["examples"])=={"Profile","Scrolled","Returned","Account","Pop","Theme","Dark","DarkRevisit",
                                      "ExploreLeft","ExploreBack","ExploreCancel",
                                      "Landscape","Portrait","Recent","Privacy","SearchReturn","SearchWide","SearchRestored"},
            "unobserved transition")
    for name in ("Profile","Account","Appearance","Pop","Returned","Revisit","Dark","DarkRevisit","Portrait"):
        colors = record["stills"][name]
        print(f'{family} {name}: {colors}',flush=True)
        if not args.preview:
            require(max(colors)-min(colors)<=4,f"{family} {name}: visible band")
    require(record["count"]>=40,"no transition frames")
    print("PASS ",family,record["count"],"帧",record["possibleBlankFrames"],"帧建议复核",flush=True)
    if args.review and input("完成检查，按回车保存，输入 r 重拍 > ").strip()=="r":
        raise RuntimeError("manual review")
    args.output.mkdir(parents=True,exist_ok=True)
    for item in output.iterdir():
        # Keep the measured trace and relevant posters, not a second set
        # of identical settings, account, search and library screenshots.
        if (args.without_preload or args.swipes_only) and item.suffix == ".png" and "-Explore" not in item.name:
            continue
        require(item.suffix in {".json",".png"} and not (args.output/item.name).exists(),"unexpected result")
        shutil.copyfile(item,args.output/item.name)
    video.unlink()


def main():
    p = ArgumentParser(description=__doc__)
    p.add_argument("--devices",choices=["iphone","ipad","test"],default="test")
    p.add_argument("--preview",action="store_true",help="read-only 5.1 baseline, allow an existing edge defect")
    p.add_argument("--swipes-only",action="store_true",help="keep only the Explore frames and full trace")
    p.add_argument("--without-preload",action="store_true",help="turn off adjacent Explore cover preloading using the actual setting")
    p.add_argument("--output",type=Path,required=True)
    p.add_argument("--inspect",action="store_true")
    p.add_argument("--settle",action="store_true",help="wait for initial simulator setup load before recording")
    p.add_argument("--review",action="store_true",help="inspect selected frames and allow a fresh build before saving")
    args = p.parse_args()
    if args.preview and args.without_preload:
        p.error("only measure disabled preloading on the current build")
    args.inspect = args.inspect or args.review
    if args.output.exists() or (args.inspect and not sys.stdin.isatty()):
        p.error("use a new directory, and a terminal for --inspect")
    require(shutil.disk_usage(ROOT).free>6*1024**3,"temporary space")
    with exclusive(),TemporaryDirectory(prefix="NHEdges-") as temp:
        work = Path(temp)
        if args.preview:
            root = unpack_preview(PREVIEW,work)
        else:
            snapshot = work/"src.zip"
            subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(snapshot)],
                           cwd=ROOT,stdout=subprocess.DEVNULL,check=True)
            with ZipFile(snapshot) as archive:
                archive.extractall(work)
            root = work/"NHShelf-iOS"
        original = root/"UITests/NHShelfUITests.swift"
        suite = original.read_text()
        installed = json.loads(checked("list","runtimes","-j"))["runtimes"]
        runtime = max((r for r in installed if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                       and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
        def build(refresh=False):
            if refresh and not args.preview:
                for source in ("Features/Explore.swift","Features/Preferences.swift","Core/Exploration.swift"):
                    path = Path("NHShelf")/source
                    shutil.copyfile(ROOT/path, root/path)
            original.write_text(suite+"\n"+(ROOT/"Scripts/ProbePixels.swift").read_text()+"\n"+
                                (ROOT/"Scripts/ProbeEdges.swift").read_text())
            subprocess.run(["xcrun","--sdk","macosx","swiftc","-O","-swift-version","6","-parse-as-library",
                            str(ROOT/"Scripts/EdgeFrames.swift"),"-o",str(work/"frames")],check=True)
            subprocess.run([str(work/"frames"),"--self-test"],check=True)
            xcode(root,["-destination","generic/platform=iOS Simulator","build-for-testing"],without_preload=args.without_preload,legacy=args.preview)
        build()
        for model,family in zip(TARGETS,["iPhone","iPad"]):
            if args.devices not in {"test",family.lower()}:
                continue
            with device(model,runtime["identifier"],purpose="Edges") as udid:
                checked("bootstatus",udid,"-b")
                for attempt in range(6):
                    if args.settle:
                        settle(attempt == 0)
                    try:
                        measure(root,family,udid,attempt,args)
                        break
                    except (RuntimeError,subprocess.CalledProcessError) as error:
                        if not args.inspect:
                            raise
                        print(str(error).replace(str(work),"<临时>")[:200])
                        report = work/f"{family}{attempt}.xcresult"
                        if report.is_dir():
                            attachments(report,family,None,SHOTS)
                        if input("按 r 重试专项，按回车退出清理。").strip()!="r":
                            raise
                        build(refresh=True)
                else:
                    raise RuntimeError("retry limit")


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()
