"""离线比较固定候选池上的 Top 12。所有结果文件都要包含完整的 48 组。"""

import argparse
import json
from collections import Counter, defaultdict
from pathlib import Path
from statistics import mean

ROOT = Path(__file__).resolve().parent
SPLITS = {"all": range(48), "dev": range(32), "holdout": range(32, 48)}
FEEDS = ("daily", "favorites", "similarA", "similarB")
K = 12


def load_cases(path):
    try:
        rows = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as exc:
        raise ValueError(f"{path} 读取失败，{exc}") from exc
    if not isinstance(rows, list):
        raise ValueError(f"{path} 顶层应为数组")
    result = {}
    for index, row in enumerate(rows):
        cid = row.get("caseId") if isinstance(row, dict) else None
        if type(cid) is not int or cid not in SPLITS["all"]:
            raise ValueError(f"{path}[{index}] 的 caseId 必须是 0–47 的整数")
        if cid in result:
            raise ValueError(f"{path} 重复的 caseId {cid}")
        result[cid] = row
    missing = sorted(set(SPLITS["all"]) - result.keys())
    if missing:
        raise ValueError(f"{path} 缺少 caseId {missing}")
    return result


def validate(path, rows, pools):
    for cid, row in rows.items():
        for feed in FEEDS:
            ids = row.get(feed)
            where = f"{path} caseId={cid} {feed}"
            if not isinstance(ids, list) or len(ids) != K:
                raise ValueError(f"{where} 应为长度 {K} 的数组")
            if any(type(i) is not int for i in ids):
                raise ValueError(f"{where} 只能包含整数 ID")
            if len(set(ids)) != K:
                raise ValueError(f"{where} 存在重复 ID")
            unknown = sorted(set(ids) - pools[cid].keys())
            if unknown:
                raise ValueError(f"{where} 包含候选池外的 ID {unknown}")


def metrics(row, pool, topics, size):
    """对应 Checks/ChallengeStudy.cs 的 new.*。B 只参与换起点的两个指标。"""
    daily, fav, a, b = (row[key] for key in FEEDS)

    def overlap(left, right):
        return len(set(left).intersection(right)) / K

    def artists(ids):
        # 桌面端 Manga.Tag 将同一本书的多位署名合成一串。
        return [" · ".join(pool[i]["tags"].get("artist", [])) for i in ids]

    def distinct(ids):
        return len({name for name in artists(ids) if name.strip()})

    def adjacent(ids):
        names = artists(ids)
        return sum(x != "" and x == y for x, y in zip(names, names[1:])) / (K - 1)

    freq = Counter(topics[str(i)] for i in fav)
    affinity = sum(freq[t] for t in (0, 1, 2)) / K
    return {
        "daily.chart": sum(pool[i]["today"] > 0 or pool[i]["week"] > 0 for i in daily) / K,
        "favorites.affinity": affinity,
        f"favorites.{size}": affinity,
        "reading.overlappingSeed": sum(topics[str(i)] == 1 for i in a) / K,
        "reading.unfamiliarSeed": sum(topics[str(i)] == 9 for i in b) / K,
        "reading.crossSeed": overlap(a, b),
        "overlap.dailyFavorites": overlap(daily, fav),
        "overlap.favoritesReading": overlap(fav, a),
        "overlap.dailyReading": overlap(daily, a),
        "artists.favorites": distinct(fav),
        "artists.reading": distinct(a),
        "adjacent": mean(adjacent(ids) for ids in (fav, daily, a)),
        "maxTopic": max(freq.values()),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("results", type=Path, nargs="*", help="额外结果文件，始终对照 desktop.json")
    parser.add_argument("--split", choices=SPLITS, default="all", help="仅影响汇总，仍会校验所有组")
    args = parser.parse_args()
    selected = SPLITS[args.split]
    paths = [ROOT / "desktop.json", *args.results]
    columns = []
    try:
        cases = load_cases(ROOT / "cases.json")
        labels = load_cases(ROOT / "labels.json")
        pools = {cid: {book["id"]: book for book in case["candidates"]} for cid, case in cases.items()}
        for path in paths:
            rows = load_cases(path)
            validate(path, rows, pools)
            scores = defaultdict(list)
            for cid in selected:
                values = metrics(rows[cid], pools[cid], labels[cid]["topics"], len(cases[cid]["favorites"]))
                for key, value in values.items():
                    scores["new." + key].append(value)
            columns.append(scores)
    except ValueError as exc:
        parser.error(str(exc))
    except (KeyError, TypeError, AttributeError) as exc:
        parser.error(f"请检查 cases.json 和 labels.json 的字段及 ID 对应关系，{exc}")

    print(f"{args.split} · {len(selected)} 组模拟数据 · Top {K} · 比例为 0–1，作者数和 maxTopic 为均值")
    if args.split == "holdout":
        print("此分组来自公开固定样本，不能视为独立盲测。")
    widths = [max(12, len(path.name)) for path in paths]
    print(f"{'metric':<32} {'n':>3}", *(p.name.rjust(w) for p, w in zip(paths, widths)))
    for key in sorted(columns[0]):
        print(f"{key:<32} {len(columns[0][key]):>3}",
              *(f"{mean(col[key]):{w}.4f}" for col, w in zip(columns, widths)))


if __name__ == "__main__":
    main()
