#!/usr/bin/env python3
"""Render the local annotated Japanese comparison from compare_ui.py --vision."""
import argparse
import hashlib
from html import escape
import json
from pathlib import Path
from statistics import median
import struct

MODES = [("1.4", "default", "1.4 原版"), ("1.5", "default", "1.5 默认"), ("1.5", "enhanced", "1.5 增强")]
FAMILIES = {"iphone": "iPhone 17 Pro Max", "ipad": "iPad Air 11 英寸（M4）"}
TITLES = {
    "D1": "横排与两行对白", "D2": "竖排列序与注音", "D3": "白字、小假名与长音",
    "D4": "低清网点与心跳声", "D5": "跨页中的相邻对白", "D6": "手写笔画",
    "D7": "无字网点", "H1": "竖排中的称呼与否定", "H2": "白字与语气",
    "H3": "花体与雨声", "H4": "跨页与省略主语", "H5": "深底无字网点",
}


def read(path):
    return json.loads(path.read_text(encoding="utf-8"))


def check(condition, detail):
    if not condition:
        raise ValueError(detail)


def picture(path):
    content = path.read_bytes()
    check(content[:8] == b"\x89PNG\r\n\x1a\n", "Invalid PNG " + str(path))
    return struct.unpack(">II",content[16:24]), hashlib.sha256(content).hexdigest()


def measurements(base):
    pages = {}
    for group in ("开发", "复测"):
        for page in read(base/group/"labels.json"):
            name = page["name"]
            dimensions, checksum = picture(base/group/(name+".png"))
            check(dimensions == (int((1600 if page["spread"] else 1000)*page["scale"]),
                                 int(1000*page["scale"])), "Size " + name)
            pages[name] = dict(page, group=group, original=checksum)
    check(list(pages) == list(TITLES), "Labels changed")
    alternating = read(base/"两机对照.json")
    data = read(base/"两机分进程.json")
    def identity(row):
        return tuple(row[k] for k in ("device","version","mode","page","trial"))
    attachment = {identity(r):r for r in alternating}
    check(len(attachment)==len(alternating)==len(data), "Missing cross-checks")
    for row in data:
        reference = attachment[identity(row)]
        fields = set(row)-{"ms","processPeakBytes","layout"}
        check(all(row[k]==reference[k] for k in fields), "Results changed " + str(identity(row)))
        if row["trial"]==1:
            check(all(reference["layout"][k]==v for k,v in row["layout"].items()), "Layout changed")
            row["layout"]["picture"] = reference["layout"]["picture"]
    index = {}
    for row in data:
        key = (row["device"],row["version"],row["mode"],row["page"])
        check(row["inputs"] == ["".join(r["columns"]) for r in pages[row["page"]]["regions"]],key)
        index.setdefault(key,[]).append(row)
    check(len(index) == len(MODES)*len(FAMILIES)*len(pages), "Missing measurements")
    for key, trials in index.items():
        device, version, mode, page = key
        trials.sort(key=lambda r:r["trial"])
        check([t["trial"] for t in trials] == [1,2,3],key)
        row = trials[0]
        stable = {k:v for k,v in row.items() if k not in {"ms","processPeakBytes","trial","layout"}}
        check(all(all(r[k] == v for k,v in stable.items()) for r in trials), "Inconsistent repeats " + str(key))
        file = row["layout"]["picture"]
        check(file == "-".join((version,device,mode,page))+".png",file)
        (w,h), _ = picture(base/"两版嵌字"/file)
        check(w == (848 if device == "iphone" else 1560) and h > 0,file)
    for device in FAMILIES:
        for name in pages:
            hashes = {index[device,v,m,name][0]["sha256"] for v,m,_ in MODES}
            check(len(hashes)==1,"Drawing changed "+name)
            family = "iPhone" if device=="iphone" else "iPad"
            original = f"嵌字验证/{family}-Source-{name}.png"
            dimensions, checksum = picture(base.parent.parent/original)
            check(hashes=={checksum}, "Source does not match the Vision input "+original)
            pages[name][device] = original
    return pages, index


