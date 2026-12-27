#!/usr/bin/env python3
"""Alternate the two Debug builds on identical Mac search and page data."""
from argparse import ArgumentParser
from hashlib import sha256
from pathlib import Path
import os
import fcntl
import re
import shutil
from statistics import median
import subprocess
from tempfile import TemporaryDirectory

from upgrade import ROOT, BASELINE, unpack
from response_results import parse_mac, VERSIONS, require


def compile_at(path):
    cache = ROOT/".build/modules"
    cache.mkdir(parents=True,exist_ok=True)
    swift = ["xcrun","--sdk","macosx","swiftc","-swift-version","6","-strict-concurrency=complete",
             "-module-cache-path",str(cache),"-Onone","-DDEBUG","-parse-as-library"]
    sources = [str(p.relative_to(path)) for p in sorted((path/"NHShelf").rglob("*.swift"))]
    subprocess.run(swift+["-enable-testing","-emit-module","-emit-library","-module-name","NHShelf",
                           "-emit-module-path","NHShelf.swiftmodule","-o","libNHShelf.dylib"]+sources,cwd=path,check=True)
    subprocess.run(swift+["-I",".","-L",".","-lNHShelf",str(ROOT/"Scripts/ResponseStudy.swift"),
                          "-o","probe"],cwd=path,check=True)
    return {p.name:sha256(p.read_bytes()).hexdigest() for p in (path/"NHShelf/Resources").glob("*.png")}


def run(roots,temp,output):
    records = {v:[] for v in VERSIONS}
    manifest = []
    for i in range(5):
        for mode in (["search","off","on"] if i%2==0 else ["search","on","off"]):
            visit = VERSIONS if len(manifest)%4==0 else VERSIONS[::-1]
            for version in visit:
                folder = roots[version]
                result = subprocess.check_output(["./probe",mode],cwd=folder,text=True,
                         env=dict(os.environ,TMPDIR=str(temp),DYLD_LIBRARY_PATH=str(folder)))
                require(f"mode {mode} totalMS" in result, mode)
                records[version].append(result)
                manifest.append(f"round {i+1}  {version}  {mode}")
    stage = temp/"measure"
    stage.mkdir()
    (stage/"顺序.txt").write_text("\n".join(manifest)+"\n")
    for version,logs in records.items():
        file = stage/f"{version}-响应.txt"
        file.write_text("".join(logs))
        query = re.findall(r"query (.*?) count (\d+) medianMS (\d+) trials \[([0-9, ]+)\]",file.read_text())
        require(len(query)==25, "unexpected query count")
        current,readings = parse_mac(file)
        print(version,current,"image medians",{m:median(t[0] for t in values) for m,values in readings.items()},flush=True)
    shutil.copytree(stage,output)
    print("PASS  2 × 5 × 5 × 7 queries, 20 fresh image processes, 200 page changes",flush=True)


def main():
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("destination",type=Path)
    output = parser.parse_args().destination
    if output.exists():
        parser.error("请指定新的输出目录")
    with TemporaryDirectory(prefix="NHResponseStudy-") as t:
        temp = Path(t)
        roots={"1.4":unpack(BASELINE,temp/"old"),"1.5":temp/"new"}
        shutil.copytree(ROOT/"NHShelf",roots["1.5"]/"NHShelf",ignore=shutil.ignore_patterns("*.xcassets"))
        pictures = None
        for v,path in roots.items():
            hashes = compile_at(path)
            require(len(hashes)==4 and (pictures is None or hashes==pictures),"demo assets differ")
            pictures = hashes
            print("PASS  Debug",v,flush=True)
        # The measurement phase is short. Avoid running it at the same
        # time as our simulator suites or their Xcode compilers.
        tests = ROOT/".build/TestRuns"
        tests.mkdir(parents=True,exist_ok=True)
        with (tests/".lock").open("a") as lock:
            fcntl.flock(lock,fcntl.LOCK_SH)
            run(roots,temp,output)


if __name__ == "__main__":
    main()

