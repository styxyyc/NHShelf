"""Run native audits, contrast samples or the settings text size checks."""
from argparse import ArgumentParser
from contextlib import nullcontext
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from compare_ui import exclusive, limit_temporary_build, ROOT

SCREENS = "发现 详情 预览 续读 跳页 探索 书架 下载 我的 发现大字深色 续读大字深色".split()
SUITE = "-only-testing:NHShelfUITests/NHShelfUITests/testAuditReadingPath"
TAB_SCREENS = ["无栏", "三栏", "五栏", "原生搜索"]
SEARCH_SCREENS = ["浅色", "深色", "大字浅色", "大字深色"]


def prepare_paper(work,root):
    paper = work/"TestWhitePaper.png"
    probe = root/"Scripts/ProbePaper.swift"
    binary = work/"paper"
    subprocess.run(["xcrun","--sdk","macosx","swiftc","-swift-version","6","-parse-as-library",
                    "-module-cache-path",str(ROOT/".build/modules"),str(probe),"-o",str(binary)],check=True)
    subprocess.run([str(binary),str(paper)],check=True)
    # Replace the atlas only in the temporary build. No code in the
    # application is changed and the user's artwork stays untouched.
    target = root/"NHShelf/Resources/Shelf.png"
    if target.is_symlink() or not target.resolve().is_relative_to(work.resolve()) or not target.is_file():
        raise ValueError("expected an isolated illustration atlas")
    shutil.copyfile(paper,target)


def prepare_control(root, option, view_name, filename):
    # Only the separately selected control run gets this alternate UI.
    app = root/"NHShelf/NHShelfApp.swift"
    view = "MainTabs(store: store).environment(store).id(store.identity)"
    source = app.read_text()
    if source.count(view) != 1:
        raise ValueError("unexpected app root")
    control = (root/"Scripts"/filename).read_text()
    branch = ('if ProcessInfo.processInfo.arguments.contains("-NHShelfUITests") && '
              f'ProcessInfo.processInfo.arguments.contains("{option}") '
              '{ ' + view_name + ' } else { ' + view + ' }')
    app.write_text(source.replace(view,branch)+"\n"+control)


