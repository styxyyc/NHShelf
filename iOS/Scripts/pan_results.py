"""Recompute exploration timings from the isolated simulator callback traces."""
from argparse import ArgumentParser
from pathlib import Path
import json
from statistics import median
from pan_study import STRIPS, VERSIONS, extract, require, stats


def summaries(series):
    turns, timestamps = series["turns"], series["traceUS"]
    require(len(turns) == 36, "two complete rounds required")
    settling, late = [], []
    long_gaps = [0, 0, 0]
    for turn in turns:
        rows = [r for r in timestamps if r[1]==turn["turn"]]
        end, = [r[0] for r in rows if r[2]==3]
        ticks = [r[0] for r in rows if r[2]==0]
        require(len(ticks)>5 and ticks==sorted(ticks), "unordered callbacks")
        gaps = [(b,b-a) for a,b in zip(ticks,ticks[1:])]
        current = [(dt,t-dt-end) for t,dt in gaps if end<t<=end+400000]
        require(bool(current), "no post-release samples")
        # Classify only the longest gap for each affected turn. max(key=...)
        # returns the first matching interval in case of ties.
        duration, start = max(current, key=lambda item:item[0])
        if duration>50000:
            long_gaps[0 if start<0 else 1 if start<50000 else 2] += 1
        settling.append(duration)
        late += [dt for t,dt in gaps if t>end+400000]
    return {
        "longGapStarts":long_gaps,
        "medianWorst":round(median(settling)/1000,2),
        "slowTurns":sum(x>50000 for x in settling),
        "firstRound":stats(settling[:18]),
        "secondRound":stats(settling[18:]),
        "late":stats(late),
        "batch":stats([x for x,t in zip(settling,turns) if t["boundary"]]),
        "ordinary":stats([x for x,t in zip(settling,turns) if not t["boundary"]])
    }


def read(path, preview, optimized, extra_tags=0, families=None):
    data = json.loads(path.read_text())
    require(data["runs"]==2 and data["preview"]==preview and data["optimized"]==optimized,"run type")
    require(data.get("extraTagsPerBook",0)==extra_tags,"tag fixture")
    require(set(data["results"])==(families or {"iPhone","iPad"}),"devices")
    for family,series in data["results"].items():
        require(extract(series["traceUS"],data["runs"])==series, "callback report "+family)
        summary = summaries(series)
        require(summary["batch"]["count"]==8 and summary["ordinary"]["count"]==28, "boundary count")
        series.update(summary)
    return data


def tag_comparison(folder):
    suffix = "-长标签-优化.json"
    if not any((folder/(n+suffix)).exists() for n in STRIPS.values()):
        return []
    order = list(STRIPS)+list(STRIPS)[::-1]
    parts = ["## 平板较长的标签行","",
             "检查额外标签对滑动的影响。用同一版临时源码，每本书在原有的 6 或 8 个标签之外增加 40 个不同的标签。保留名称、计数、链接和滚动。唯一调整的布局参数是仅对探索页横向标签行使用 HStack 或 LazyHStack。这次定位发生在后续调整封面松手动画之前，结果用于比较两种标签布局，不能和正式版计时直接合并。","",
             "使用同一台临时 iPad，每组重新启动应用并完成 18 次手势，依次为全部排版、按需排版、按需排版、全部排版。编译打开 Swift 优化。两种版本分别核对安装的构建号、回调文件名和新写入的时间。每次前后翻动均检查封面和固定阅读键。主机同期有索引和模拟器系统进程活动，单轮极值可能有较大波动。","",
             "| 取得方式 | 前 18 次最长间隔中位数 | 后 18 次最长间隔中位数 | 松手最慢 | 超过 50 毫秒的翻动 |","|---|---:|---:|---:|---:|"]
    for variant,label in STRIPS.items():
        name = label+suffix
        item = read(folder/name,False,True,extra_tags=40,families={"iPad"})
        require(item["strip"]==variant and item["build"]=="6" and item["launches"]=={"iPad":order},"strip metadata")
        result = item["results"]["iPad"]
        parts.append(f'| [{label}]({name}) | {result["firstRound"]["medianMS"]:.2f} | '
                     f'{result["secondRound"]["medianMS"]:.2f} | {result["settling"]["worstMS"]:.2f} | {result["slowTurns"]}/36 |')
    return parts+[""]


