"""Cross-check the fixed Mac Apple translation trials, without invoking a model."""
from argparse import ArgumentParser
from collections import Counter
import hashlib
import json
from pathlib import Path
from statistics import median

from apple_study import require, sources, STRATEGIES


def summarize(folder,ocr=None):
    def read(name):
        return json.loads((folder/name).read_text("utf-8"))

    inp = read("inputs.json")
    meta = read("conditions.json")
    require(not meta["reusedModule"] and meta["runs"]==3, "use the optimized three-round study")
    require(meta["input"]==hashlib.sha256((folder/"inputs.json").read_bytes()).hexdigest(), "source digest")
    require(meta["probe"]==hashlib.sha256(Path(__file__).with_name("ProbeApple.swift").read_bytes()).hexdigest(), "probe changed")
    require(inp==sources(ocr or folder.parent), "OCR input changed")
    unique = {b["text"] for page in inp for b in page["regions"] if b["text"]}
    require(len(unique)==meta["distinct"], "distinct text count")
    output = {}
    raw = {}
    all_glossaries = []
    damage = []
    for pref in STRATEGIES:
        trials = []
        for n in range(1,4):
            data = read(f"{pref}-{n}.json")
            pages = data["pages"]
            require((data["trial"],data["preference"],data["availability"])==(n,pref,"installed"), "trial metadata")
            require(len(pages)==len(inp) and set(data["direct"])==unique,"response size")
            returned = {}
            latency = []
            omitted = []
            valid = 0
            for source,answer in zip(inp,pages):
                path, name = source["path"],source["id"]
                require((path,name)==(answer["path"],answer["id"]), "page order")
                allowed = {b["key"]:b["text"] for b in source["regions"] if b["text"]}
                require(answer["captions"].keys()<=allowed.keys(), "caption mismatch")
                valid += len(allowed)
                for key,original in allowed.items():
                    value = answer["captions"].get(key)
                    if value is not None:
                        require(value.strip() and "\ufffd" not in value and value!=original, "unusable caption")
                    else:
                        omitted.append(path+"-"+key)
                    returned[path+"-"+key] = value
                if allowed:
                    latency.append(answer["milliseconds"])
            damaged = sorted(k for k,v in data["direct"].items() if "\ufffd" in v)
            damage.extend(damaged)
            raw[pref,n] = (data["direct"],returned)
            all_glossaries.append(data["glossary"])
            trials.append({"firstMS":round(latency[0],2), "laterMedianMS":round(median(latency[1:]),2),
                           "laterPages":len(latency)-1, "readerMiB":round(data["appPeakBytes"]/2**20,2),
                           "directMS":round(data["directMS"],2),"damagedDirectInputs":damaged,
                           "attempted":valid, "returned":valid-len(omitted),"omitted":omitted})
        output[pref] = trials
    for i,kind in enumerate(["raw","reader"]):
        grouped = [v[i] for v in raw.values()]
        keys = set(grouped[0])
        require(all(set(g)==keys for g in grouped), "key sets")
        output[kind+"Changed"] = sorted(k for k in keys if len({d[k] for d in grouped})>1)
    output["glossariesAgree"] = all(d==all_glossaries[0] for d in all_glossaries)
    output["damagedDirectTotal"] = dict(Counter(damage))
    return output


if __name__=="__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("directory",type=Path)
    parser.add_argument("--ocr",type=Path,help="OCR source folder, defaults to the study’s parent")
    opts = parser.parse_args()
    result = summarize(opts.directory,opts.ocr)
    (opts.directory/"汇总.json").write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print("PASS  两种系统翻译策略的三轮逐段核对，已记录缺失、损坏及不同的返回值")

