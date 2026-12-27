#!/usr/bin/env python3
"""Repeat the fixed offline ranking study using two verified, separate builds.
No user library or remote service. Evaluation starts after both rankings exist.
"""
import argparse
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import re
from statistics import mean
import subprocess
import sys
from tempfile import TemporaryDirectory

from upgrade import BASELINE, ROOT, unpack

FEEDS = ("daily","favorites","similarA","similarB")


def write(folder, filename, command, cwd):
    result = subprocess.run(command, cwd=cwd, check=True, text=True, stdout=subprocess.PIPE)
    with (folder/filename).open("x",encoding="utf-8") as dst:
        dst.write(result.stdout)
    print("PASS ",filename,flush=True)


def rows(file):
    cases = json.loads(file.read_text(encoding="utf-8-sig"))
    data = {r["caseId"]:r for r in cases}
    if len(cases)!=48 or set(data)!=set(range(48)):
        raise ValueError("expected all 48 fixed cases")
    return data


def compare(cases, original, revised):
    result = {}
    for name in FEEDS:
        for split, indexes in [("dev",range(32)),("holdout",range(32,48)),("all",range(48))]:
            section = {}
            matching = sum(a==b for i in indexes for a,b in zip(original[i][name],revised[i][name]))
            section["unchangedPositions"] = matching
            section["total"] = len(indexes)*12
            for revision, data in (("1.4",original),("1.5",revised)):
                duplicates = 0
                languages = Counter()
                dominant = []
                artists = []
                overlap = []
                for i in indexes:
                    ids = data[i][name]
                    available = {b["id"]:b["tags"] for b in cases[i]["candidates"]}
                    if len(ids)!=12 or set(ids)-available.keys():
                        raise ValueError("ranking outside the common pool")
                    duplicates += len(ids)-len(set(ids))
                    artists.append(len({a for j in ids for a in available[j].get("artist",[])}))
                    languages.update(lang for j in ids for lang in available[j].get("language",[]))
                    distribution = Counter(lang for b in cases[i]["favorites"] for lang in b["tags"].get("language",[]))
                    best = [lang for lang,count in distribution.items() if count==max(distribution.values())]
                    if len(best)==1:
                        dominant.append(sum(best[0] in available[j].get("language",[]) for j in ids)/12)
                    neighbors = set().union(*(data[i][f] for f in FEEDS if f!=name))
                    overlap.append(len(neighbors.intersection(ids))/12)
                section[revision] = {
                    "withinListDuplicates":duplicates,
                    "meanDistinctListedArtists":round(mean(artists),4),
                    "languageTags":dict(languages),
                    "shareMatchingUniqueLeadingFavoriteLanguage":round(mean(dominant),5) if dominant else None,
                    "casesWithUniqueLanguage":len(dominant),
                    "shareAlsoInAnotherFeed":round(mean(overlap),5),
                }
            result[f"{name}-{split}"] = section
    return result


def local_study(project, temp, output, label):
    # Reuse the exact module list declared by each revision of study.sh.
    script = (project/"Scripts/study.sh").read_text()
    match = re.search(r"core=\(NHShelf/Core/\{([A-Za-z0-9_,]+)\}\.swift\)",script)
    if not match:
        raise ValueError("unexpected module list")
    sources = ["NHShelf/Core/"+name+".swift" for name in match[1].split(",")]
    binary = temp/("local-"+label)
    cache = ROOT/".build/modules"
    cache.mkdir(parents=True,exist_ok=True)
    cmd = ["xcrun","--sdk","macosx","swiftc","-O","-whole-module-optimization","-swift-version","6",
           "-parse-as-library","-module-cache-path",str(cache),*sources,str(ROOT/"Scripts/LocalRankingStudy.swift"),
           "-o",str(binary)]
    subprocess.run(cmd,cwd=project,check=True)
    write(output,label+"-本机候选.txt",[str(binary)],project)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("benchmark",type=Path,help="project's supplied offline benchmark directory")
    p.add_argument("output",type=Path,help="new output directory")
    p.add_argument("--local-only",action="store_true",help="run the synthetic local-candidate study only")
    args=p.parse_args()
    benchmark, out = args.benchmark.resolve(), args.output.resolve()
    source = benchmark/"cases.json"
    signature = sha256(source.read_bytes()).hexdigest()
    out.mkdir(parents=True,exist_ok=False)
    with TemporaryDirectory(prefix="nh-rank-") as t:
        old=unpack(BASELINE,Path(t))
        for label,project in [("1.4",old),("1.5",ROOT)]:
            local_study(project,Path(t),out,label)
            if args.local_only:
                continue
            trial = out/(label+".json")
            cmd = ["bash","Scripts/study.sh"]
            write(out,label+"-压力.txt",cmd,project)
            write(out,label+"-生成.txt",cmd+[str(source),str(trial)],project)
            if not trial.is_file() or signature!=sha256(source.read_bytes()).hexdigest():
                raise ValueError("inconsistent benchmark data")
    if args.local_only:
        return
    rankings = [str(out/(label+".json")) for label in ("1.4","1.5")]
    for part in ["dev","holdout","all"]:
        write(out,part+".txt",[sys.executable,"-B",str(benchmark/"evaluate.py"),*rankings,"--split",part],ROOT)
    write(out,"位置.txt",[sys.executable,"-B","Scripts/ranking_quality.py",str(benchmark),*rankings],ROOT)
    summary = compare(rows(source),*(rows(Path(r)) for r in rankings))
    with (out/"分布.json").open("x",encoding="utf-8") as dst:
        json.dump(dict(casesSHA256=signature,slices=summary),dst,ensure_ascii=False,indent=2)
        dst.write("\n")
    total = sum(v["unchangedPositions"] for k,v in summary.items() if k.endswith("-all"))
    print("PASS  2304 个位置，其中",total,"个位置不变",flush=True)


if __name__=="__main__":
    main()

