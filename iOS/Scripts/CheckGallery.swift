// Smoke-test the local, generated handoff pages in WebKit. No network,
// user browsing profile, visible window, cookie store or browser automation.
import AppKit
import Foundation
import WebKit

private struct Verification: LocalizedError {
    let description: String
    var errorDescription: String? { description }
}

@MainActor
private func inspect(_ page:URL, width:Int, script:String) async throws -> String {
    let config = WKWebViewConfiguration()
    config.websiteDataStore = .nonPersistent()
    let view = WKWebView(frame:CGRect(x:0,y:0,width:width,height:width>700 ? 930:844),configuration:config)
    view.loadFileURL(page,allowingReadAccessTo:page.deletingLastPathComponent())
    for _ in 0..<200 {
        try await Task.sleep(for:.milliseconds(65))
        if !view.isLoading && view.url != nil { break }
    }
    guard !view.isLoading else { throw Verification(description:"等待本地图册超时") }
    defer { view.stopLoading() }
    return try await withCheckedThrowingContinuation { completion in
        view.callAsyncJavaScript(common + "\n" + script, arguments:[:],in:nil,in:.page) { response in
            switch response {
            case .success(let result):
                if let text = result as? String { completion.resume(returning:text) }
                else { completion.resume(throwing:Verification(description:"缺少页面返回结果")) }
            case .failure(let error):
                completion.resume(throwing:Verification(description:String(describing:error as NSError)))
            }
        }
    }
}

