#!/usr/bin/env python3
"""Compare the two revisions with identical, test-only instrumentation.
All source changes, debug products and test attachments stay in a temporary
folder. Only metrics and results for the bundled synthetic pages are exported.
"""
import argparse
from collections import deque
from contextlib import contextmanager
import fcntl
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile
from upgrade import BASELINE, ROOT, unpack

SCRIPTS = ROOT / "Scripts"
SUITE = "NHShelfUITests/NHShelfUITests/"
FLAGS = ["-only-testing:" + SUITE + name for name in ("testProfileLargeShelf","testProfileReader")]


def edit(folder, file, old, new):
    path = folder / file
    text = path.read_text()
    if text.count(old) != 1:
        raise ValueError("unexpected source shape " + file + " " + old[:80])
    path.write_text(text.replace(old, new))


def append(folder, file, script, runs):
    with (folder / file).open("a") as out:
        out.write("\n" + (SCRIPTS / script).read_text().replace("PROBE_RUNS", str(runs)))


def limit_temporary_build(root):
    # Keep isolated rebuilds from filling the swap volume before tests start.
    edit(root,"Scripts/run_tests.py",'"xcodebuild", *common, "-configuration"',
         '"xcodebuild", "-jobs", "2", "OTHER_SWIFT_FLAGS=$(inherited) -j2", '
         '"COMPILER_INDEX_STORE_ENABLE=NO", *common, "-configuration"')


def instrument(work, legacy, runs, vision=False, single=None):
    if legacy:
        root = unpack(BASELINE,work)
    else:
        snapshot = work / "src.zip"
        subprocess.run([sys.executable,"-B",str(SCRIPTS/"package.py"), str(snapshot)],check=True)
        with zipfile.ZipFile(snapshot) as package:
            package.extractall(work)
        root = work / "NHShelf-iOS"
    limit_temporary_build(root)
    if vision:
        suite = "Tests/XcodeTests.swift"
        if legacy:
            append(root,suite,"../Tests/ComicSamples.swift",runs)
        append(root,suite,"ProbeVision.swift",runs)
        edit(root,suite, "let modes = trial.isMultiple(of: 2) ? Array(PROBE_MODES.reversed()) : PROBE_MODES",
             "let modes = [false]" if legacy or single=="default" else
             "let modes = [true]" if single=="enhanced" else
             "let modes = trial.isMultiple(of: 2) ? [true,false] : [false,true]")
        if legacy:
            edit(root,suite,"drawing,source:.japanese,enhanced:enhanced","drawing,source:.japanese")
        return root
    app = "NHShelf/NHShelfApp.swift"
    append(root,app,"ProbeMeters.swift",runs)
    append(root,"UITests/NHShelfUITests.swift","ProbeInterface.swift",runs)
    edit(root,app,"struct NHShelfApp: App {","struct NHShelfApp: App {\n    init() { ProbeMeters.shared.start() }")
    edit(root,app,"            .environment(accounts)",'''            .environment(accounts)
            .overlay(alignment: .bottomLeading) { ProbeReport().frame(width: 2, height: 2) }''')
    demo = "NHShelf/Core/DemoCatalog.swift"
    edit(root,demo,"        var library = Library()",'''        var library = Library()
        let bench = ProcessInfo.processInfo.arguments
        if bench.contains("-ProbeShelf") {
            for i in 1...5020 {
                library.markFavorite(syncCard(i), true, now: Date(timeIntervalSince1970: Double(5030-i)))
            }
            library.lastTab = HomeTab.shelf.rawValue
            library.shelfSection = .favorites
            return library
        }
        if bench.contains("-ProbeReader") {
            library.settings.translation = ReaderTranslationOptions(enabled: bench.contains("-TranslateProbe"),
                                                                     source: .traditional)
            library.settings.mode = .single
        }''')
    edit(root,demo,"let art = index == 0 ?",'''let art = index == 1 && ProcessInfo.processInfo.arguments.contains("-ProbeReader") ?
            [12,13,14,12,13,14,12] : index == 0 ?''')
    tile = r'.accessibilityIdentifier("book-\(card.id.key)")'
    edit(root,"NHShelf/Design/BookshelfViews.swift",tile,
         tile+".onAppear { ProbeMeters.shared.tile(card.id.key) }")
    shelf = "NHShelf/Features/Shelf.swift"
    method = "    private func items(in page: ShelfSection) -> [Entry] {\n"
    edit(root,shelf,method,method+'''        let begin = CACurrentMediaTime()
        defer {
            if page == .favorites && page == section {
                ProbeMeters.shared.lookup(begin, typing: !query.isEmpty)
            }
        }
''')
    if legacy:
        edit(root,shelf,"        store.library.shelf(page, folder:", "        return store.library.shelf(page, folder:")
    mark = "        .accessibilityHidden(page != section)"
    edit(root,shelf,mark,mark+'''
        .onScrollPhaseChange { _, next in
            if page == section { ProbeMeters.shared.dragging(next == .interacting || next == .decelerating) }
        }''')
    hero = "Button { store.read(card, book: book) } label:" if legacy else "Button { if let start { start() } else { store.read(card, book: book) } } label:"
    edit(root,"NHShelf/Features/Detail.swift",hero,hero.replace("Button { ","Button { ProbeMeters.shared.reader(); ",1))
    mark = "        addSubview(picture)"
    edit(root,"NHShelf/Reader/PagedSurface.swift",mark,mark+"\n        ProbeMeters.shared.register(picture, page: page.number)")
    mark = "final class PageScroller: UIScrollView, UIScrollViewDelegate {"
    edit(root,"NHShelf/Reader/PagedSurface.swift",mark,mark+"""
    func scrollViewWillBeginDragging(_ scrollView: UIScrollView) {
        ProbeMeters.shared.startTurn()
    }""")
    mark = "        let task = session.dataTask(with: request)"
    edit(root,"NHShelf/Network/HTTP.swift",mark,"        ProbeMeters.requests.withLock { $0.network += 1 }\n"+mark)
    ocr = root / "NHShelf/Reader/PageTranslation.swift"
    method = re.search(r"@concurrent static func recognize\(_ image: CGImage, source: ReaderLanguage\?[^{}]+?\{",ocr.read_text())[0]
    edit(root,str(ocr.relative_to(root)),method,method+"\n        ProbeMeters.requests.withLock { $0.recognition += 1 }")
    return root


