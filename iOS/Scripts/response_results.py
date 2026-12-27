#!/usr/bin/env python3
"""Check and summarize like-for-like measurements on local fixtures."""
from argparse import ArgumentParser
from collections import defaultdict
import json
from pathlib import Path
import re
from statistics import median

VERSIONS = ("1.4","1.5")
DEVICES = {"iphone":"iPhone 17 Pro Max","ipad":"11 英寸 iPad Air（M4）"}
MODES = (("off","关闭"),("on","开启"))


def require(ok, message):
    if not ok:
        raise ValueError(message)


def parse_ui(path):
    groups = defaultdict(list)
    for r in json.loads(path.read_text()):
        key = (r["device"],r["version"],r["mode"])
        require(0 < r["firstCardMS"] < r["launchMS"] and r["peakBytes"] > 0 and r["network"]==0,key)
        if r["mode"]=="shelf":
            require(min(r["shelfFirstMS"],r["typedLookups"],r["typedMedianMS"],r["scrollTicks"])>0,key)
        else:
            require(r["visiblePages"]==[1,2,3,4,3,2,1] and len(r["turnMS"])==6,key)
            require(min(r["turnMS"])>0 and r["firstImageMS"]>0,key)
        require((r["mode"]=="on") == (r["ocrRequests"]>0),key)
        groups[key].append(r)
    expected = {(d,v,m) for d in DEVICES for v in VERSIONS for m in ("shelf","off","on")}
    require(groups.keys()==expected,"Incomplete UI matrix")
    for key,values in groups.items():
        values.sort(key=lambda r:r["trial"])
        require([r["trial"] for r in values]==[1,2,3],key)
    return groups


def parse_timing(path):
    data = defaultdict(list)
    device = None
    for line in path.read_text().splitlines():
        if start := re.search(r"正在测试 (iphone|ipad)",line):
            device = start[1]
        if found := re.search(r"NH_TIMING round=(\d+) launchMS=(\d+) shelfMS=(\d+) imageMS=(\d+) turnBackMS=(\d+)",line):
            data[device].append(list(map(int,found.groups())))
    require(set(data)==set(DEVICES),path)
    for group in data.values():
        require([v[0] for v in group]==[1,2,3,4,5],path)
    return data


def parse_mac(path):
    text = path.read_text()
    groups = re.findall(r"query (.*?) count (\d+) medianMS (\d+) trials \[([0-9, ]+)\]",text)
    expected = {"":5020,"海边":5020,"海边来芯":0,"4018":1,"海风":5020}
    require({q:int(n) for q,n,_,_ in groups}==expected,path)
    repeated = defaultdict(list)
    for q,n,ms,trials in groups:
        require(int(n)==expected[q],q)
        values = [int(v) for v in trials.split(",")]
        require(len(values)==7 and median(values)==int(ms),path)
        repeated[q or "未输入"].extend(values)
    require(len({len(values) for values in repeated.values()})==1 and len(groups) in (5,25),path)
    times = {q:median(values) for q,values in repeated.items()}
    by_mode = defaultdict(list)
    readings = re.findall(
        r"imageMS (\d+) 1024x1536\n10 turnsMS (\d+) (?:network=0|transport=bundled)\nreadyMS (\d+)\nmode (off|on) totalMS (\d+) peakBytes (\d+)",text)
    for first,turns,ready,mode,total,rss in readings:
        by_mode[mode].append([int(first),int(turns),int(ready),int(total),int(rss)])
    require(set(by_mode)=={"on","off"} and all(len(rows)==5 for rows in by_mode.values()),path)
    return times,by_mode


def table(header, rows):
    return ["|"+"|".join(header)+"|","|"+"|".join("---" for _ in header)+"|"] + [
        "|"+"|".join(map(str,row))+"|" for row in rows] + [""]


def metrics(values):
    def mid(name):
        return median(r[name] for r in values)
    high = round(max(r["peakBytes"] for r in values)/1048576,1)
    common = [mid("launchMS"),mid("firstCardMS")]
    if values[0]["mode"]=="shelf":
        return common + [mid("shelfFirstMS"),mid("typedMedianMS"),max(r["typedMaxMS"] for r in values),
                         mid("scrollP50MS"),mid("scrollP95MS"),max(r["scrollMaxMS"] for r in values),
                         str(sum(r["scrollOver50"] for r in values))+"/"+str(sum(r["scrollTicks"] for r in values)),high]
    def turns(j):
        return median(t for r in values for t in r["turnMS"][j:j+3])
    return common + [mid("firstImageMS"),turns(0),turns(3),max(max(r["turnMS"]) for r in values),
                     max(r["maxReadingTickMS"] for r in values),sum(r["network"] for r in values),
                     " · ".join(str(r["ocrRequests"]) for r in values),high]