def summaries(pages,index):
    def totals(d,v,m,group):
        selected = [n for n in pages if n.startswith(group)]
        rows = [index[d,v,m,n] for n in selected]
        values = [r[0] for r in rows]
        errors = {key:sum(r[key] for r in values)
                  for key in ("edits","characters","missed","inversions","reversed","crossed")}
        laid = {key:sum(r["layout"][key] for r in values)
                for key in ("eligible","placed","clipped","overlap","below11")}
        return dict(errors,**laid,
                    exact=sum(a==b for r in values for a,b in zip(r["inputs"],r["outputs"])),
                    regions=sum(len(r["inputs"]) for r in values),
                    blankFalse=sum(len(r["outside"]) for r in values if not r["inputs"]),
                    nonblankOutside=sum(len(r["outside"]) for r in values if r["inputs"]),
                    startMS=round(values[0]["ms"],1),
                    medianMS=round(median(r["ms"] for trials in rows for r in trials),1),
                    processPeakBytes=max(r["processPeakBytes"] for trials in rows for r in trials))
    return {d:{name:{group:totals(d,v,m,group) for group in ("D","H")}
               for v,m,name in MODES} for d in FAMILIES}


def summary_table(data):
    rows = []
    for prefix, group in [("D","开发"),("H","复测")]:
        for _,_,name in MODES:
            r = data[name][prefix]
            row = [group+" · "+name, "{exact}/{regions}".format(**r), r["missed"],
                   "{edits}/{characters} · ".format(**r) + f'{100*r["edits"]/r["characters"]:.2f}%',
                   r["reversed"],r["inversions"],r["crossed"],r["blankFalse"],
                   "{placed}/{regions}".format(**r),r["clipped"],r["overlap"],r["below11"],
                   r["startMS"],r["medianMS"],round(r["processPeakBytes"]/1048576)]
            rows.append('<tr><th scope="row">'+row[0]+'</th>'+''.join(f'<td>{x}</td>' for x in row[1:])+'</tr>')
    headings = ["组别与路径","完全一致","漏识","字符编辑与错误率","倒列","气泡逆序","跨框","无字误报",
                "嵌字","截断","相叠","小于 11 pt","起始 ms","中位 ms","峰值 MiB"]
    return '<div class="scroll" tabindex="0"><table class="num"><thead><tr>'+''.join(
        f'<th scope="col">{x}</th>' for x in headings)+'</tr></thead><tbody>'+''.join(rows)+'</tbody></table></div>'



def apple_layouts(base, index):
    """Match every replay back to the same device's measured Vision input."""
    raw = read(base/"系统译文排版.json")
    check(len(raw)==48,"Missing system translation replay")
    study = read(base/"Apple日译中"/"lowLatency-1.json")
    check(study["preference"]=="lowLatency" and study["trial"]==1 and
          study["availability"]=="installed", "Mac system study")
    replies = {(p["path"],p["id"]):p["captions"] for p in study["pages"]}
    replay = {}
    for trial in raw:
        d,v,m,n = (trial[k] for k in ("device","version","mode","page"))
        key = d,v,m,n
        check(key not in replay and v=="1.5" and trial["trial"]==1,key)
        baseline = index[key][0]
        check(all(trial[k]==baseline[k] for k in baseline if k not in {"ms","processPeakBytes","layout"}), key)
        lay = trial["layout"]
        name = "-".join((v,d,m,n))+".png"
        check(lay["picture"]==name, name)
        check(picture(base/"系统译文排版"/name)[0] == picture(base/"两版嵌字"/name)[0],name)
        check(lay["below11"]==lay["overlap"]==lay["clipped"]==0, name)
        check(lay["eligible"]==len(lay["texts"]) and lay["placed"]==len(lay["visible"]),name)
        text = replies.get((d+"-"+m,n),{})
        check(all(t in text.values() for t in lay["texts"]) and all(t in lay["texts"] for t in lay["visible"]),name)
        replay[key] = dict(lay,byRegion=text)
    return replay


