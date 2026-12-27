"""Generate an offline, side-by-side viewer for the original Xcode screenshots."""
import json
import struct
import sys
from hashlib import sha256
from pathlib import Path

from screen_labels import names, sections, pad_only
from select_simulators import TITLES, family_for
from test_inventory import declared_cases, verified_cases

root = Path(sys.argv[1])
path = root / "Simulator"
if not (path / "results.json").is_file():
    sys.exit("未找到模拟器结果目录。")
entries = json.loads((path / "results.json").read_text())
if len(entries) != 2:
    sys.exit("请提供 iPhone 17 Pro Max 和 11 英寸 iPad Air 的完整测试结果。")
pair = {}
order = list(names)
expected = declared_cases(Path(__file__).resolve().parents[1])
for entry in entries:
    model = entry["device"]["modelName"]
    family = family_for(model)
    verified_cases(entry, expected, include_retests=True)
    if family not in TITLES or family in pair:
        sys.exit(f"设备或测试结果无效 {model}")
    device = "iPhone" if family == "iphone" else "iPad"
    shots = {}
    for file, meta in entry["screenshots"].items():
        if meta["label"] not in names or file != f"{device}-{names[meta['label']]}.png":
            sys.exit(f"截图文件名无效 {file}")
        if sha256((path / file).read_bytes()).hexdigest() != meta["sha256"]:
            sys.exit(f"截图校验失败 {file}")
        shots[meta["label"]] = [f"Simulator/{file}", meta["width"], meta["height"]]
    missing = set(order) - set(shots) - (pad_only if family == "iphone" else set())
    if missing:
        sys.exit(f"{model} 缺少截图 {sorted(missing)}")
    old = {}
    for label, slug in names.items():
        earlier = root / "对照" / f"{device}-{slug}.png"
        if not earlier.exists():
            continue
        with earlier.open("rb") as stream:
            header = stream.read(24)
        if header[:8] != b"\x89PNG\r\n\x1a\n":
            sys.exit(f"无效的对照图 {earlier}")
        old[label] = [str(earlier.relative_to(root)), *struct.unpack(">II", header[16:24])]
    pair[family] = {"model": model, "shots": shots,"old":old}

