"""Check the additional 5-page Japanese holdout and make a compact Apple reply comparison."""
from argparse import ArgumentParser
from collections import Counter
from hashlib import sha256
from pathlib import Path
import json

from apple_study import STRATEGIES, additional_sources, require


def cells(segments):
    expected, got = [], []
    for r in segments:
        require(not r["outside"] and len(r["inputs"])==len(r["outputs"]), "out of bounds or incomplete")
        expected.extend(r["inputs"])
        got.extend(r["outputs"])
    totals = Counter("ok" if a==b else "partial" if b else "absent"
                     for a,b in zip(expected,got) if a)
    require(len(expected)==17 and sum(totals.values())==10 and not any(b for a,b in zip(expected,got) if not a),
            "10 fields and 7 blanks")
    return totals


def accuracy(folder):
    raw = {}
    hashes = {}
    for v in ["体验版","正式版"]:
        p = folder/("另组复查-"+v)
        items = json.loads((p/"readings.json").read_text())
        require(len(items)==40,"five extra images times four options on two platforms")
        for r in items:
            key = r["device"],r["scene"]
            image = p/("-".join(key)+".png")
            signature = sha256(image.read_bytes()).hexdigest(),r["sha256"],r["inputs"]
            require(hashes.setdefault(key,signature)==signature,"image or labels changed")
            idx = (v,r["device"],r["source"],r["enhanced"])
            raw.setdefault(idx,[]).append(r)
    require(len(hashes)==10 and len(raw)==16,"unbalanced trials")
    result = ["## 另组复查，五张新图","",
              "为避免只看反复调试的手绘词，确定补识规则后另写了 10 句对白，覆盖竖排、多列合句、花体、反白、低清和跨页。第 5 页只有画面和空框。共 7 个空框，检查两台设备两版程序的输出。样本是测试素材，不能代表读者原页。每张图的标注、输入文件和渲染摘要已逐一比对。","",
              "[5.1 明细](另组复查-体验版/readings.json) · [构建 6 明细](另组复查-正式版/readings.json)","",
              "| 平台 | 语言 | 处理方式 | 5.1 全对／错字／漏检 | 构建 6 全对／错字／漏检 | 空框误识 |",
              "|---|---|---|---|---|---|"]
    for device,title in [("iphone","iPhone"),("ipad","iPad")]:
        for lang in ["auto","ja"]:
            for retry in [False,True]:
                counts = []
                for version in ["体验版","正式版"]:
                    rows = raw[version,device,lang,retry]
                    require({r["scene"] for r in rows}==set("F"+str(i) for i in range(1,6)), "missing image")
                    c = cells(rows)
                    counts.append(f'{c["ok"]}／{c["partial"]}／{c["absent"]}')
                result.append("| "+" | ".join([title,"自动" if lang=="auto" else "日语",
                                              "增强" if retry else "首次",*counts,"两版均 0/7"])+" |")
    result+=["","下表为自动判断语言、开启局部重识别时的逐字记录。错字按有差异的区域计数。","",
             "| 样张 | 标注 | 5.1 手机 | 6 手机 | 5.1 平板 | 6 平板 |","|---|---|---|---|---|---|"]
    for name in [f"F{i}" for i in range(1,6)]:
        group=[next(r for r in raw[v,d,"auto",True] if r["scene"]==name)
               for d in ["iphone","ipad"] for v in ["体验版","正式版"]]
        def show(row):
            return "／".join(b if b else "缺" for a,b in zip(group[0]["inputs"],row) if a) or "空白"
        row=[f"[{name}](另组复查-正式版/iphone-{name}.png) · [平板](另组复查-正式版/ipad-{name}.png)",
             show(group[0]["inputs"]),*[show(r["outputs"]) for r in group]]
        result.append("| "+" | ".join(row)+" |")
    return "\n".join(result)+"\n"