def page_view(name, page, index, device, replay):
    frames = []
    width = 1600 if page["spread"] else 1000
    for n, region in enumerate(page["regions"],1):
        (x,y),(w,h) = region["area"]
        frames.append(f'<span class="frame" style="left:{100*x/width}%;top:{y/10}%;width:{100*w/width}%;height:{h/10}%"><b>{n}</b></span>')
    original = page[device]
    def image(path, caption, extra="", annotation=""):
        return f'''<figure><figcaption>{caption}</figcaption><a target="_blank" rel="noopener" href="{path}">
<img src="{path}" loading="lazy" alt="{name} {caption}，打开完整图像">{annotation}</a>
<div class="hint">{extra}</div></figure>'''
    shots = image(original, "标注原稿", "编号为预期阅读顺序", "".join(frames))
    readings = []
    for v,m,label in MODES:
        trials = index[device,v,m,name]
        row = trials[0]
        lay = row["layout"]
        order = " → ".join(str(x) for x in row["order"]) or "无"
        note = f'识别顺序 {order}<br>嵌字 {lay["placed"]} / {len(row["inputs"])} · {median(t["ms"] for t in trials):.0f} ms'
        if row["outside"]:
            note += "<br>框外 "+escape(" ".join(row["outside"]))
        written = image("验证/OCR/两版嵌字/"+lay["picture"],label+" · 参考意",note)
        if v=="1.4":
            shots += written
        else:
            real = replay[device,v,m,name]
            detail = f'识别顺序 {order}<br>嵌字 {real["placed"]} / {len(row["inputs"])} · Mac 返回 {real["eligible"]} 段'
            actual = image("验证/OCR/系统译文排版/"+real["picture"],label+" · Mac 实译",detail)
            shots += '<div data-mac>'+actual+'</div><div data-reference>'+written+'</div>'
        readings.append(row["outputs"])
    tr = []
    for i, r in enumerate(page["regions"]):
        expected = "".join(r["columns"])
        direction = "竖排" if r["vertical"] else "横排"
        cells = []
        for (v,m,_),values in zip(MODES,readings):
            value = values[i]
            if expected == value:
                cells.append(f'<td lang="ja">{escape(value)}</td>')
            else:
                cells.append(f'<td class="issue"><small>{"异文" if value else "漏识"}</small> <span lang="ja">{escape(value)}</span></td>')
            if v=="1.5":
                real = replay[device,v,m,name]
                result = real["byRegion"].get(name+"."+str(i+1))
                if result:
                    status = "已嵌字" if result in real["visible"] else "仅对照"
                    info = escape(result)+" · "+status
                else:
                    info = ("无可用译文" if value else "未送翻")+" · 原图"
                cells[-1] = cells[-1].replace("</td>", '<small data-mac>'+info+'</small></td>')
        tr.append(f'<tr><th scope="row">{i+1} · {direction}</th><td><span lang="ja">{escape(expected)}</span>'
                  + f'<small>{escape(r["meaning"])}</small></td>' + "".join(cells) + '</tr>')
    if tr:
        table = ('<div class="scroll" tabindex="0"><table><thead><tr><th>标注</th><th>正确原文及参考意</th>'
                 + "".join(f'<th>{s}</th>' for _,_,s in MODES)
                 + '</tr></thead><tbody>' + "".join(tr) + '</tbody></table></div>')
    else:
        table = "<p>本页没有对白。若识别出文字，将在对应图片下方列出。</p>"
    return f'''<article data-page="{name}"><h3>{page["group"]}组　{name}　{TITLES[name]}</h3>
<div class="gallery">{shots}</div>{table}</article>'''


