"""Build a local, two-device comparison from named static screenshots and measured frames."""
from pathlib import Path
import json
import struct
import sys

def build(folder):
    rows = {}
    for device in ("iPhone","iPad"):
        pad = device == "iPad"
        measured = json.loads((folder/"返回与清除"/(device+".json")).read_text())
        groups = []
        rows[device.lower()] = groups

        def add(slug, title, description, *images):
            pairs = []
            for caption, path in images:
                name = path.replace("$",device)
                file = (folder/name).resolve()
                if not file.is_relative_to(folder) or file.suffix != ".png":
                    raise ValueError(name)
                with file.open("rb") as stream:
                    header = stream.read(24)
                if not header.startswith(b"\x89PNG\r\n\x1a\n") or min(struct.unpack(">II",header[16:]))<200:
                    raise ValueError(name)
                pairs.append([caption,name])
            groups.append({"id":slug,"title":title,"note":description,"images":pairs})

        add("home","我的 · 首屏",
            ("五个栏目留在上面。点进账号、搜索或切换外观，返回后搜索框留在同一行。" if pad else
             "去掉页面里的第二个「我的」，保留底部栏目名称。搜索框上移 44 点，不滚动就能看到九个设置入口和版本号。"),
            ("去掉页内标题前","正式版/$-Profile.png"),("现在","返回与清除/$-Profile.png"))
        add("edges","我的 · 顶部白条","对照时间、电量所在的一行与账号卡周围的底色，留意底部两个角。",
            ("体验版 5.1","体验版/$-Profile.png"),("现在","返回与清除/$-Profile.png"))
        add("dark","我的 · 深浅色","上方的系统栏、列表边缘和底部留白随外观一起变化。",
            ("浅色","返回与清除/$-Profile.png"),("深色","返回与清除/$-Dark.png"))
        readings = measured["prompts"]
        if [row["screen"] for row in readings] != ["Profile","Dark","DarkRevisit"]:
            raise ValueError("missing settings prompt samples")
        note = ("在搜索框内单独量取提示文字和底色的明暗范围，避开放大镜。"
                f"浅色 {readings[0]['ratio']:.2f}，深色 {readings[1]['ratio']:.2f}，"
                f"切换栏目再回到深色 {readings[2]['ratio']:.2f}。点图放大可对比「搜索设置」。")
        add("prompt","搜索提示 · 深色",note,
            ("调整前","转场复核/$-Dark.png"),("调整后","返回与清除/$-Dark.png"))
        add("type","大字 · 滚到底部","放大原图可看清页面顶端。旧版能看到上一行的字透出来，新版用同色背景挡住滚动内容。",
            ("发现叠字时","$-大字叠影-修改前.png"),("修正后","$-大字叠影-修改后.png"))
        add("wide","横屏 · 搜索和设置",
            ("全屏横放，九行设置及下方版本号均完整可见。默认字号下每行高 47 点。" if pad else
             "搜索框和设置卡片的左右边缘对齐。横屏高度有限，下方入口可以滚动到达。"),
            ("去掉页内标题前","正式版/$-Landscape.png"),("现在","返回与清除/$-Landscape.png"))
        if pad:
            add("sidebar","横屏 · 收放侧栏","上面和左边的栏目由系统摆放。切换位置后，右侧的搜索框、账号卡和最后一行的上下位置不变。",
                ("展开侧栏","返回与清除/$-Landscape.png"),("收起侧栏","返回与清除/$-LandscapeTabs.png"))
        add("account","从账号返回","进入账号前和从账号返回后核对列表的位置。中间一张来自返回动画，保留输入框的空间，等返回键移走再显示搜索。",
            ("进入前","返回与清除/$-Profile.png"),("返回途中","返回与清除/$-During-Pop-Middle.png"),
            ("回到我的","返回与清除/$-Pop.png"))
        add("query","搜索 · 进入隐私",
            ("原来搜索框上移时会碰到五个栏目。现在分开放置，返回后保留查询词。" if pad else
             "早期版本的标题和返回键会盖住搜索。现在点结果收起搜索框，回到列表后仍能看到查询词。"),
            ("调整前","$-点搜索结果-修改前.png" if pad else "转场首测/$-During-Privacy.png"),
            ("调整后","返回与清除/$-During-Privacy-Middle.png"),("返回后","返回与清除/$-SearchReturn.png"))
        if pad:
            add("exit","搜索 · 关闭设置检索",
                "原来只有输入框内的清除键。现在编辑时也有单独的关闭键，点一次回到原来的账号卡。",
                ("调整前","IME-iPad-Motion-TouchSettings.png"),("编辑时","触屏/$-TouchSettings.png"),
                ("关闭后","触屏/$-TouchReturn.png"))
        else:
            add("exit","搜索 · 不选词直接关闭",
                "输入 id 后不选拼音候选词。旧版点关闭只收起了键盘，检索词又出现。修正后输入框清空，账号卡回到原位。",
                ("关闭前","IME-iPhone-Motion-TouchSettings.png"),("原来关闭后","IME-iPhone-Picker-AfterClose.png"),
                ("现在关闭后","触屏/$-TouchReturn.png"))
        add("rotate","搜索 · 转屏","带着「面容」横放再转回竖屏。检查输入、结果和侧栏的位置。键盘是否显示由模拟器系统和焦点决定。",
            ("横屏","返回与清除/$-SearchWide.png"),("转回竖屏","返回与清除/$-SearchRestored.png"))
        if pad:
            add("unloaded","探索 · 关闭预载","关闭封面预载后，向左翻和向右折返时，原来的封面应当沿手势方向退出。观察两幅封面之间的空隙和阅读按钮的高度。",
                ("慢滑到下一本","关闭封面预载/$-During-ExploreLeft-Outgoing.png"),
                ("快速折返","关闭封面预载/$-During-ExploreBack-Outgoing.png"))
        else:
            for suffix, title, key in (("unloaded","左滑","ExploreLeft"),("reverse","折返","ExploreBack")):
                name = "/$-During-"+key+"-Outgoing.png"
                add(suffix,"关闭预载 · "+title,"旧版松手时，退场一侧的封面会提前消失。新版让旧封面继续移动到画面外。抽帧的时刻略有差异。",
                    ("调整前","关闭预载-修复前"+name),("调整后","关闭封面预载"+name))
        for slug, title, key, before in (
            ("left","探索 · 慢滑","ExploreLeft","Explore"),
            ("back","探索 · 快速折返","ExploreBack","ExploreLeft"),
            ("cancel","探索 · 短拖回位","ExploreCancel","ExploreBack")):
            track = measured["movement"][key]
            n = len(track["intermediate"])
            if n<3 or key+"-Release" not in measured["detailMS"]:
                raise ValueError(key)
            note = "原先松手直接到位。这段录像里，接近停稳时还能分辨出 "+str(n)+" 个不同的中间位置。阅读按钮的纵坐标没有变化。"
            add(slug,title,note,("开始","返回与清除/$-"+before+".png"),
                ("松手后移动中","返回与清除/$-During-"+key+"-Release.png"),
                ("停稳","返回与清除/$-"+key+".png"))

    page = PAGE.replace("__DATA__",json.dumps(rows,ensure_ascii=False,separators=(",",":")))
    path = folder/"画面对照.html"
    path.write_text(page)
    print("PASS  画面对照",sum(len(r) for r in rows.values()),"组，引用",sum(len(g["images"]) for r in rows.values() for g in r),"张次")