def sync_timing(path):
    data = defaultdict(dict)
    samples = re.findall(r"复测 (\d+) · (主线程对照|后台计算) · 总耗时 ([0-9.]+) seconds · 主线程采样 (\d+) 次 · 最久间隔 ([0-9.]+) seconds",
                         path.read_text())
    require(len(samples)==12,"同步采样轮数")
    for trial,kind,elapsed,ticks,gap in samples:
        require(min(float(elapsed),float(gap))>0,kind)
        data[kind][int(trial)] = (float(elapsed)*1000,int(ticks),float(gap)*1000)
    rows = []
    for mode in ("主线程对照","后台计算"):
        require(set(data[mode])==set(range(1,7)),mode)
        elapsed,ticks,gap = zip(*data[mode].values())
        rows.append([mode,round(median(elapsed),1),f"{min(ticks)}–{max(ticks)}" if max(ticks)!=min(ticks) else ticks[0],
                     round(median(gap),1),round(max(gap),1)])
    return rows


def report(root):
    directory = root/"验证"
    groups = parse_ui(directory/"两版界面测量.json")
    end = {v:parse_timing(directory/f"{v}-入口与响应.txt") for v in VERSIONS}
    paired = directory/"同机响应"
    mac = {v:parse_mac(paired/f"{v}-响应.txt") for v in VERSIONS}
    require(len((paired/"顺序.txt").read_text().splitlines())==30,"缺少两版交替记录")
    out = [
        "# 1.4.0（5）与 1.5.0（6）响应对照", "",
        "两台目标模拟器均运行 27.3。使用同一台 Mac、Debug 配置和离线合成数据。真机启动、实体屏幕帧率、机身温度、实际网络和移动设备日译中耗时未测。[Mac 系统日译中](验证/OCR/Apple逐句对照.md)另列。时间单位均为毫秒，进程常驻内存按 MiB 计。", "",
        "## 从启动到翻回第一页", "",
        "每个版本、机型和开关组合启动 3 个新进程。每次重置演示隔离书库。第一次和第三次先关后开，第二次先开后关。启动到可点包含 XCTest 的启动、系统等待和辅助功能查询。首帧从应用初始化计到目标卡片出现后的第一个显示回调，含合成数据生成。系统缓存没有人为清空。", "",
        "点详情阅读键，第一页位图至少 240 像素、宽度超过 50 点并进入窗口 80% 宽和 70% 高，记录首图。随后实际滑动 1 → 2 → 3 → 4 → 3 → 2 → 1，逐次核对页码与屏内位图。从开始拖动到目标页达到上述可见条件，分别取前进、回翻各九次计时的中位数。最长单次取所有滑动的最大耗时。最长帧间隔从打开阅读器起记录，含呈现、退场和菜单转换。其余时间取三轮中位数，峰值取三轮最大值。", "",
    ]
    for d,model in DEVICES.items():
        out.extend(["### "+model,""])
        out.extend(table(["翻译","版本","启动到可点","首帧","首图","向前","回翻","最长单次","最长帧间隔","HTTP 合计","每轮 OCR","进程峰值"],
                         [[label,v]+metrics(groups[d,v,m]) for m,label in MODES for v in VERSIONS]))
    out.extend([
        "HTTP 计数在应用网络层发起数据任务时累加，离线样张没有应用 HTTP 请求。OCR 次数按进入识别器计。开启代表识别繁体中文并转简体，包含真实 Vision 和系统字形转换。日文使用独立的[识别和嵌字对照](漫画翻译对照.html)。", "",
        "## 5,020 本书架", "",
        "首帧统计书架第一项。首次列表为主线程第一次取出收藏列表的时间。输入测试依次键入「4018」和「x」，确认先精确命中一本再变成零本，清除输入后连拖三次。输入列为各次非空查询耗时中位数再取三轮中位数，最慢输入取最大值。滚动列取拖动和减速时显示回调间隔的分位数，再取三轮中位数。超过 50 毫秒的回调计数按三轮相加。显示回调不能直接等同于实际渲染帧率。", "",
    ])
    out.extend(table(["设备","版本","启动到可点","首帧","首次列表","输入","最慢输入","滚动 P50","滚动 P95","最久间隔","超过 50 / 总数","峰值"],
                     [[DEVICES[d],v]+metrics(groups[d,v,"shelf"]) for d in DEVICES for v in VERSIONS]))
    out.extend(["## 使用未注入测量视图的应用", "",
                "调用 testLocalTiming。每项为 5 轮中位数，包含 XCTest 启动、手势、等待和辅助功能查询。首屏指从发现点书架至默认书架第一本与分类栏均出现。图片计到阅读器的图片控件出现，往返为两个手势合计。此表用于核对端到端交互，与上表计时边界不同。", ""])
    out.extend(table(["设备","版本","启动到可点","书架首屏","点击至首图控件","翻一页再翻回"],
                     [[DEVICES[d],v]+[median(column) for column in list(zip(*end[v][d]))[1:]]
                      for d in DEVICES for v in VERSIONS]))
    out.extend(["## Mac 共享模块", "",
                "Debug 编译的主线程搜索。固定 5,020 条带标题、编号和作者标签的合成记录，按原版规则匹配。新旧版交替运行，每项 5 个新进程各 7 次，列出 35 次中位数。标题、标签各命中 5,020 本，错拼 0 本，编号只命中 1 本。", ""])
    out.extend(table(["版本",*mac["1.4"][0]], [[v,*mac[v][0].values()] for v in VERSIONS]))
    out.extend(["每种状态启动 5 个新进程。首图取随应用提供的 1,024 × 1,536 像素图像。十次翻页合计只测图像请求至返回，翻译开启时同时启动识别和语言判断任务，无界面动画。任务结束列取十次请求和识别任务全部结束的耗时。两版共用离线演示源，应用网络层的实际计数见上方模拟器表。", ""])
    out.extend(table(["翻译","版本","首图","十次翻页合计","任务结束","进程峰值"],
                     [[label,v]+[median(col) for col in list(zip(*mac[v][1][m]))[:3]]+
                      [round(max(r[-1] for r in mac[v][1][m])/1048576,1)]
                      for m,label in MODES for v in VERSIONS]))
    out.extend(["## 设备间合并时的主线程响应","",
                "用同一份 1.5 代码在 Mac 上交替执行两种路径各 6 次。5,020 本、5,020 个书签和一个 1,673 本书单，共 11,715 个字段。对比重复合并两份未改动的内存记录，核验输出相同。测试任务每 5 毫秒尝试在主线程运行。总耗时和每轮最久间隔取中位数，最后一列取六轮最大值。这项实验只衡量计算期间的响应，不含文件读写、云盘传输和屏幕绘制。", ""])
    out.extend(table(["1.5 计算方式","总耗时","主线程采样次数","最久间隔中位数","最久间隔最大值"],sync_timing(directory/"大书库同步.txt")))
    out.extend(["[大书库同步原始计时](验证/大书库同步.txt)也保留优化前的跟踪数据。后台计算期间如果书库已变化，需要按新内容重新合并。另测[两端离线重排](验证/离线书单.txt)与[前台阅读加入排队下载](验证/请求优先级.txt)。",""])
    out.extend(["## 原始记录","",
                "三轮触屏测试的[逐次数据](验证/两版界面测量.json)保留完整帧间隔分位数、请求、首图、页面顺序和峰值。五轮启动数据见[1.4](验证/1.4-入口与响应.txt)和[1.5](验证/1.5-入口与响应.txt)。旧版记录另有双入口回归的预期失败，可用于复现整卡进入阅读的原始行为。", "",
                "Mac [交替顺序](验证/同机响应/顺序.txt)与数据见[1.4](验证/同机响应/1.4-响应.txt)和[1.5](验证/同机响应/1.5-响应.txt)。合成弱网和慢速图像源的实际请求数、复用与预载结果见[1.4 压力](验证/1.4-压力.txt)与[1.5 压力](验证/1.5-压力.txt)。", ""])
    (root/"响应对照.md").write_text("\n".join(out),encoding="utf-8")
    print("PASS  36 launches, 144 measured turns, two 10-launch end-to-end suites and 350 local queries")


if __name__=="__main__":
    parser=ArgumentParser(description=__doc__)
    parser.add_argument("release",type=Path)
    report(parser.parse_args().release)