STYLE = """
:root {color-scheme: light dark;--bg:#faf9f7;--card:white;--fg:#1d2229;--dim:#5f666c;--line:#e3dfdb;--ink:#a83124;--warm:#fff1ee}
@media(prefers-color-scheme:dark){:root{--bg:#121416;--card:#1b1d21;--fg:#fcf8f6;--dim:#c4c2bf;--line:#414143;--ink:#ffad9f;--warm:#402923}}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--fg);font:16px/1.6 -apple-system,BlinkMacSystemFont,"PingFang SC",sans-serif}
main{max-width:1540px;margin:auto;padding:32px clamp(14px,4vw,54px) 60px}
h1,h2,h3,p{margin:0 0 .6em}h1{font-size:clamp(28px,3vw,40px);letter-spacing:-.03em;line-height:1.22}
h2{margin-top:32px;font-size:23px}h3{font-size:18px}p{max-width:78ch}a{color:var(--ink);text-underline-offset:3px}
small,.hint,.note{color:var(--dim);font-size:14px}small{display:block}.issue{background:var(--warm)}.issue small{color:var(--ink);font-weight:600}
.tag{color:var(--ink);font-weight:700;font-size:14px;letter-spacing:.07em}
.tools{padding:12px 0;display:flex;flex-wrap:wrap;gap:12px 22px;align-items:center}
select,button{font:inherit;color:inherit;min-height:44px;padding:6px 12px;border:1px solid var(--line);border-radius:10px;background:var(--card);cursor:pointer}
button[aria-pressed="true"]{color:white;background:#aa372a;border-color:#aa372a}
button:hover,select:hover{border-color:var(--ink)}button:focus-visible,select:focus-visible,a:focus-visible,.scroll:focus-visible{outline:3px solid var(--ink)}
button:disabled{opacity:.4;cursor:default}
fieldset{padding:0;margin:0;border:0;display:flex;flex-wrap:wrap;gap:6px;min-width:0;max-width:100%}label{cursor:pointer;display:flex;align-items:center;gap:4px;min-height:44px}input{accent-color:#a83124;width:17px;height:17px;vertical-align:middle}
article{padding:18px 0 8px;border-top:1px solid var(--line)}.gallery{display:grid;gap:16px;grid-template-columns:repeat(4,minmax(0,1fr))}
figure{margin:0}figcaption{margin-bottom:7px;font-weight:600}figure a{display:block;position:relative;line-height:0}
img{width:100%;height:auto;border:1px solid var(--line);border-radius:4px;background:white}.hint{margin:6px 0}
.frame{position:absolute;border:2px solid #d83c2d;border-radius:6px;box-shadow:0 0 0 1px #ffffffcc}.frame b{position:absolute;left:-6px;top:-10px;min-width:21px;text-align:center;font-size:13px;line-height:21px;background:#ad2d22;color:#fff;border-radius:50%}
.plain .frame,[hidden],.reference [data-mac],body:not(.reference) [data-reference]{display:none!important}
.scroll{overflow-x:auto;background:var(--card);border:1px solid var(--line);border-radius:10px;margin:12px 0}
table{width:100%;border-collapse:collapse;font-variant-numeric:tabular-nums;font-size:15px}td,th{padding:10px 13px;text-align:left;vertical-align:top;min-width:10em}
th:first-child{white-space:nowrap;min-width:0}thead{color:var(--dim);font-size:14px}tbody tr{border-top:1px solid var(--line)}
.num td,.num th{min-width:0;text-align:right;white-space:nowrap;padding:9px 10px}.num th:first-child{text-align:left;position:sticky;left:0;background:var(--card)}
.num tbody tr:nth-child(4){border-top:2px solid var(--dim)}
@media(max-width:930px){.gallery{grid-template-columns:repeat(2,minmax(0,1fr))}.tools{gap:10px}main{padding-top:20px}}
@media(max-width:460px){.gallery{gap:10px}.hint{font-size:13px}.tools{align-items:flex-start;flex-direction:column}select{min-width:0;max-width:100%;flex:1}fieldset{width:100%}}
@media print{.tools{display:none}article{break-inside:avoid}.scroll{overflow:visible}td,th{font-size:10px;min-width:0}.num td,.num th{padding:3px 4px;font-size:8px}}
"""


BEHAVIOR = """
const byId = id => document.getElementById(id)
const select = byId("page")
const devices = document.querySelectorAll("[data-select]")
function display(device) {
  for (const btn of devices) btn.setAttribute("aria-pressed",String(btn.dataset.select===device))
  for (const section of document.querySelectorAll("[data-device]")) section.hidden = section.dataset.device!==device
  for (const item of document.querySelectorAll("article")) item.hidden = select.value!=="all" && item.dataset.page!==select.value
  document.body.classList.toggle("plain",!byId("boxes").checked)
  document.body.classList.toggle("reference",!byId("system").checked)
  byId("prev").disabled = select.selectedIndex<=0
  byId("next").disabled = select.selectedIndex>=select.length-2
  const items = document.querySelectorAll("section:not([hidden]) article:not([hidden])")
  if (!items.length) throw new Error("Missing drawing")
}
function loadPage() {
  const [model,key] = location.hash.slice(1).split("-")
  const device = model==="ipad" ? "ipad":"iphone"
  select.value = Array.from(select.options).some(o=>o.value===key) ? key : "D1"
  display(device)
  document.title="NHshelf · "+(device==="ipad"?"iPad":"iPhone")+" · "+select.selectedOptions[0].text
}
const current = () => document.querySelector('[data-select][aria-pressed="true"]').dataset.select
function show(device) {
  const target = "#"+device+"-"+select.value
  if(location.hash===target)display(device)
  else location.hash=target
}
for (const btn of devices) btn.onclick = () => show(btn.dataset.select)
select.onchange=()=>show(current())
byId("boxes").onchange=()=>display(current())
byId("system").onchange=()=>display(current())
byId("prev").onclick=()=>{ select.selectedIndex--;show(current()) }
byId("next").onclick=()=>{ select.selectedIndex++;show(current()) }
document.addEventListener("keydown",event=>{
  if(event.target.tagName==="SELECT"||event.altKey||event.ctrlKey||event.metaKey)return
  if(event.key==="ArrowRight")byId("next").click()
  if(event.key==="ArrowLeft")byId("prev").click()
})
window.addEventListener("hashchange",loadPage)
loadPage()
byId("tools").hidden=false
"""