PAGE = r"""<!doctype html>
<html lang="zh-Hans">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="color-scheme" content="light dark">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src 'self' file:; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
<title>NHshelf · 我的与探索</title>
<style>
:root{color-scheme:light dark;--rose:light-dark(#a5263a,#ffabb2);--text:light-dark(#221f23,#faf7f9);
--muted:light-dark(#65616a,#cac6ce);--panel:light-dark(white,#252328);--line:light-dark(#dad6da,#56525a)}
*{box-sizing:border-box}
body{margin:0;color:var(--text);font:16px/1.55 -apple-system,BlinkMacSystemFont,"PingFang SC",sans-serif;
background:light-dark(#f7f6f5,#141316)}
header,main,footer{width:min(1500px,100%);margin:auto;padding:16px 28px}
header{display:flex;justify-content:space-between;align-items:center;gap:16px;flex-wrap:wrap}
h1,p,figure{margin:0}
h1{font-size:21px;font-weight:650;letter-spacing:-.02em}
h1 span{color:var(--rose);margin-right:12px}
nav{display:flex;gap:8px;align-items: center;max-width:100%}
button,select{color:inherit;font:inherit;height:44px;border-radius:14px;
background:var(--panel);border:1px solid var(--line);cursor:pointer}
button{width:44px;font-size:24px;flex:none}
select{padding:0 10px;max-width:100%}
button:hover,select:hover{color:var(--rose)}
:focus-visible{outline:3px solid var(--rose);outline-offset:3px}
main{padding-top:0}
section{border-block-start:1px solid var(--line);padding:14px 0;display:flex;align-items:baseline;gap:14px}
#number{color:var(--rose);font:600 14px/1.5 ui-monospace,monospace;white-space:nowrap}
#shots{display:grid;grid-template-columns:repeat(var(--cols),minmax(0,1fr));justify-content:center;gap:24px;margin:6px auto 0}
figure{text-align:center;display:flex;align-items:center;flex-direction:column;gap:10px}
figcaption{font-size:15px;font-weight:600}
a{display:block;color:var(--rose)}
img{display:block;max-width:100%;max-height:min(75svh,1060px);width:auto;height:auto;box-shadow:0 4px 16px #0001;border-radius:10px}
footer{color:var(--muted);font-size:14px;text-align:center;padding-top:4px}
@media(max-width:860px){
 header,main,footer{padding-inline:14px}
 header{gap:12px}
 nav{width:100%;gap:6px}
 select{font-size:15px;padding-inline:6px}
 #topic{flex:1;min-width:0}
 #device{width:92px}
 #shots{gap:16px}
}
@media(max-width:650px){
 h1{font-size:18px}
 #shots{grid-template-columns:1fr}
 header{padding-top:10px;padding-bottom:12px}
 section{font-size:15px;gap:8px}
 img{max-height:80svh}
}
</style>
</head>
<body>
<header>
<h1><span>NHshelf</span>我的与探索</h1>
<nav aria-label="选择对照内容">
<select id="device" aria-label="设备"><option value="iphone">iPhone</option><option value="ipad">iPad</option></select>
<select id="topic" aria-label="画面"></select>
<button id="prev" type="button" aria-label="上一组">‹</button>
<button id="next" type="button" aria-label="下一组">›</button>
</nav>
</header>
<main>
<section aria-live="polite"><span id="number"></span><p id="note"></p></section>
<div id="shots"></div>
<noscript>可在同一文件夹中打开「检查.md」逐张查看原图。</noscript>
</main>
<footer>iOS 与 iPadOS 27.3 模拟器 · 离线演示书库<br>点击图像查看原图。方向键可切换组别。过渡帧取自录屏，静态对照不能表示真机帧率。</footer>
<script>
const data=__DATA__;
const el=id=>document.getElementById(id);
const device=el('device'), topic=el('topic'), shots=el('shots');
let shown='';
function show(){
 const [kind,slug]=location.hash.slice(1).split('-');
 const selected=(kind==='ipad'?'ipad':'iphone');
 const list=data[selected];
 const group=list.find(item=>item.id===slug)||list[0];
 const key=selected+'-'+group.id;
 if(shown===key && device.value===selected && topic.value===group.id)return;
 shown=key;
 device.value=selected;
 if(topic.dataset.forDevice!==selected){
   topic.replaceChildren(...list.map(item=>new Option(item.title,item.id)));
   topic.dataset.forDevice=selected;
 }
 topic.value=group.id;
 el('number').textContent=(topic.selectedIndex+1)+' / '+list.length;
 el('note').textContent=group.note;
 shots.style.setProperty('--cols',group.images.length);
 shots.replaceChildren(...group.images.map(([label,src])=>{
   const caption=document.createElement('figcaption'), frame=document.createElement('figure');
   const a=document.createElement('a'), image=document.createElement('img');
   caption.textContent=label;
   image.src=src;image.alt=device.selectedOptions[0].text+' · '+group.title+' · '+label;
   a.href=src;a.append(image);frame.append(caption,a);return frame;
 }));
}
function activate(){
 const key=data[device.value].some(g=>g.id===topic.value)?topic.value:'home';
 location.hash=device.value+'-'+key;
 show();
}
function step(d){
 topic.selectedIndex=(topic.selectedIndex+topic.length+d)%topic.length;
 activate();
}
device.onchange=topic.onchange=activate;
el('prev').onclick=()=>step(-1);
el('next').onclick=()=>step(1);
addEventListener('hashchange',show);
addEventListener('keydown',e=>{
 if(e.altKey||e.metaKey||e.ctrlKey||e.target.tagName==='SELECT')return;
 if(['ArrowLeft','ArrowRight'].includes(e.key)){e.preventDefault();step(e.key==='ArrowRight'?1:-1)}
});
show();
</script>
</body>
</html>"""


if __name__=="__main__":
    build(Path(sys.argv[1]).resolve())