page = """<!doctype html>
<html lang="zh-Hans">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' file:; script-src 'unsafe-inline'; style-src 'unsafe-inline'">
<title>NHshelf · 模拟器实测</title>
<style>
:root{color-scheme:light dark;--surface:light-dark(#fff,#232325);--muted:light-dark(#626269,#b6b6be)}
*{box-sizing:border-box}
body{background:light-dark(#f5f5f7,#111113);color:light-dark(#19191d,#f7f7f8);margin:0;
     font:15px -apple-system,BlinkMacSystemFont,"PingFang SC",sans-serif}
header,nav,main,figure,figcaption{display:flex;justify-content:center;align-items:center;gap:12px}
header{padding:20px 26px;justify-content:space-between;flex-wrap:wrap;max-width:1700px;margin:auto}
b{font-size:21px;letter-spacing:-.4px}
nav{gap:7px;flex-wrap:wrap}
button,select{color:inherit;border:1px solid color-mix(in srgb,currentColor 9%,transparent);border-radius:22px;
     height:44px;padding:0 14px;background:var(--surface);font:inherit;cursor:pointer}
button{font-size:23px;width:44px;padding:0}
button:hover,select:hover{color:light-dark(#a5263a,#ff94a4)}
button:focus-visible,select:focus-visible,a:focus-visible{outline:3px solid light-dark(#a5263a,#ff94a4);outline-offset:2px}
header strong{font-size:12px;color:var(--muted);font-weight:400;font-variant-numeric:tabular-nums}
main{gap:clamp(16px,3vw,64px);align-items:flex-start;padding:6px 24px 22px;max-width:1700px;margin:auto}
figure{margin:0;flex-direction:column;min-width:0}
figcaption{flex-wrap:wrap;font-weight:550;font-size:14px;gap:6px}
span{color:var(--muted);font-weight:400;font-size:12px;font-variant-numeric:tabular-nums}
a{display:block;line-height:0;max-width:100%;cursor:zoom-in}
img{width:auto;max-width:100%;height:auto;max-height:calc(100svh - 145px);border-radius:12px;
     box-shadow:0 4px 18px #0001,0 0 0 1px #8882}
@media(max-width:700px){
  main{flex-direction:column;align-items:center;gap:28px;padding:5px 14px 28px}
  header{justify-content:center;gap:8px;padding:14px 7px;position:sticky;top:0;
         background:light-dark(#f5f5f7f0,#111113f0);backdrop-filter:blur(12px)}
  b{font-size:17px}nav{gap:5px;width:100%}select{padding:0 9px;max-width:100%}
}
@media(max-width:530px){
  #comparison{flex-basis:100%}#screen{flex:1;min-width:0}header{z-index:1;padding:9px 14px}
  img{max-height:calc(100svh - 186px)}
}
</style>
<header>
<div><b>NHshelf</b>　<span>1.5.0 (6) · 模拟器实测</span>　<strong id="index" aria-live="polite"></strong></div>
<nav aria-label="对照选项">
<select id="comparison" aria-label="对比范围">
<option value="pair">iPhone 与 iPad</option>
</select>
<button type="button" id="prev" aria-label="上一组截图">‹</button>
<select id="screen" aria-label="界面"></select>
<button type="button" id="next" aria-label="下一组截图">›</button>
</nav>
</header>
<main aria-live="polite"></main>
<script>
const data = __DATA__
const screenList = document.querySelector('#screen')
const main = document.querySelector('main')
const comparison=document.querySelector('#comparison')
for(const [i,item] of data.pair.entries()){
  if(Object.keys(item.old).length)comparison.append(new Option((i===0?'iPhone':'iPad')+' · 前后对照',String(i)))
}
function fill(){
  screenList.replaceChildren()
  const old=data.pair[comparison.value]?.old
  for(const [section,labels] of Object.entries(data.sections)){
    const group=document.createElement('optgroup')
    group.label=section
    labels.filter(label=>!old||old[label]).forEach(label=>group.append(new Option(label,label)))
    if(group.children.length)screenList.append(group)
  }
}
function changeMode(){
  const label=screenList.value
  fill()
  if(Array.from(screenList.options).some(o=>o.value===label))screenList.value=label
  choose()
  render()
}
comparison.onchange=changeMode
fill()
function render(){
  const label=screenList.value
  document.querySelector('#index').textContent=(screenList.selectedIndex+1)+' / '+screenList.length
  document.title='NHshelf · '+label+' · 模拟器实测'
  const selected=data.pair[comparison.value]
  const panes=selected ? [
    {model:selected.model+' · 1.4.0 (5)',shots:selected.old},
    {model:selected.model+' · 1.5.0 (6)',shots:selected.shots}
  ]:data.pair
  const figures=panes.filter(({shots})=>shots[label]).map(({model,shots})=>{
    const [src,w,h]=shots[label]
    const fig=document.createElement('figure'), caption=document.createElement('figcaption')
    const size=document.createElement('span'), link=document.createElement('a'), art=new Image()
    size.textContent=w+' × '+h
    caption.append(model, size)
    link.href=src
    link.target='_blank'
    link.rel='noopener'
    link.title='查看原图'
    art.alt=model+' · '+label
    // Xcode stores some landscape captures as portrait PNGs with a rotation tag.
    art.onload=()=>{size.textContent=art.naturalWidth+' × '+art.naturalHeight}
    art.src=src
    link.append(art)
    fig.append(caption,link)
    return fig
  })
  main.replaceChildren(...figures)
}
const devices=['iphone','ipad']
function showLinkedScreen(){
  const fragment=location.hash.slice(1)
  const i=devices.findIndex(key=>fragment.startsWith(key+'-vs-'))
  const slug=i<0 ? fragment : fragment.slice(devices[i].length+4)
  const label=Object.keys(data.ids).find(k=>data.ids[k]===slug)
  const mode=i>=0 && label && data.pair[i].old[label] ? String(i) : 'pair'
  if(comparison.value!==mode){comparison.value=mode;fill()}
  if(label)screenList.value=label
  else screenList.selectedIndex=0
  render()
}
function choose(){
  const prefix=comparison.value==='pair' ? '' : devices[comparison.value]+'-vs-'
  const next='#'+prefix+data.ids[screenList.value]
  if(location.hash===next)return
  // Fragment navigation also works when the viewer is opened from Finder.
  location.hash=next
}
function move(step){
  screenList.selectedIndex=(screenList.selectedIndex+step+screenList.length)%screenList.length
  choose()
}
document.querySelector('#prev').onclick=()=>move(-1)
document.querySelector('#next').onclick=()=>move(1)
screenList.onchange=choose
document.addEventListener('keydown',event=>{
  if(event.target.tagName==='SELECT'||event.altKey||event.ctrlKey||event.metaKey)return
  if(event.key==='ArrowRight')move(1)
  if(event.key==='ArrowLeft')move(-1)
})
window.addEventListener('hashchange',showLinkedScreen)
showLinkedScreen()
</script>
</html>
"""
data = json.dumps({"pair": [pair["iphone"], pair["ipad"]], "ids": names,
                   "sections": {group: list(entries) for group, entries in sections.items()}},
                  ensure_ascii=False).replace("<", "\\u003c")
target = root / "实测截图.html"
target.write_text(page.replace("__DATA__", data), encoding="utf-8")
print(target, f"· 共 {sum(len(v['shots']) for v in pair.values())} 张实测原图 · {sum(len(v['old']) for v in pair.values())} 张旧版对照")
