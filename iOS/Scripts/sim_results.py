"""Export known synthetic captures from passing cases. Retain first failures in the report."""
from argparse import ArgumentParser
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

from screen_labels import names, pad_only
from select_simulators import family_for
from test_inventory import case_results, declared_cases, verified_cases

parser = ArgumentParser(description=__doc__)
parser.add_argument("results", nargs="+", type=Path)
parser.add_argument("--output", type=Path, required=True)
parser.add_argument("--retest", type=Path, action="append", default=[],
                    help="同版、同机型和系统，整轮结束后仅对全部失败方法复测的通过记录。保留原始失败。")
parser.add_argument("--lettering",type=Path,help="导出自制日文样张和简繁转换嵌字的命名附件")
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
reports = []
families = set()
command = ["xcrun", "xcresulttool"]
expected = declared_cases(Path(__file__).resolve().parents[1])


def read_run(bundle):
    if not bundle.is_dir() or bundle.suffix != ".xcresult":
        parser.error(f"无效的测试结果 {bundle}")
    summary = json.loads(subprocess.check_output(command + ["get", "test-results", "summary", "--path", str(bundle)]))
    if summary["skippedTests"] or summary["expectedFailures"]:
        raise SystemExit(f"不接受跳过或预期失败 {bundle.name}")
    device, = [item["device"] for item in summary["devicesAndConfigurations"]]
    target = family_for(device["modelName"])
    if target is None or int(device["osVersion"].split(".")[0]) < 27:
        raise SystemExit(f"测试机型或版本不符 {device['modelName']} · {device['osVersion']}")
    family = "iPhone" if target == "iphone" else "iPad"
    report = {key: summary[key] for key in ["result", "passedTests", "failedTests", "skippedTests", "expectedFailures", "totalTestCount"]}
    report["device"] = {key: device[key] for key in ("modelName", "osVersion", "osBuildNumber", "platform", "architecture")}
    report["started"] = datetime.fromtimestamp(summary["startTime"]).astimezone().isoformat(timespec="milliseconds")
    report["finished"] = datetime.fromtimestamp(summary["finishTime"]).astimezone().isoformat(timespec="milliseconds")
    report["tests"] = case_results(bundle,report["totalTestCount"])
    failed = {k for k,v in report["tests"].items() if v["result"] == "Failed"}
    if {x["testIdentifierString"] for x in summary["testFailures"]} != failed:
        raise ValueError(f"Xcode 失败清单不匹配 {bundle.name}")
    return family, report


supplements = {}
for bundle in args.retest:
    family, retry = read_run(bundle)
    if family in supplements or retry["result"] != "Passed":
        raise ValueError("每个系列只接受一份完整通过的复测")
    supplements[family] = (bundle, retry)

for bundle in args.results:
    family, report = read_run(bundle)
    if family in families:
        parser.error("请为每个目标机型提供一份完整测试结果。")
    families.add(family)
    attempts = [(bundle, report)]
    if family in supplements:
        extra, report["retest"] = supplements.pop(family)
        attempts.append((extra, report["retest"]))
    verified_cases(report, expected, include_retests=bool(args.retest))
    report["screenshots"] = {}
    lettering = {"嵌字验证 · 译文": "Traditional-Overlay.png", "嵌字验证 · 原图": "Traditional-Source.png",
                 "日文识别与策略": "Vision.txt"}
    for kind, count in (("D",7),("H",5)):
        for index in range(1,count+1):
            label = f"{kind}{index}"
            lettering[f"日文参考嵌字-{label}"] = label+".png"
            lettering[f"日文输入原稿-{label}"] = "Source-"+label+".png"
    for bundle, attempt in attempts:
        with tempfile.TemporaryDirectory() as tmp:
            dest = Path(tmp) / "attachments"
            subprocess.run(command + ["export", "attachments", "--path", str(bundle), "--output-path", str(dest)],
                           check=True, stdout=subprocess.DEVNULL)
            for test in json.loads((dest / "manifest.json").read_text()):
                identifier = test.get("testIdentifier", "")
                # Do not take any capture, even a successful early step, from a failed method.
                if attempt["tests"].get(identifier, {}).get("result") != "Passed":
                    continue
                if args.lettering and identifier in ("ReaderSurfaceTests/testJapaneseComicLayout()",
                                                    "ReaderSurfaceTests/testAutomaticLetteringWithVision()"):
                    args.lettering.mkdir(parents=True,exist_ok=True)
                    for item in test.get("attachments",[]):
                        label = item["suggestedHumanReadableName"].split("_")[0]
                        if label not in lettering or item.get("isAssociatedWithFailure"):
                            continue
                        source = dest / Path(item["exportedFileName"]).name
                        output = args.lettering / (family+"-"+lettering.pop(label))
                        if source.suffix != output.suffix:
                            raise SystemExit(f"附件类型与预期不符 {label}")
                        if output.suffix == ".png" and source.read_bytes()[:8] != b"\x89PNG\r\n\x1a\n":
                            raise SystemExit(f"无效的 PNG {label}")
                        shutil.copyfile(source,output)
                if not identifier.startswith("NHShelfUITests/test"):
                    continue
                for item in test.get("attachments", []):
                    label = item.get("suggestedHumanReadableName", "").split("_")[0]
                    if item.get("isAssociatedWithFailure") or label not in names:
                        continue
                    path = dest / Path(item["exportedFileName"]).name
                    data = path.read_bytes()
                    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
                        raise SystemExit(f"无法识别的截图格式 {path.suffix}")
                    width, height = struct.unpack(">II", data[16:24])
                    filename = f"{family}-{names[label]}.png"
                    output = args.output / filename
                    shutil.copyfile(path, output)
                    report["screenshots"][filename] = {
                        "label": label, "width": width, "height": height,
                        "sha256": sha256(data).hexdigest(),
                    }
    if args.lettering and lettering:
        raise SystemExit(f"{family} 缺少嵌字证据 {sorted(lettering)}")
    missing = set(names) - {item["label"] for item in report["screenshots"].values()}
    if family == "iPhone":
        missing -= pad_only
    if missing:
        raise SystemExit(f"未找到所有 NHshelf 界面测试原图 {bundle.name} {sorted(missing)}")
    print(f"PASS  {family} 全量通过 {report['passedTests']}，初次失败 {report['failedTests']}，"
          f"复测通过 {report.get('retest',{}).get('passedTests',0)}，截图 {len(report['screenshots'])} 张")
    reports.append(report)
if supplements:
    raise ValueError("复测缺少对应的全量结果")
(args.output / "results.json").write_text(json.dumps(reports, ensure_ascii=False, indent=2) + "\n")