def launch_load(pair, versions):
    measured = [(v, data) for v,data in zip(versions,pair) if data.get("loadSamples")]
    if not measured:
        return []
    lines = ["### 各轮开始和结束时的主机负载","",
             "单位为占用的 CPU 核心数，1 表示占满一个核心。按进程路径估算模拟器及其服务所占部分。首轮至少等 30 秒，并检查连续三次模拟器用量不超过 1.2、全机不超过 55%。后续每次只需一次达标。首轮等到 180 秒或后续等到 60 秒时，取样返回后即开测。计入全部慢样本。只在前后取样，不代表手势进行时的瞬时负载。","",
             "| 设备 | 顺序 | 构建 | 等待秒数 | 采样条件 | 开始前全机 | 开始前模拟器 | 完成后全机 | 完成后模拟器 |",
             "|---|---:|---|---:|---|---:|---:|---:|---:|"]
    paired = len(measured[0][1]["launches"]["iPhone"]) > 1
    if paired:
        reference = measured[0][1]["loadSamples"]
        require(len(measured)==len(pair) and all(r["loadSamples"]==reference for r in pair),
                "inconsistent load records in paired run")
        measured = measured[:1]
    for version,data in measured:
        for family in ["iPhone","iPad"]:
            trials = data["loadSamples"][family]
            order = data["launches"][family]
            require([trial["build"] for trial in trials]==order and (paired or order==[version]),
                    "load records out of order")
            for index,trial in enumerate(trials,1):
                wait = trial["before"]
                readings = wait["readings"]
                require(readings and all(x["elapsed"] <= y["elapsed"] for x,y in zip(readings,readings[1:])),
                        "missing or out-of-order load readings")
                last, after = readings[-1],trial["after"]
                state = "达标" if wait["stable"] else "到时"
                lines.append(f'| {family} | {index} | {trial["build"]} | {last["elapsed"]:.1f} | {state} | '
                             f'{last["allCores"]:.2f} | {last["simCores"]:.2f} | '
                             f'{after["allCores"]:.2f} | {after["simCores"]:.2f} |')
    return lines+[""]