@contextmanager
def exclusive():
    directory = ROOT / ".build/TestRuns"
    directory.mkdir(exist_ok=True,parents=True)
    with (directory/".lock").open("a") as lock:
        fcntl.flock(lock,fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


def export_reference(root, target, revision, layouts):
    """Retain only named, synthetic lettering pages from the short-lived fixtures."""
    target.mkdir(parents=True,exist_ok=True)
    for report in (root/".build/TestRuns").glob("*.xcresult"):
        family = report.name.split("-")[0]
        if family not in {"iphone","ipad"}:
            raise ValueError("unexpected simulator result")
        with tempfile.TemporaryDirectory(prefix="NHReference-") as temp:
            dest = Path(temp)/"export"
            subprocess.run(["xcrun","xcresulttool","export","attachments","--path",str(report),
                            "--output-path",str(dest)],stdout=subprocess.DEVNULL,check=True)
            for group in json.loads((dest/"manifest.json").read_text()):
                if not group.get("testIdentifier","").endswith("/testProfileJapanese()"):
                    continue
                for item in group["attachments"]:
                    name = item["suggestedHumanReadableName"].split("_")[0]
                    match = re.fullmatch(r"NH-lettering-(default|enhanced)-([DH][1-7])",name)
                    if not match or item.get("isAssociatedWithFailure"):
                        continue
                    key = (revision,family,match[1],match[2])
                    if key not in layouts or "picture" in layouts[key]:
                        raise RuntimeError("unmatched lettering result")
                    file = "-".join(key) + ".png"
                    content = (dest / Path(item["exportedFileName"]).name).read_bytes()
                    if not content.startswith(b"\x89PNG\r\n\x1a\n"):
                        raise RuntimeError("expected PNG attachment")
                    with (target / file).open("xb") as output:
                        output.write(content)
                    layouts[key]["picture"] = file



def replay_apple(root, folder):
    """Replay only recorded Mac reader output for a matching simulator input.
    This is not a translation service and never enters either app target."""
    import base64
    import hashlib
    read = lambda name: json.loads((folder/name).read_text(encoding="utf-8"))
    meta = read("conditions.json")
    study = read("lowLatency-1.json")
    inputs = read("inputs.json")
    if (meta["input"] != hashlib.sha256((folder/"inputs.json").read_bytes()).hexdigest()
            or meta["reusedModule"] or study["availability"] != "installed"
            or study["preference"] != "lowLatency" or study["trial"] != 1
            or len(study["pages"]) != 100 or len(inputs) != 100):
        raise ValueError("require full installed-system study")
    values = {}
    for source, reply in zip(inputs,study["pages"]):
        path = source["path"]
        if path not in ("iphone-default","iphone-enhanced","ipad-default","ipad-enhanced"):
            continue
        if any(source[k]!=reply[k] for k in ("id","path")):
            raise ValueError("unexpected reply order")
        for region in source["regions"]:
            uid = path+"-"+region["key"]
            text = region["text"]
            translated = reply["captions"].get(region["key"],"")
            if uid in values or "\ufffd" in translated or translated and (not text or not translated.strip()):
                raise ValueError("invalid recorded segment "+uid)
            values[uid] = [text,translated]
    if len(values)!=80:
        raise ValueError("missing translation samples")
    fixture = base64.b64encode(json.dumps(values,ensure_ascii=False).encode()).decode("ascii")
    path = "Tests/XcodeTests.swift"
    edit(root,path,"var layouts: [(JapanesePanel,[PageCaption],Bool)] = []",
         '''let recorded = try JSONDecoder().decode([String:[String]].self,
            from: XCTUnwrap(Data(base64Encoded:"''' + fixture + '''")))
        let device = UIDevice.current.userInterfaceIdiom == .pad ? "ipad" : "iphone"
        var layouts: [(JapanesePanel,[PageCaption],Bool)] = []''')
    edit(root,path,"return PageCaption(original:block,translation:page.regions[n].meaning)",
         r'''let uid = device + (enhanced ? "-enhanced-" : "-default-") + page.name + "." + String(n+1)
                            guard let pair = recorded[uid],
                                  pair[0] == block.text.filter({ !$0.isWhitespace }) else {
                                XCTFail("No matching Mac input for " + uid)
                                return nil
                            }
                            guard let translated = PageCaption.usableText(pair[1]) else { return nil }
                            return PageCaption(original:block,translation:translated)''')
    edit(root,path,"let layout: [String:Any] = [",r'''let layout: [String:Any] = [
                    "texts": captions.map(\.translation), "visible": labels.compactMap(\.text),''')
    edit(root,path,"let record = try JSONSerialization.data(withJSONObject:layout,options:[.sortedKeys])",
         '''XCTAssertEqual(try PictureCodec.png(image), try PictureCodec.png(page.make()))
                XCTAssertEqual(overlaps,0)
                XCTAssertEqual(crop,0)
                XCTAssertTrue(labels.allSatisfy { $0.font.pointSize >= 11 })
                let record = try JSONSerialization.data(withJSONObject:layout,options:[.sortedKeys])''')


def compare(args):
    dataset = []
    layouts = {}
    visits = [(version,mode) for version in args.revisions
              for mode in (["default","enhanced"] if version=="1.5" and args.isolate else [None])]
    for revision, single in visits:
        if shutil.disk_usage(ROOT).free < 6 * 1024**3:
            raise RuntimeError("insufficient free space for isolated build")
        with tempfile.TemporaryDirectory(prefix="NHResponse-") as t:
            work = Path(t)
            root = instrument(work, revision=="1.4",args.runs,args.vision,single)
            if args.apple_replay:
                replay_apple(root,args.apple_replay)
            family = None
            if args.dry_run:
                print("PASS ",revision,"instrumentation")
                continue
            if args.build_only:
                command = ["xcodebuild","-quiet","-jobs","2","-project","NHShelf.xcodeproj","-scheme","NHShelf",
                           "-derivedDataPath",str(work/"DerivedData"),"-configuration","Debug",
                           "-destination","generic/platform=iOS Simulator","OTHER_SWIFT_FLAGS=$(inherited) -j2","build-for-testing"]
            else:
                flags = ["-only-testing:NHShelfTests/NHShelfTests/testProfileJapanese"] if args.vision else FLAGS
                command = ["bash","Scripts/xcode.sh",args.devices,*flags]
            print("测量版本",revision,single or "",flush=True)
            recent = deque(maxlen=16)
            with subprocess.Popen(command,cwd=root,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,
                                  text=True,errors="replace") as child:
                for line in child.stdout:
                    if " t =" in line:
                        recent.append(line.strip()[:225])
                    head = re.match(r"正在测试 (iphone|ipad)",line)
                    if head:
                        family = head[1]
                    match = re.search(r"NH_VISION (\{.*\})",line)
                    if match:
                        dataset.append(dict(version=revision,device=family,**json.loads(match[1])))
                    layout = re.search(r"NH_LETTERING (\{.*\})",line)
                    if layout:
                        row = dict(version=revision,device=family,**json.loads(layout[1]))
                        key = (revision,family,row["mode"],row["page"])
                        if key in layouts:
                            raise RuntimeError("duplicate layout result")
                        layouts[key] = row
                    data = re.search(r"NH_RESPONSE mode=(shelf|on|off) trial=(\d+) launchMS=(\d+) (\{.*\})",line)
                    if data:
                        dataset.append(dict(version=revision,device=family,mode=data[1],trial=int(data[2]),
                                            launchMS=int(data[3]),**json.loads(data[4])))
                    if "error: -[" in line:
                        print("\n".join(recent), flush=True)
                    if any(key in line for key in ("NH_RESPONSE mode=","error:","Test Case '-[", "正在测试","** TEST", "Executed ")):
                        print(revision,line.strip()[:1200],flush=True)
            if child.returncode:
                raise RuntimeError("isolated comparison failed for " + revision)
            if args.build_only:
                print("PASS ",revision,"build-for-testing")
            elif args.lettering:
                export_reference(root,args.lettering,revision,layouts)
    if not (args.dry_run or args.build_only):
        families = ["iphone","ipad"] if args.devices == "test" else [args.devices]
        expected = {(v,d,m,r) for v in args.revisions for d in families for m in ("shelf","off","on") for r in range(1,args.runs+1)}
        actual = {(row["version"],row["device"],row["mode"],row["trial"]) for row in dataset}
        if args.vision:
            pages = [f"D{n}" for n in range(1,8)] + [f"H{n}" for n in range(1,6)]
            expected = {(v,d,mode,trial,page) for v in args.revisions for d in families
                        for mode in (["default","enhanced"] if v=="1.5" else ["default"])
                        for trial in range(1,args.runs+1) for page in pages}
            actual = {(r["version"],r["device"],r["mode"],r["trial"],r["page"]) for r in dataset}
            for family in families:
                for page in pages:
                    ids = {r["sha256"] for r in dataset if r["device"]==family and r["page"]==page}
                    if len(ids)!=1:
                        raise RuntimeError(f"image mismatch {family} {page}")
            keys = {(version,device,mode,page) for version,device,mode,_,page in expected}
            if set(layouts)!=keys or args.lettering and any("picture" not in row for row in layouts.values()):
                raise RuntimeError("incomplete lettering report")
            for row in dataset:
                if row["trial"]==1:
                    key = (row["version"],row["device"],row["mode"],row["page"])
                    row["layout"] = {k:v for k,v in layouts[key].items() if k not in row}
        if expected!=actual or len(dataset)!=len(actual):
            raise RuntimeError("missing or repeated measurements")
        with args.output.open("x") as stream:
            json.dump(dataset,stream,indent=2)
            stream.write("\n")
        print("PASS ",len(dataset),"samples")


if __name__=="__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--runs",type=int,default=3,choices=range(1,8))
    p.add_argument("--devices",default="test",choices=["iphone","ipad","test"])
    p.add_argument("--revisions",choices=["1.4","1.5"],nargs="+",default=["1.4","1.5"])
    p.add_argument("--output",type=Path)
    p.add_argument("--lettering",type=Path,help="new folder to export annotated synthetic pages with --vision")
    p.add_argument("--vision",action="store_true",help="compare Vision on 12 hand-annotated pages in a separate run")
    p.add_argument("--isolate",action="store_true",help="fresh simulator test process per OCR strategy")
    p.add_argument("--apple-replay",type=Path,help="Apple study output to replay in the current simulator lettering layer")
    p.add_argument("--dry-run",action="store_true")
    p.add_argument("--build-only",action="store_true")
    args = p.parse_args()
    if args.apple_replay and (not args.vision or args.revisions!=["1.5"] or args.runs!=1 or not args.lettering):
        p.error("use --apple-replay with --vision --revisions 1.5 --runs 1 --lettering NEW_FOLDER")
    if args.isolate and not args.vision:
        p.error("--isolate requires --vision")
    if args.lettering and (not args.vision or args.lettering.exists()):
        p.error("--lettering requires --vision and a new directory")
    if args.dry_run or args.build_only:
        compare(args)
    elif args.output is None or args.output.exists():
        p.error("--output must designate a new file")
    else:
        with exclusive():
            compare(args)