def replies(root):
    folder = root/"Apple补识实译"
    data = (folder/"inputs.json").read_bytes()
    inputs = json.loads(data)
    metadata = json.loads((folder/"conditions.json").read_text())
    require(sha256(data).hexdigest()==metadata["input"] and inputs==additional_sources(root),"different OCR")
    require(not metadata["reusedModule"] and metadata["runs"]>=2, "release study required")
    truth = {s["key"]:s["text"] for p in inputs if p["path"]=="correct" for s in p["regions"]}
    require(sum(bool(v) for v in truth.values())==24,"supplemental speech fields")
    records, paths = {}, list(dict.fromkeys(p["path"] for p in inputs))
    for strategy in STRATEGIES:
        for trial in range(1,metadata["runs"]+1):
            report = json.loads((folder/f"{strategy}-{trial}.json").read_text())
            require(report["preference"]==strategy and report["trial"]==trial and
                    report["availability"]=="installed" and len(inputs)==len(report["pages"]), "missing reply group")
            for page,got in zip(inputs,report["pages"]):
                require((page["path"],page["id"])==(got["path"],got["id"]), "misplaced translation")
                for s in page["regions"]:
                    key = s["key"]
                    label = page["path"],key
                    answer = got["captions"].get(key,"")
                    require(not answer or (truth[key] and s["text"] and "\ufffd" not in answer and answer!=s["text"]),
                            "invalid or empty-region output")
                    row = records.setdefault(label,{"source":s["text"]})
                    row.setdefault(strategy,[]).append(answer)
    lines = ["## 追加日文在 Mac 上的实译","",
             f'每个策略 {metadata["runs"]} 轮。每轮有 12 张图，分别输入正确原文和两台模拟器的 8 条识别路径，共 108 组，含无字页。系统资源在运行时均为已安装。使用阅读器的批次校验、失败重试及高质量不可用时的回退。没有把原图发到站点或外部模型。', "",
             "[输入原文](Apple补识实译/inputs.json) · [运行条件](Apple补识实译/conditions.json) · "+
             " · ".join(f"[{s} 第 {i} 轮](Apple补识实译/{s}-{i}.json)" for s in STRATEGIES for i in range(1,metadata["runs"]+1)),
             "","表内只统计每次运行都得到有效返回的区域，分母都是 24。译文需要再看语义，取得返回也不代表能原位嵌入。","",
             "| 输入 | 原字精确 | 有可用译文，低延迟 | 有可用译文，优先高质量 |",
             "|---|---:|---:|---:|"]
    for path in paths:
        entries=[(t,records[path,k]) for k,t in truth.items() if t]
        n=sum(t==r["source"] for t,r in entries)
        count=[str(sum(all(r[s]) for _,r in entries)) for s in STRATEGIES]
        title = path.replace("correct","逐字标注").replace("preview","5.1").replace("build6","构建 6")
        title = title.replace("iphone","iPhone").replace("ipad","iPad").replace("auto","自动").replace("-ja","-日语")
        title = title.replace("enhanced","局部重识别").replace("basic","首次").replace("-"," · ")
        lines.append("| "+" | ".join([title,str(n),*count])+" |")
    def show(items):
        return "／".join(dict.fromkeys(v or "无可用译文" for v in items))
    lines+=["","### 按原文核对","","每格列出该策略各轮出现过的不同返回值。手机和平板的原文存在差异时分别列出。","",
            "| 位置 | 标注原文 | 正确原文的低延迟结果 | 正确原文的高质量优先结果 | 新版自动增强所读 | 该识别结果的低延迟译文 |",
            "|---|---|---|---|---|---|"]
    for key,t in truth.items():
        if not t: continue
        correct=records["correct",key]
        items=[records[d+"-build6-auto-enhanced",key] for d in ["iphone","ipad"]]
        source="／".join(dict.fromkeys(r["source"] or "未读出" for r in items))
        target=show([v for r in items for v in r[STRATEGIES[0]]])
        lines.append("| "+" | ".join([key,t,*[show(correct[s]) for s in STRATEGIES],source,target])+" |")
    return "\n".join(lines)+"\n"


if __name__=="__main__":
    p=ArgumentParser(description=__doc__)
    p.add_argument("folder",type=Path)
    p.add_argument("--apple",action="store_true")
    args=p.parse_args()
    print(replies(args.folder) if args.apple else accuracy(args.folder))