def report(root):
    pieces = ["# 探索页左右翻动","",
        "同一台 Mac，使用离线演示书库和系统模拟器。每台设备每版做两轮，共 36 次左右拖动，其中 8 次穿过批次边界。覆盖慢拖、快速拖动、反向拖动与原路返回。每次核对作品位置、封面标题和阅读按钮的可点状态、坐标与尺寸。测试插桩只进入临时副本，未放进交付的 IPA。","",
        "原体验版的长间隔主要出现在松手后。新版把滑动更新限定到封面，使用系统偏移与透明度动画。普通翻书不再触发其他页面的书库列表刷新。标签滚动容器继续使用，换书后回到起始位置。更多菜单按触发时的当前作品操作。","",
        "## 读数说明","",
        "用主线程 CADisplayLink 两次回调之间的实际时间，单位毫秒。跟手区间截至手势结束。松手区间统计第一个跨过松手时刻的间隔及随后 400 毫秒内到达的回调。P95 是 95% 分位值。另逐次取松手阶段的最大间隔，再对 36 个最大值取中位数。超过 50 毫秒一列记录区间个数，受影响的翻动次数单列。","",
        "这些是指定设备模拟器的回调间隔。系统合成器可以独立运行，主线程回调间隔不能直接换算成用户看到的掉帧数。真实设备的 ProMotion、联网封面、低电量和发热表现尚未实测。测量不同时录屏。转场画面见[导航和动画检查](../导航与动画/检查.md)。",""]
    for optimized in [False,True]:
        suffix="-优化" if optimized else ""
        files = {v:label+suffix+".json" for v,label in VERSIONS.items()}
        if optimized and not any((root/n).exists() for n in files.values()):
            continue
        versions = [v for v,n in files.items() if v in {"5.1","6"} or (root/n).exists()]
        names = [files[v] for v in versions]
        pair=[read(root/name,i==0,optimized) for i,name in enumerate(names)]
        require(len({s["runtime"] for s in pair})==1,"same runtime")
        require(all(item.get("build",title)==title for title,item in zip(versions,pair)),"build mismatch")
        links = " · ".join(f"[{v} 原始读数]({n})" for v,n in zip(versions,names))
        pieces += ["## "+("启用 Swift 优化的模拟器构建" if optimized else "常规调试构建"),"",
                   "模拟系统 "+pair[0]["runtime"]+"。"+("在 Debug 配置下使用 `-O`，保留自动化环境。" if optimized else "")+
                   links,"",
                   "| 设备 | 构建 | 跟手 P95 | 松手 P95 | 松手 P99 | 松手最慢 | 每次松手最慢值的中位数 | 松手超过 50 毫秒 | 受影响的翻动 |",
                   "|---|---|---:|---:|---:|---:|---:|---:|---:|"]
        if any(len(r.get("launches",{}).get("iPhone",[]))>1 for r in pair):
            require(versions in (["5.1","5.2","6"],list(VERSIONS)),"incomplete comparison")
            forward = "、".join(versions+versions[::-1])
            backward = "、".join(versions[::-1]+versions)
            for r in pair:
                require(r.get("launches")=={"iPhone":versions+versions[::-1],"iPad":versions[::-1]+versions},
                        "unbalanced launch order")
            pieces[-2:-2] = [f"每台设备在同一次开机中完成 {len(versions)} 个版本的对照。手机按 {forward} 顺序，平板按 {backward} 顺序。每次重新启动应用，先恢复演示书库，再滑动 18 次。每次都核对安装的构建号。时间戳从每次启动后独立计时，仅连续编号手势。",""]
        rows=[]
        for family in ["iPhone","iPad"]:
            for title,item in zip(versions,pair):
                r = item["results"][family]
                rows.append((family,title,r))
                release = r["settling"]
                pieces.append(f'| {family} | {title} | {r["following"]["p95MS"]:.2f} | {release["p95MS"]:.2f} | '
                    f'{release["p99MS"]:.2f} | {release["worstMS"]:.2f} | {r["medianWorst"]:.2f} | '
                    f'{release["over50"]}/{release["count"]} | {r["slowTurns"]}/36 |')
        pieces += ["","复查拖动、跨批和 400 毫秒以后的剩余回调。跨批与批内都使用每次松手最大间隔的中位数。每轮在松手约 590 毫秒后停止记录。","",
                   "| 设备 | 构建 | 跟手超过 50 毫秒 | 批内 28 次 | 跨批 8 次 | 400 毫秒后超过 50 毫秒 | 松手事件处理最长耗时 |",
                   "|---|---|---:|---:|---:|---:|---:|"]
        for family,title,r in rows:
            pieces.append(f'| {family} | {title} | {r["following"]["over50"]}/{r["following"]["count"]} | '
                f'{r["ordinary"]["medianMS"]:.2f} | {r["batch"]["medianMS"]:.2f} | '
                f'{r["late"]["over50"]}/{r["late"]["count"]} | {r["command"]["worstMS"]:.2f} |')
        reset = any(len(r.get("launches",{}).get("iPhone",[]))>1 for r in pair)
        pieces += ["","分轮观察每次松手的最大回调间隔。每轮重复同样的 18 次拖动，给出超过 50 毫秒的翻动次数和这 18 个最大间隔的中位数。"+
                   ("两轮各自从新启动的应用开始。" if reset else "两轮在同一次启动中连续完成，第 19 次重新从第一本开始。"),"",
                   "| 设备 | 构建 | 第一轮超过 50 毫秒 | 第一轮中位数 | 第二轮超过 50 毫秒 | 第二轮中位数 |",
                   "|---|---|---:|---:|---:|---:|"]
        for family,title,r in rows:
            first,second=r["firstRound"],r["secondRound"]
            require(first["count"]==second["count"]==18 and first["over50"]+second["over50"]==r["slowTurns"],
                    "round count")
            pieces.append(f'| {family} | {title} | {first["over50"]}/18 | {first["medianMS"]:.2f} | '
                          f'{second["over50"]}/18 | {second["medianMS"]:.2f} |')
        pieces += ["","超过 50 毫秒的翻动中，最长间隔从何时开始？每次只取这一段，并列时取较早者。以下按松手时刻分组，三个时间段的次数合计等于受影响的翻动次数。事件处理耗时只计手势回调内的同步代码，后续还可能有布局、绘制和系统调度。","",
                   "| 设备 | 构建 | 松手前已开始 | 松手后不足 50 毫秒 | 50 毫秒及以后 | 松手事件处理耗时中位数 |",
                   "|---|---|---:|---:|---:|---:|"]
        for family,title,r in rows:
            before,early,late=r["longGapStarts"]
            require(before+early+late==r["slowTurns"],"long interval accounting")
            pieces.append(f'| {family} | {title} | {before} | {early} | {late} | {r["command"]["medianMS"]:.2f} |')
        pieces.append("")
        pieces.extend(launch_load(pair,versions))
    pieces.extend(tag_comparison(root))
    return "\n".join(pieces)


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("folder",type=Path)
    args = parser.parse_args()
    result = report(args.folder)
    print(result)
    with (args.folder/"检查.md").open("x",encoding="utf-8") as out:
        out.write(result+"\n")

