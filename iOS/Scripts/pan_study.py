"""Inspect display callbacks while flipping the offline exploration deck.
The collector is added to disposable simulator sources, never to an app build.
"""
from argparse import ArgumentParser
from pathlib import Path
from statistics import median
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import os
import plistlib
import time
import shutil
import subprocess
import sys
import signal

from bridge_sync import GUARD, TARGETS, checked, device, exclusive, require, stop
from compare_ui import edit, append, ROOT
from edges_study import current_load, settle, xcode
from upgrade_sim import PREVIEW, REVISION, CANDIDATE, BUNDLE, unpack_preview

STEPS = [1,-1,1,1,1,1,1,1,-1,1,1,-1,-1,-1,-1,-1,-1,-1]
TEST = "-only-testing:NHShelfUITests/NHShelfUITests/testExploreIntervals"


def stats(series):
    seq = sorted(series)
    require(len(seq)>0,"no timestamps")
    q = lambda n:round(seq[(len(seq)-1)*n//100]/1000,2)
    return {"count":len(seq),"medianMS":round(median(seq)/1000,2),"p95MS":q(95),"p99MS":q(99),
            "worstMS":q(100),"over25":sum(x>25000 for x in seq),"over50":sum(x>50000 for x in seq)}


def extract(trace, rounds):
    allgaps, drag, settle, released, events, updates, turns = [],[],[],[],[],[],[]
    require({v[1] for v in trace}==set(range(1,1+len(STEPS)*rounds)),"wrong number of swipes")
    for number, expected in enumerate(STEPS*rounds,1):
        group = [s for s in trace if s[1]==number]
        begin, = [e[0] for e in group if e[2]==1]
        end, = [e[0] for e in group if e[2]==3]
        done, = [e for e in group if e[2]==9]
        require(done[3]==expected and done[0]>=end>begin,"uncommitted or wrong gesture")
        updates.append(done[0]-end)
        ticks = [e[0] for e in group if e[2]==0 and e[0]<=end+400000]
        pan = [e[0] for e in group if e[2] in {1,2,3}]
        events += [b-a for a,b in zip(pan,pan[1:])]
        require(len(ticks)>5 and len(pan)>2 and ticks[-1]>end,"incomplete sample")
        step = []
        for a,b in zip(ticks,ticks[1:]):
            step.append(b-a)
            (drag if b<=end else settle).append(b-a)
        allgaps.extend(step)
        released.append(next(t for t in ticks if t>=end)-end)
        turns.append({"turn":number,"step":expected,"boundary":(number-1)%18 in [7,8,9,12],
                      "swipeMS":round((end-begin)/1000,2),"toFirstTickMS":round(released[-1]/1000,2),
                      "commandMS":round(updates[-1]/1000,2),**stats(step)})
    return {"display":stats(allgaps),"following":stats(drag),"settling":stats(settle),"events":stats(events),
            "toFirstTick":stats(released),"command":stats(updates),"turns":turns,"traceUS":trace}


def instrument(root, rounds, extra_tags=False):
    if extra_tags:
        # Keep the original six or eight demo tags, in their original order.
        # Add a distinct set on each card, on disk only in the test copy.
        marker = "        for i in tags.indices {"
        edit(root,"NHShelf/Core/DemoCatalog.swift",marker,r'''        for number in 1...40 {
            let code = 310000 + index * 100 + number
            tags.append(Tag(id: code, type: "tag", name: "分组-\(index)-\(number)"))
        }
''' + marker)
    view = "NHShelf/Features/Explore.swift"
    append(root,view,"ProbePanMeter.swift",rounds)
    append(root,"UITests/NHShelfUITests.swift","ProbePan.swift",rounds)
    edit(root,view,"let delta = pan.translation(in: window)\n        switch pan.state {",
         "let delta = pan.translation(in: window)\n        PanMeter.shared.event(pan.state,x:delta.x)\n        switch pan.state {")
    edit(root,view,"            ended(step, velocity)","            ended(step, velocity)\n            PanMeter.shared.finish(step)")


VERSIONS = {"5.1":"体验版","5.2":"修订体验版","5.3":"末次体验版","6":"正式版"}
STRIPS = {"HStack":"全部排版","LazyHStack":"按需排版"}


def trace_name(version):
    return "NH-Pan-Trace-"+version+".json" if version in STRIPS else "NH-Pan-Trace.json"


def strip_variant(root, version):
    # The two test binaries have the same bundle version. Write to different
    # trace names so a simulator that reuses one binary fails the study.
    view = "NHShelf/Design/TagRows.swift"
    source = (root/view).read_text()
    pattern = "if inline {\n            ScrollView(.horizontal) {\n                "
    old, = [v for v in STRIPS if pattern+v+"(" in source]
    edit(root,view,pattern+old+"(",pattern+version+"(")
    edit(root,"NHShelf/Features/Explore.swift",trace_name("6"),trace_name(version))


def build(work, version, runs, flags, extra_tags=False):
    work.mkdir()
    if version=="5.3":
        root = unpack_preview(CANDIDATE,work,candidate=True)
    elif version=="5.2":
        root = unpack_preview(REVISION,work,revision=True)
    elif version=="5.1":
        root = unpack_preview(PREVIEW,work)
    else:
        snapshot = work/"src.zip"
        subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(snapshot)],
                       cwd=ROOT,stdout=subprocess.DEVNULL,check=True)
        with ZipFile(snapshot) as archive:
            archive.extractall(work)
        root = work/"NHShelf-iOS"
    instrument(root,runs,extra_tags)
    if version in STRIPS:
        strip_variant(root,version)
    print("正在构建",version,flush=True)
    xcode(root,[*flags,"-destination","generic/platform=iOS Simulator","build-for-testing"])
    return root