def audit(work, args):
    archive = work/"src.zip"
    subprocess.run([sys.executable,"-B",str(ROOT/"Scripts/package.py"),str(archive)],
                   cwd=ROOT,check=True,stdout=subprocess.DEVNULL)
    with ZipFile(archive) as package:
        package.extractall(work)
    root = work/"NHShelf-iOS"
    limit_temporary_build(root)
    if args.paper:
        prepare_paper(work,root)
    test = SUITE.replace("testAuditReadingPath","testWhitePageControls") if args.paper else SUITE
    if args.search_fields:
        test = SUITE.replace("testAuditReadingPath","testSearchHintContrast")
    if args.settings_type:
        test = SUITE.replace("testAuditReadingPath","testSettingsTypeRange")
    if args.system_tabs:
        prepare_control(root,"-TestNativeTabs","NativeTabSample()","ProbeSystemTabs.swift")
        test = SUITE.replace("testAuditReadingPath","testAuditSystemTabs")
    if args.cover_actions:
        prepare_control(root,"-CheckCoverAccess","CheckCoverAccess().environment(store).id(store.identity)",
                        "ProbeBookActions.swift")
        test = SUITE.replace("testAuditReadingPath","testSystemCoverActions")
    with (root/"UITests/NHShelfUITests.swift").open("a") as suite:
        suite.write("\n" + (root/"Scripts/ProbePixels.swift").read_text())
        script = "ProbePaper.swift" if args.paper else "ProbeAccessibility.swift"
        if args.settings_type:
            script = "ProbeType.swift"
        suite.write("\n" + (root/"Scripts"/script).read_text())
    if args.build_only:
        subprocess.run(["xcodebuild","-quiet","-jobs","2","-project","NHShelf.xcodeproj","-scheme","NHShelf",
                        "-derivedDataPath",str(work/"derived"),"-configuration","Debug",
                        "-destination","generic/platform=iOS Simulator","OTHER_SWIFT_FLAGS=$(inherited) -j2",
                        "build-for-testing"],cwd=root,check=True)
        name = "纯白页" if args.paper else "搜索提示" if args.search_fields else "系统无障碍"
        if args.cover_actions:
            name = "封面辅助操作"
        print("PASS  XCUITest","设置字号" if args.settings_type else name,"检查编译")
        return 0
    results = {}
    family = None
    with subprocess.Popen(["bash","Scripts/xcode.sh",args.devices,test],cwd=root,stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT,text=True,errors="replace") as child:
        for line in child.stdout:
            device = re.match(r"正在测试 (iphone|ipad)",line)
            if device:
                family = device[1]
                results[family] = {"screens":[],"issues":[]}
            count = re.search(r"Executed 1 test, with (\d+) failures? \((\d+) unexpected\)",line)
            if count and family:
                results[family]["failures"] = int(count[1])
                results[family]["unexpected"] = int(count[2])
            issue = re.search(r"NH_AX_ISSUE (\{.*\})",line)
            screen = re.search(r"NH_AX_SCREEN (\S+)",line)
            paper = re.search(r"NH_PAPER (\{.*\})",line)
            hint = re.search(r"NH_SEARCH (\{.*\})",line)
            sample = re.search(r"NH_CONTROL (\{.*\})",line)
            ink = re.search(r"NH_INK (\{.*\})",line)
            commands = re.search(r"NH_COMMAND (\d+) hidden=(true|false) nodes=(\d+) matches=(\d+) (.+)",line)
            if commands and args.cover_actions:
                row = {"sequence":int(commands[1]),"private":commands[2]=="true","nodes":int(commands[3]),
                       "matches":int(commands[4]),"actions":commands[5].strip().split("|")}
                results[family]["screens"].append(row)
                print("封面操作",family,*row["actions"],flush=True)
            elif ink and args.settings_type:
                row = json.loads(ink[1])
                for key in ("width","height","expectedWidth"):
                    row[key] = float(row[key])
                results[family]["screens"].append(row)
                print("实际字形",family,row["size"],row["id"],round(row["width"],2),round(row["height"],2),flush=True)
            elif sample:
                row = json.loads(sample[1])
                for key in ("dark","light","ratio"):
                    row[key] = float(row[key])
                results[family].setdefault("samples",[]).append(row)
                print("取色",family,row["screen"],row["id"],round(row["ratio"],2),flush=True)
            elif paper or hint:
                row = json.loads((paper or hint)[1])
                if hint:
                    limit = 3 if row["screen"].startswith("大字") else 4.5
                else:
                    limit = 4.5 if row["screen"]=="Default" and row["id"] in {"reader-return","reader-confirm","reader-page"} else 3
                row["limit"] = limit
                for key in ("dark","light","ratio"):
                    row[key] = float(row[key])
                if row["ratio"]<limit:
                    results[family]["issues"].append(row)
                results[family]["screens"].append(row)
                print(family,row["screen"],row["id"],round(row["ratio"],2),flush=True)
            elif issue:
                row = json.loads(issue[1])
                results[family]["issues"].append(row)
                print(family,row["page"],row["short"],row["id"],row["label"][:40],row["frame"],flush=True)
            elif screen:
                results[family]["screens"].append(screen[1])
                print("已检查",family,screen[1],flush=True)
            elif any(word in line for word in ("** TEST","error:", "正在测试", "Executed 1 test")):
                print(line.replace(str(work),"<临时构建>")[:225].strip(),flush=True)
    families = {"iphone","ipad"} if args.devices == "test" else {args.devices}
    def complete(row):
        if row.get("unexpected") != 0:
            return False
        if args.settings_type:
            expected = [(size,control) for size in ("L","XXXL","AX1","AX5") for control in ("haptics","version")]
            return (row.get("failures")==0 and not row["issues"] and
                    [(r["size"],r["id"]) for r in row["screens"]]==expected and
                    all(r["width"]>0 and r["height"]>0 for r in row["screens"]))
        if args.cover_actions:
            return (row.get("failures")==0 and not row["issues"] and
                    [(r["sequence"],r["private"],r["matches"],len(r["actions"])) for r in row["screens"]] ==
                    [(1,False,1,14),(2,True,1,9)])
        if args.system_tabs:
            return row["screens"] == TAB_SCREENS and row.get("failures") == len(row["issues"])
        if args.search_fields:
            expected = [(screen,key) for screen in SEARCH_SCREENS for key in ("书架","下载","我的")]
            return (row.get("failures")==0 and
                    [(r["screen"],r["id"]) for r in row["screens"]]==expected and
                    all(r["frame"] and r["prompt"] for r in row["screens"]))
        if not args.paper:
            return (row["screens"] == SCREENS and row.get("failures") == len(row["issues"]) and
                    {"continue-all","language-mark","read-book","jump-confirm","explore-read",
                     "settings-prompt","settings-last","settings-version"}.issubset(
                        {sample["id"] for sample in row.get("samples",())}))
        if row.get("failures") != 0:
            return False
        buttons = "close bookmark actions pages settings page confirm return".split()
        expected = {(s,"reader-"+b) for s in ["AX","Default"] for b in buttons}
        return len(row["screens"])==16 and {(r["screen"],r["id"]) for r in row["screens"]}==expected
    if set(results) != families or not all(complete(row) for row in results.values()):
        raise SystemExit("画面、取色或 XCTest 失败计数不完整，未生成完整报告")
    findings = sum(len(row["issues"]) for row in results.values())
    if args.output:
        args.output.parent.mkdir(parents=True,exist_ok=True)
        with args.output.open("x") as file:
            json.dump(results,file,ensure_ascii=False,indent=2)
            file.write("\n")
    if args.cover_actions:
        print("PASS  已核对普通与隐私两种状态的封面辅助操作及排序",len(results),"台，独立于完整系统审计")
    elif args.settings_type:
        print("设置页字形实测", sum(len(r["screens"]) for r in results.values()),
              "处，不含系统审计。Xcode 退出码", child.returncode)
    else:
        summary = "搜索提示低于参考线" if args.search_fields else "纯白页低于参考线" if args.paper else "系统检查发现"
        print(summary,findings,"项，未过滤。Xcode 退出码",child.returncode)
    return child.returncode or (1 if findings else 0)


if __name__=="__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("--devices",choices=["iphone","ipad","test"],default="test")
    parser.add_argument("--build-only",action="store_true")
    study = parser.add_mutually_exclusive_group()
    study.add_argument("--system-tabs",action="store_true",help="control with 0, 3 and 5 native tabs and a standalone system search field")
    study.add_argument("--cover-actions",action="store_true",help="verify the order of custom cover actions in normal and private modes")
    study.add_argument("--search-fields",action="store_true",help="sample three native search fields in light and dark modes at two sizes")
    study.add_argument("--settings-type",action="store_true",help="measure rendered haptics and version text at four system sizes")
    study.add_argument("--paper",action="store_true",help="sample controls over a white reader page instead of running the native audit")
    parser.add_argument("--output",type=Path,help="new file for native audit results, including findings")
    options = parser.parse_args()
    if options.output and options.output.exists():
        parser.error("output file already exists")
    if shutil.disk_usage(ROOT).free < 6*1024**3:
        parser.error("insufficient space for temporary build")
    with (nullcontext() if options.build_only else exclusive()),TemporaryDirectory(prefix="NHAudit-") as temp:
        sys.exit(audit(Path(temp),options))

