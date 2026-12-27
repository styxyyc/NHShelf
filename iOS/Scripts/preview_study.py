"""Count started and fulfilled 384px thumbnail tasks for the 5,000-page demo."""
from argparse import ArgumentParser
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from compare_ui import edit, exclusive, ROOT, SCRIPTS

METHOD = "-only-testing:NHShelfUITests/NHShelfUITests/testVeryLongPreview"
STAGES = ("strip", "expand", "drag", "return", "collapse", "end")


def instrument(root):
    app = "NHShelf/NHShelfApp.swift"
    with (root/app).open("a") as stream:
        stream.write("\n"+(SCRIPTS/"ProbePreview.swift").read_text())
    edit(root,app,"            .environment(accounts)",'''            .environment(accounts)
            .overlay(alignment: .bottomLeading) { PreviewReport().frame(width: 2, height: 2) }''')
    detail = "NHShelf/Features/Detail.swift"
    edit(root,detail,"                        previewsExpanded.toggle()",'''                        if !previewsExpanded { PreviewStats.shared.expand() }
                        previewsExpanded.toggle()''')
    art = "NHShelf/Design/ArtworkView.swift"
    edit(root,art,"    var reader = false","    var reader = false\n    var probePage = 0")
    edit(root,art,"ArtworkView(source: page.thumbnail, pixels: pixels)",
                  "ArtworkView(source: page.thumbnail, pixels: pixels, probePage: page.number)")
    request = "                let image = try await store.images.picture(source, pixels: pixels, intent: reader ? .reader : .artwork)"
    edit(root,art,request,"                if pixels == 384 && probePage > 0 { PreviewStats.shared.requests.append(probePage) }\n"+request)
    edit(root,art,"                shown = source",'''                shown = source
                if pixels == 384 && probePage > 0 { PreviewStats.shared.ready(page: probePage) }''')
    path = root/"UITests/NHShelfUITests.swift"
    text = path.read_text()
    first = text.index("    @MainActor func testVeryLongPreview()")
    last = text.index("\n    @MainActor func ",first+1)
    method=text[first:last]
    helper=r'''        func meter(_ stage: String) {
            Thread.sleep(forTimeInterval: 0.35)
            let status = element("probe-previews", in: app)
            guard let value = status.value as? String else { return XCTFail("missing preview meter") }
            print("NH_PREVIEW \(stage) \(value)")
        }
'''
    anchors = ['capture("详情 · 超长标题与首行")', 'XCTAssertFalse(thumbnail.exists)',
               'capture("详情 · 五千页展开")', 'XCTAssertEqual(target.frame.midY, position, accuracy: 2)',
               'XCTAssertFalse(one.exists)', 'app.navigationBars.firstMatch.buttons.firstMatch.tap()']
    for index,(name,tag) in enumerate(zip(STAGES,anchors)):
        assert method.count(tag)==1,tag
        line = "        "+tag
        read = f'        meter("{name}")'
        if index==0:
            read=helper+read
        method = method.replace(line, read+"\n"+line if index in (0,2,5) else line+"\n"+read)
    path.write_text(text[:first]+method+text[last:])


def validate(values):
    require = [v["phase"] for v in values]
    if require != list(STAGES):
        raise ValueError("missing stages: "+repr(require))
    for entry in values:
        if not (0 < entry["ready"] <= entry["completed"] <= entry["requests"] < 500 and
                entry["ready"] <= entry["distinct"] <= entry["requests"] and
                entry["readyMax"] <= entry["max"] <= 5_000):
            raise ValueError(entry)
    if (values[0]["max"] > 12 or values[1]["firstMS"] < 0 or values[2]["readyMax"] < 16
            or values[2]["distinct"] <= values[0]["distinct"] or values[4]["max"] >= 500
            or values[-1]["readyMax"] != 5_000):
        raise ValueError(values)


def main():
    parser=ArgumentParser(description=__doc__)
    parser.add_argument("--output",type=Path,help="new JSON file")
    args=parser.parse_args()
    if args.output and args.output.exists():
        parser.error("output already exists")
    if shutil.disk_usage(ROOT).free<6*1024**3:
        raise RuntimeError("temporary build space")
    with exclusive(),TemporaryDirectory(prefix="NHPreview-") as t:
        zipfile=Path(t)/"app.zip"
        subprocess.run([sys.executable,"-B",str(SCRIPTS/"package.py"),str(zipfile)],
                       cwd=ROOT,check=True,stdout=subprocess.DEVNULL)
        with ZipFile(zipfile) as src:
            src.extractall(t)
        root=Path(t)/"NHShelf-iOS"
        instrument(root)
        command=[sys.executable,"-B","Scripts/run_tests.py","test","-project","NHShelf.xcodeproj","-scheme",
                 "NHShelf","-derivedDataPath",str(Path(t)/"derived"),"-jobs","2",METHOD]
        values={}
        with subprocess.Popen(command,cwd=root,text=True,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,
                              errors="replace") as task:
            name=None
            for row in task.stdout:
                data=re.search(r"NH_PREVIEW (\w+) (\{.*\})",row)
                if row.startswith("正在测试 "):
                    name=row.split()[1].split("，")[0]
                    values[name]=[]
                if data and name:
                    values[name].append({"phase":data[1],**json.loads(data[2])})
                if data or any(k in row for k in ("正在测试 ","error:","Test Case ","** TEST")):
                    print(row.replace(t,"<temporary>")[:300].strip(),flush=True)
            if task.wait():
                raise SystemExit("long preview UI test failed")
        if set(values)!={"iphone","ipad"}:
            raise ValueError("missing device")
        for rows in values.values():
            validate(rows)
        if args.output:
            with args.output.open("x") as stream:
                json.dump(values,stream,ensure_ascii=False,indent=2)
                stream.write("\n")
        print("PASS  两机五千页缩略图按需加载、末页选取和重启恢复")


if __name__=="__main__":
    main()