def report(root):
    base = root/"验证/OCR"
    pages,index = measurements(base)
    summary = summaries(pages,index)
    replay = apple_layouts(base,index)
    selector = "".join(f'<option value="{n}">{n}　{title}</option>' for n,title in TITLES.items())
    sections = ""
    for device,model in FAMILIES.items():
        articles = "".join(page_view(n,p,index,device,replay) for n,p in pages.items())
        sections += f'''<section data-device="{device}"><h2>{model}</h2>{articles}
<h2>同机三轮汇总</h2>{summary_table(summary[device])}</section>'''
    html = f'''<!doctype html>
<html lang="zh-Hans"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' file:; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<title>NHshelf 1.5 · 日文识别与嵌字对照</title><style>{STYLE}</style></head>
<body><main>
<header><p class="tag">NHSHELF 1.5　/　漫画翻译专项</p><h1>日文识别与嵌字对照</h1>
<p>用 12 张自制样张检查 20 处对白和拟声词。每张图可点开查看。原稿上的红框和编号由样张标注生成，表中橙红色单元格标出异文和漏识。</p>
<p class="note"><strong>新版默认展示 Mac 的系统译文。</strong> 两台模拟器暂不支持日译中。先在 Mac 上翻译对应的识别文本，再由模拟器真实阅读器排版。关闭「新版用 Mac 实译」可用相同参考译意比较两版布局。1.4 始终用参考译意。<a href="验证/OCR/Apple逐句对照.md">逐句核对</a> · <a href="验证/OCR/逐句对照.md">独立模型</a></p></header>
<div class="tools" id="tools" hidden>
<fieldset aria-label="选择模拟器"><button data-select="iphone">iPhone</button><button data-select="ipad">iPad</button></fieldset>
<fieldset aria-label="切换画面"><button id="prev">上张</button><select aria-label="样张" id="page">{selector}<option value="all">全部样张</option></select><button id="next">下张</button></fieldset>
<label><input type="checkbox" id="system" checked> 新版用 Mac 实译</label>
<label><input type="checkbox" id="boxes" checked> 显示标注</label></div>
<div aria-live="polite">{sections}</div>
<p class="note">开发组为 D1–D7，复测组为 H1–H5。两机分别执行 1.4、1.5 默认、1.5 增强三种路径。原稿与该设备每次输入的 PNG 校验值一致。分进程和交替运行时各三轮逐字结果一致，计数仅取一轮。汇总表按参考译意计数。Mac 实译使用常规策略首轮结果，只回放给识别文字一致且唯一匹配的区域。是否显示还取决于排版判断。漏识、低可信和空间不足都可能保留原画。</p>
<p class="note">字符错误率按每框去空白后的编辑距离汇总，空白页单独计数。倒列指按反序拼接更接近识别结果，气泡逆序按错序对计，跨框需要同一识别块与至少两框分别重叠超过其面积的 10%。截断检查使用标签所需高度和图层边界。嵌字栏不评价翻译。</p>
<p class="note">耗时为 Vision 调用至返回。起始值取各组首轮第一页，中位值合并该组三轮全部页面。三条路径分别启动测试进程，各跑 36 页，峰值为测试进程截至该组测量的最高常驻内存。开发、复测组共用同一进程。其数值包括应用与测试开销，仅供同机对照。嵌字图出自另一次交替测试，核过每框结果和布局统计。</p>
<footer><a href="验证/OCR/系统译文排版.json">实译回放明细</a>　<a href="验证/OCR/两机分进程.json">分进程三轮明细</a>　<a href="验证/OCR/两机对照.json">交替测量</a>　<a href="验证/OCR/两机汇总.json">汇总数据</a>　<a href="验证/OCR/开发/labels.json">开发组标注</a>　<a href="验证/OCR/复测/labels.json">复测组标注</a></footer>
</main><script>{BEHAVIOR}</script></body></html>
'''
    (base/"两机汇总.json").write_text(json.dumps(summary,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")
    (root/"漫画翻译对照.html").write_text(html,encoding="utf-8")
    identical = sum(p["original"]==index[d,"1.4","default",n][0]["sha256"]
                    for d in FAMILIES for n,p in pages.items())
    print("PASS ",len(index)*3,"measurements,",len(index),"lettered pages,",identical,"Mac/simulator PNG matches")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("release",type=Path)
    report(parser.parse_args().release)