def once(root, udid, family, version, runs, flags):
    print("正在测试",family,version,len(STEPS)*runs,"次滑动",flush=True)
    started = time.time()
    lines = xcode(root,[*flags,"-destination","platform=iOS Simulator,id="+udid,TEST,"test-without-building"])
    require(any("NH_PAN_PASS 8" in s for s in lines) and any("Executed 1 test, with 0 failures" in s for s in lines),"UI failed")
    app = Path(checked("get_app_container",udid,BUNDLE,"app")).resolve(strict=True)
    require(udid in app.parts,"unexpected simulator product")
    info = plistlib.loads((app/"Info.plist").read_bytes())
    build_number = "6" if version in STRIPS else version
    require(info["CFBundleVersion"]==build_number and info["CFBundleIdentifier"]==BUNDLE and
            info["CFBundleShortVersionString"]=="1.5.0","wrong build launched")
    data = Path(checked("get_app_container",udid,BUNDLE,"data")).resolve(strict=True)
    report = data/"Library/Caches"/trace_name(version)
    require(udid in data.parts and report.resolve().is_relative_to(data) and
            report.stat().st_mtime>=started,"stale trace or outside isolated install")
    result=extract(json.loads(report.read_text()),runs)
    print("PASS ",family,version,"松手",result["settling"],flush=True)
    return result["traceUS"]