private let common = #"""
const find = s=>document.querySelector(s)
const all = s=>Array.from(document.querySelectorAll(s))
const check = (ok,title)=>{ if(!ok) throw Error(title) }
const change = (item,index)=>{
  item.selectedIndex=index
  item.dispatchEvent(new Event("change",{bubbles:true}))
  hash()
}
const hash = ()=>window.dispatchEvent(new Event("hashchange"))
const press = id=>{ find(id).click();hash() }
function layout() {
  const width = document.documentElement.clientWidth
  check(width>0 && document.documentElement.scrollWidth<=width+1,
    "横向越界 "+document.documentElement.scrollWidth+" / "+width)
  for(const item of all("select,button")){
    if(item.getClientRects().length===0)continue
    const frame = item.getBoundingClientRect()
    check(frame.width>30 && frame.height>=43 && frame.left>=-1 && frame.right<=width+1,"控件 "+item.id+" "+JSON.stringify(frame))
  }
}
const verify = async images=>{
  check(images.length>0,"没有可见图像")
  await Promise.all(images.map(async img=>{
    check(img.src.startsWith("file:") && img.parentNode.href===img.src && img.alt,"图像路径")
    img.loading="eager"
    await img.decode()
    check(img.naturalWidth>=200 && img.naturalHeight>=200,"图片尺寸 "+img.alt)
  }))
  layout()
}
"""#

private let screens = #"""
const mode=find("#comparison"), item=find("#screen")
check(mode.length===3,"对照模式")
let count=0
for(let m=0;m<3;m++){
  change(mode,m)
  const n=item.length
  check(m===0 ? n>=100 : n===5,"图组总数 "+n)
  for(let i=0;i<n;i++){
    change(item,i)
    const images=all("main figure img")
    check(item.selectedIndex===i && find("#index").textContent===(i+1)+" / "+n,"目录索引")
    check(images.length===2 || (m===0 && images.length===1),"设备列 "+item.value)
    check(images.every(img=>img.alt.includes(item.value)),"图像名称")
    if(m!==0){
      check(/1\.4\.0/.test(images[0].alt)&&/1\.5\.0/.test(images[1].alt),"前后版本")
      check(location.hash.startsWith(m===1 ? "#iphone-vs-" : "#ipad-vs-"),"前后版本的可分享锚点")
    }
    await verify(images)
    count+=images.length
  }
  press("#next")
  check(item.selectedIndex===0,"末页循环")
  press("#prev")
  check(item.selectedIndex===n-1,"起点回翻")
}
for(const [mark,index] of [["iphone","0"],["ipad","1"]]){
  location.hash=mark+"-vs-Discover"
  hash()
  check(mode.value===index && item.value==="发现","前后直达 "+mark)
  const shots=all("main figure img")
  check(shots.length===2 && shots[0].src.includes(encodeURI("对照/")) &&
        shots[1].src.includes("/Simulator/"),"对照原图 "+mark)
  await verify(shots)
}
location.hash="Discover"
hash()
check(mode.value==="pair" && item.value==="发现","同页双机")
location.hash="Continue-Buttons"
hash()
check(mode.value==="pair" && item.value==="续读 · 双入口","卡片链接")
await verify(all("main figure img"))
return "实测图册 "+count+" 张次，双机切换、两版直达、索引和前后跳转"
"""#

private let comics = #"""
const item=find("#page"), active="section:not([hidden]) article:not([hidden])"
check(item.length===13 && !find("#tools").hidden,"样张目录")
let count=0
for (const which of ["iphone","ipad"]) {
  press('[data-select="'+which+'"]')
  for(let i=0;i<12;i++){
    change(item,i)
    const visible=all(active)
    check(visible.length===1 && visible[0].dataset.page===item.value &&
        visible[0].closest("section").dataset.device===which,"样张 "+which+" "+i)
    const images=()=>all(active+" img").filter(img=>img.getClientRects().length>0)
    const actual=images()
    check(actual.length===4&&actual.filter(img=>img.closest("[data-mac]")).length===2,"两张实译回放")
    await verify(actual)
    press("#system")
    const reference=images()
    check(reference.length===4&&reference.filter(img=>img.closest("[data-reference]")).length===2,"两张参考排版")
    await verify(reference)
    count+=new Set([...actual,...reference]).size
    press("#system")
    check(images().every((img,i)=>img===actual[i]),"回到 Mac 译文")
  }
  check(find("#next").disabled,"末页边界")
  press("#prev")
  check(item.selectedIndex===10,"返回")
  press("#next")
  check(item.selectedIndex===11,"前进")
  change(item,12)
  check(all(active).length===12,"显示所有样张")
}
location.hash="iphone-D6"
hash()
check(item.value==="D6" && find(active).closest("section").dataset.device==="iphone","手绘链接")
check(find(active+" .frame").getClientRects().length>0,"原文标注")
press("#boxes")
check(find(active+" .frame").getClientRects().length===0,"隐藏标注")
return "漫画对照 "+count+" 张次，逐页加载、实译与参考切换、标注和深链接"
"""#

private let profile = #"""
const device = find("#device"), topic = find("#topic")
let count = 0
for (const [index,kind,total] of [[0,"iphone",15],[1,"ipad",15]]) {
  change(device,index)
  check(topic.length===total && device.value===kind,"复测组数")
  for(let i=0;i<topic.length;i++){
    change(topic,i)
    check(location.hash==="#"+kind+"-"+topic.value && topic.selectedIndex===i,"位置")
    check(find("#number").textContent===(i+1)+" / "+total,"序号")
    check(find("#note").textContent.length>10,"说明")
    const images=all("#shots figure img")
    check(images.length===(["account","query","exit","left","back","cancel"].includes(topic.value)?3:2),"组内图数")
    check(images.every(item=>item.alt.includes(topic.selectedOptions[0].text)), "动作说明")
    await verify(images)
    count+=images.length
  }
  press("#next")
  check(topic.value==="home","首组")
  press("#prev")
  check(topic.value==="cancel","末组")
}
location.hash="ipad-sidebar"
hash()
check(device.value==="ipad" && topic.value==="sidebar","平板侧栏")
await verify(all("#shots img"))
change(device,0)
check(topic.value==="home","手机不提供侧栏")
location.hash="iphone-left"
hash()
check(device.value==="iphone" && topic.value==="left","手机慢滑")
await verify(all("#shots img"))
location.hash="ipad-prompt"
hash()
check(device.value==="ipad" && topic.value==="prompt","平板提示文字")
await verify(all("#shots img"))
for (const kind of ["iphone","ipad"]) {
  location.hash=kind+"-exit"
  hash()
  check(device.value===kind && topic.value==="exit","键盘关闭前后")
  await verify(all("#shots img"))
}
check(count===72,"图像总数")
return "我的与探索 "+count+" 张次，侧栏、动作切换、原图链接和前后循环"
"""#

@main private struct GalleryCheck {
    @MainActor static func main() async {
        _ = NSApplication.shared.setActivationPolicy(.prohibited)
        do {
            let profileOnly = CommandLine.arguments.count == 3 && CommandLine.arguments[2] == "--profile-only"
            guard CommandLine.arguments.count == 2 || profileOnly else {
                throw Verification(description:"需要交付目录，可选 --profile-only")
            }
            let root = URL(fileURLWithPath:CommandLine.arguments[1],isDirectory:true).standardizedFileURL
            var pages = [("验证/导航与动画/画面对照.html",profile)]
            if !profileOnly {
                pages += [("漫画翻译对照.html",comics),("实测截图.html",screens)]
            }
            for (file,js) in pages {
                for width in [390,1280] {
                    let page = root.appendingPathComponent(file)
                    let text = try await inspect(page,width:width,script:js)
                    print("PASS  WebKit · \(width) pt · \(text)")
                }
            }
        } catch {
            print("error: \(error.localizedDescription)")
            exit(1)
        }
    }
}
