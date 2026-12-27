"""Replay additional local speech fields separately from the frozen 12-page benchmark."""
from argparse import ArgumentParser
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile
import json
import re
import shutil
import subprocess
import sys
from compare_ui import append, edit, exclusive, ROOT
from files_study import attachments
from upgrade_sim import PREVIEW, unpack_preview, require


def main():
    p = ArgumentParser(description=__doc__)
    p.add_argument("--preview",action="store_true")
    p.add_argument("--inspect-crops",action="store_true",help="observe intermediate Vision lines in the temporary copy")
    p.add_argument("--extra",action="store_true",help="measure the separate five follow-up pages")
    p.add_argument("--passes",action="store_true",help="inspect the current detector, one processing variant at a time")
    p.add_argument("--output",type=Path,required=True)
    args = p.parse_args()
    if args.extra and (args.inspect_crops or args.passes):
        p.error("--extra measures the full follow-up panels")
    if args.passes:
        if args.preview:
            p.error("per-pass comparison requires the new API")
        args.inspect_crops = True
    if args.output.exists():
        p.error("output exists")
    require(shutil.disk_usage(ROOT).free>6*1024**3,"temporary space")
    with exclusive(),TemporaryDirectory(prefix="NHRecovery-") as tmp:
        work = Path(tmp)
        if args.preview:
            root = unpack_preview(PREVIEW,work)
            tests = Path("Tests/ComicSamples.swift")
            current = (ROOT/tests).read_text()
            baseline = (root/tests).read_text()
            require(current.startswith(baseline),"fixture mismatch")
            (root/tests).write_text(current)
        else:
            snapshot = work/"project.zip"
            subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(snapshot)],
                           cwd=ROOT,stdout=subprocess.DEVNULL,check=True)
            with ZipFile(snapshot) as archive:
                archive.extractall(work)
            root = work/"NHShelf-iOS"
        append(root,"Tests/XcodeTests.swift","ProbeRecovery.swift",1)
        if args.extra:
            edit(root,"Tests/XcodeTests.swift","for scene in recoveryFixtures() {","for scene in additionalPanels() {")
        if args.inspect_crops:
            append(root,"Tests/XcodeTests.swift","ProbePasses.swift" if args.passes else "ProbeCrops.swift",1)
            edit(root,"NHShelf/Reader/PageTranslation.swift","private static func observations(","static func observations(")
        test = "testInspectCrops" if args.inspect_crops else "testSupplementalBalloons"
        if args.passes:
            test = "testInspectPasses"
        command = ["bash","Scripts/xcode.sh","iphone" if args.inspect_crops else "test","-only-testing:NHShelfTests/NHShelfTests/"+test]
        crops = []
        with subprocess.Popen(command,cwd=root,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,errors="replace") as job:
            rows = []
            family = None
            for line in job.stdout:
                if m:=re.match(r"正在测试 (iphone|ipad)",line):
                    family = m[1]
                if "NH_CROP " in line:
                    crops.append(line.split("NH_CROP ",1)[1].strip())
                if m:=re.search(r"NH_RECOVERY (\{.*\})",line):
                    rows.append(dict(device=family,**json.loads(m[1])))
                if any(k in line for k in ["正在测试","error:","** TEST","NH_RECOVERY ","Test Case '-["]):
                    print(line.replace(tmp,"<临时>").strip()[:220],flush=True)
        require(not job.returncode,"XCTest error")
        if args.inspect_crops:
            require(any(line.startswith("R1 first") for line in crops),"no region report")
            args.output.mkdir(parents=True)
            (args.output/"crops.txt").write_text("\n".join(crops)+"\n")
            print("PASS ",len(crops),"项裁切读数")
            return
        ids = {(s["device"],s["scene"],s["source"],s["enhanced"]) for s in rows}
        prefix, count = ("F",5) if args.extra else ("R",7)
        captures = {prefix+str(n):prefix+str(n) for n in range(1,count+1)}
        require(len(ids)==len(rows)==8*count and {s["scene"] for s in rows}==set(captures),"missing observations")
        for report in (root/".build/TestRuns").glob("*.xcresult"):
            family = report.name.split("-")[0]
            attachments(report,family,work/"snapshots",captures)
        require(len(list((work/"snapshots").glob("*.png")))==2*count,"missing images")
        shutil.copytree(work/"snapshots",args.output)
        (args.output/"readings.json").write_text(json.dumps(rows,ensure_ascii=False,indent=1))
        print("PASS ",len(rows),"次补识读数，",count,"张追加样张，都另计")


if __name__=="__main__":
    main()