def main():
    p = ArgumentParser(description=__doc__)
    p.add_argument("--devices",choices=["iphone","ipad","test"],default="test")
    p.add_argument("--runs",type=int,choices=range(1,6),default=2)
    snapshot_type = p.add_mutually_exclusive_group()
    snapshot_type.add_argument("--preview",action="store_true",help="use the verified 5.1 archive")
    snapshot_type.add_argument("--revision",action="store_true",help="use the verified 5.2 archive")
    snapshot_type.add_argument("--candidate",action="store_true",help="use the verified 5.3 archive")
    snapshot_type.add_argument("--compare",action="store_true",help="alternate builds in forward then reverse order in each disposable simulator")
    snapshot_type.add_argument("--strip-study",action="store_true",help="pair eager and lazy inline tags in a temporary iPad build")
    p.add_argument("--output",required=True,type=Path,help="new JSON file, or output folder for paired studies")
    p.add_argument("--with-candidate",action="store_true",help="include the verified 5.3 snapshot in --compare")
    p.add_argument("--optimized",action="store_true")
    p.add_argument("--settle",action="store_true",help="wait for initial simulator setup load and include aggregate CPU samples")
    p.add_argument("--extra-tags",action="store_true",help="add 40 synthetic tags per demo book in the disposable copy")
    args = p.parse_args()
    if args.with_candidate and not args.compare:
        p.error("--with-candidate requires --compare")
    version = "5.1" if args.preview else "5.2" if args.revision else "5.3" if args.candidate else "6"
    paired = args.compare or args.strip_study
    labels = STRIPS if args.strip_study else VERSIONS
    versions = list(labels) if paired else [version]
    if args.compare and not args.with_candidate:
        versions.remove("5.3")
    if args.strip_study and args.devices!="ipad":
        p.error("the tag strip requires a wide device, use --devices ipad")
    if paired and args.runs!=2:
        p.error("paired comparison requires two rounds")
    suffix = "-优化.json" if args.optimized else ".json"
    if args.extra_tags:
        suffix = "-长标签"+suffix
    files = {v:args.output/(labels[v]+suffix) if paired else args.output for v in versions}
    if any(f.exists() for f in files.values()):
        p.error("results exist")
    required_gib = 11 if args.with_candidate else 9 if paired else 6
    require(shutil.disk_usage(ROOT).free>required_gib*1024**3,"temporary space")
    with exclusive(),TemporaryDirectory(prefix="NHPan-") as folder:
        available = json.loads(checked("list","runtimes","-j"))["runtimes"]
        runtime = max((r for r in available if r["isAvailable"] and r["identifier"].split(".")[-1].startswith("iOS-")
                       and int(r["version"].split(".")[0])>=27),key=lambda r:tuple(map(int,r["version"].split("."))))
        flags = ["SWIFT_OPTIMIZATION_LEVEL=-O"] if args.optimized else []
        # Only used with a local simulator. Keep the four temporary builds
        # small without changing the architecture of the delivered product.
        if os.uname().machine=="arm64":
            flags.append("ARCHS=arm64")
        flags.append("COMPILER_INDEX_STORE_ENABLE=NO")
        per_launch = 1 if paired else args.runs
        roots={v:build(Path(folder)/v,v,per_launch,flags,args.extra_tags) for v in versions}
        results = {v:{} for v in versions}
        launches, load_samples = {}, {}
        for model,family in zip(TARGETS,["iPhone","iPad"]):
            if args.devices not in {"test",family.lower()}:
                continue
            # Balance order and allow the second family to start on the new
            # build. Each invocation reopens the same deterministic demo.
            order = versions if family=="iPhone" or args.strip_study else versions[::-1]
            launches[family] = order+order[::-1] if paired else order
            with device(model,runtime["identifier"],purpose="Pan") as udid:
                checked("bootstatus",udid,"-b")
                traces = {v:[] for v in versions}
                counts = {v:0 for v in versions}
                for number,v in enumerate(launches[family]):
                    if args.settle:
                        load = settle(number == 0)
                        load_samples.setdefault(family,[]).append(dict(build=v,before=load))
                    rows = once(roots[v],udid,family,v,per_launch,flags)
                    if args.settle:
                        load_samples[family][-1]["after"] = current_load()
                    # Times are relative to each launch. Only offset the turn
                    # identifier, never subtract timestamps from two launches.
                    for row in rows:
                        row[1] += counts[v]*len(STEPS)
                    traces[v].extend(rows)
                    counts[v] += per_launch
                for v in versions:
                    results[v][family] = extract(traces[v],args.runs)
        for v,f in files.items():
            f.parent.mkdir(parents=True,exist_ok=True)
            with f.open("x") as out:
                json.dump({"runs":args.runs,"preview":v=="5.1","optimized":args.optimized,
                           "build":"6" if args.strip_study else v, "strip":v if args.strip_study else None,
                           "launches":launches,"extraTagsPerBook":40 if args.extra_tags else 0,
                           "loadSamples":load_samples,"runtime":runtime["version"],"results":results[v]},out)
        print("PASS  已逐台核对版本、选择和回调",flush=True)


if __name__=="__main__":
    for item in GUARD:
        signal.signal(item,stop)
    main()
