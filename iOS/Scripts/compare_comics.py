#!/usr/bin/env python3
"""Build both revisions in isolation. Alternate fresh processes on the same labelled pages."""
from argparse import ArgumentParser
from pathlib import Path
from tempfile import TemporaryDirectory
import hashlib
import json
import os
import re
import shutil
import statistics
import subprocess
import zipfile
from upgrade import BASE_DIGEST

ROOT = Path(__file__).resolve().parents[1]
study = ROOT / "Scripts/ComicStudy.swift"
parser = ArgumentParser()
parser.add_argument("baseline", type=Path, help="untouched source ZIP (1.4.0)")
parser.add_argument("output", type=Path)
parser.add_argument("--rounds", type=int, default=6)
parser.add_argument("--holdout", action="store_true")
parser.add_argument("--optimized", action="store_true")
parser.add_argument("--diagnose", action="store_true", help="also measure the new layout with retries off")
args = parser.parse_args()
if not 2 <= args.rounds <= 20:
    parser.error("choose between 2 and 20 repetitions")
args.baseline = args.baseline.resolve()
args.output = args.output.resolve()
if not args.baseline.is_file() or hashlib.sha256(args.baseline.read_bytes()).hexdigest() != BASE_DIGEST:
    parser.error("需要原始 1.4.0 (5) 源码包")
if args.output.exists() and (not args.output.is_dir() or any(args.output.iterdir())):
    parser.error("provide an empty output directory")
args.output.mkdir(parents=True, exist_ok=True)
os.chdir(ROOT)
cache = ROOT / ".build/modules"
cache.mkdir(parents=True, exist_ok=True)
compiler = ["xcrun", "--sdk", "macosx", "swiftc", "-swift-version", "6", "-module-cache-path", str(cache),
            "-strict-concurrency=complete", "-parse-as-library", "-DDEBUG", "-O" if args.optimized else "-Onone"]


def build(folder):
    files = sorted(str(path) for path in folder.glob("NHShelf/**/*.swift"))
    if len(files) < 40:
        raise RuntimeError("incomplete source snapshot")
    subprocess.run(compiler + ["-enable-testing", "-emit-module", "-emit-library", "-module-name", "NHShelf",
                    "-emit-module-path", "NHShelf.swiftmodule", "-o", "libNHShelf.dylib"] + files, cwd=folder, check=True)
    feature = ["-DCURRENT_READER"] if folder.name != "1.4" else []
    subprocess.run(compiler + feature + ["-I", ".", "-L", ".", "-lNHShelf", str(study), str(ROOT / "Tests/ComicSamples.swift"), "-o", "probe"], cwd=folder, check=True)


def snapshot(folder, tag):
    if tag == "1.4":
        with zipfile.ZipFile(args.baseline) as archive:
            for name in archive.namelist():
                if name.startswith("NHShelf-iOS/NHShelf/") and name.endswith(".swift"):
                    path = folder / Path(name).relative_to("NHShelf-iOS")
                    if folder.resolve() not in path.resolve().parents:
                        raise ValueError("unexpected source path")
                    path.parent.mkdir(parents=True, exist_ok=True)
                    path.write_bytes(archive.read(name))
    else:
        shutil.copytree(ROOT / "NHShelf", folder / "NHShelf",
                        ignore=shutil.ignore_patterns("*.xcassets", "Resources", "*.png"))


def digest(folder):
    return {f.name: hashlib.sha256(f.read_bytes()).hexdigest() for f in sorted(folder.iterdir())}


def measure(folder, group, run, tag):
    pages = folder / group
    cmd = ["./probe", str(pages)]
    if group == "复测":
        cmd.append("--holdout")
    if tag == "1.5-basic":
        cmd.append("--first-pass")
    out = subprocess.check_output(cmd, cwd=folder, text=True)
    total = next(line for line in out.splitlines() if line.startswith("total "))
    print(group, run, tag, total, flush=True)
    (args.output / f"{group}-{run:02d}-{tag}.txt").write_text(out, encoding="utf-8")
    return digest(pages), {value: int(re.search(value+r"=(\d+)", total).group(1))
                           for value in ["firstMS","medianMS","peakBytes","missed","edits","verticalReversed",
                                         "crossed","bubbleInversions","blankFalse"]}


with TemporaryDirectory(prefix="nh-comics-") as temp:
    revisions = ("1.4", "1.5")
    locations = {tag: Path(temp) / tag for tag in revisions}
    for tag, folder in locations.items():
        snapshot(folder, tag)
    for tag, folder in locations.items():
        build(folder)
        print("PASS  build", tag, flush=True)
    if args.diagnose:
        revisions = revisions + ("1.5-basic",)
        locations["1.5-basic"] = locations["1.5"]
    summary = {}
    for group in (["开发","复测"] if args.holdout else ["开发"]):
        pages = None
        stats = {tag: [] for tag in revisions}
        for number in range(args.rounds):
            for tag in (revisions if number % 2 == 0 else revisions[::-1]):
                digest_value, values = measure(locations[tag], group, number + 1, tag)
                if pages is None:
                    pages = digest_value
                if digest_value != pages:
                    raise RuntimeError("different input pages")
                stats[tag].append(values)
        medians = {tag: {k: statistics.median(row[k] for row in runs) for k in runs[0]} for tag, runs in stats.items()}
        summary[group] = {"sha256": pages, "median": medians, "runs": stats}
        print(group, medians, flush=True)
    (args.output / "summary.json").write_text(json.dumps(summary, ensure_ascii=False, indent=2)+"\n", encoding="utf-8")

