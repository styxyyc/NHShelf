"""Post-hoc metrics only. Run after generation with a fixed external benchmark."""
import argparse
import json
from math import log2
from pathlib import Path
from statistics import mean


def by_case(path):
    rows = json.loads(path.read_text(encoding="utf-8-sig"))
    return {row["caseId"]: row for row in rows}


def measure(ids, targets):
    assert len(ids) == len(set(ids)) == 12 and targets
    bits = [int(key in targets) for key in ids]
    weights = [1 / log2(2 + i) for i in range(len(bits))]
    ideal = sum(weights[:min(12, len(targets))])
    return sum(bits[:3]) / 3, sum(bits) / 12, sum(x*y for x, y in zip(bits, weights)) / ideal


def main():
    parser = argparse.ArgumentParser(description="按推荐位置复核模拟池的排序输出")
    parser.add_argument("benchmark", type=Path)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("current", type=Path)
    args = parser.parse_args()
    cases = by_case(args.benchmark / "cases.json")
    labels = by_case(args.benchmark / "labels.json")
    old = by_case(args.baseline)
    new = by_case(args.current)
    assert len(cases) == 48 and cases.keys() == labels.keys() == old.keys() == new.keys()
    for feed, target in [("daily", None), ("favorites", {0, 1, 2}), ("similarA", {1}), ("similarB", {9})]:
        before, after = {}, {}
        for number in sorted(cases):
            rows = cases[number]["candidates"]
            if target is None:
                matches = {r["id"] for r in rows if r.get("today", 0) > 0 or r.get("week", 0) > 0}
            else:
                matches = {int(key) for key, topic in labels[number]["topics"].items() if topic in target}
            before[number] = measure(old[number][feed], matches)
            after[number] = measure(new[number][feed], matches)
        print(feed)
        for index, name in enumerate(["P@3", "P@12", "nDCG@12"]):
            a, b = (mean(row[index] for row in values.values()) for values in (before, after))
            print(f"  {name:<9} {a:.4f} → {b:.4f}")
        delta = {n: round(12 * (after[n][1] - before[n][1])) for n in before}
        print("  前 12 项命中数下降的组", [(n, d) for n, d in delta.items() if d < 0] or "无")


if __name__ == "__main__":
    main()
