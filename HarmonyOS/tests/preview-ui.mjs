// Synthetic QA book. No private library or live traffic. Each check reads the SDK inspector.
import {spawnSync} from 'node:child_process'
import {existsSync,readFileSync} from 'node:fs'
import {strict as a} from 'node:assert'
const out='test-output/previews/'
const measured=JSON.parse(readFileSync('tests/preview/qa-vision.json','utf8'))
const replies=index=>measured[index-1].entries.map(item=>item.result)
const flat=text=>text.replace(/\s+/g,'')
const cases=[
  ['Rail','563,1450,780/205,565/86,1546/756,668',836,
    [['1 / 4','第 4 页','提取文字','复制图片'],['第 4 页','已提取 3 处文字'],['译文对照','第 4 页','多语种',...replies(4)]],
    ['1 / 4'],['第 4 页','译文对照','4 / 4']],
  ['Manual','338,800,760/160,568/93,1546/133,1540/552,53/402,780',836,
    [['翻译与嵌字','提取文字','恢复自动配对'],['已提取 4 处文字','翻译本页'],['译文对照','复制译文',...replies(1)],['显示嵌字','1 / 4'],['看原图','1 / 4']],
    replies(1),['显示嵌字','复制译文']],
  ['Options','754,63/570,570/615,403/569,818',836,
    [['第 1 页','设为封面'],['原文','简体中文','自动翻译当前页','导入文件']],
    ['自动识别','英语','优先使用内置识别','翻译第 1 页'],['简体中文']],
  ['Original','538,66/553,58/218,67',828,
    [['看原图','译文对照 · 4 处'],['显示嵌字','1 / 4'],['看原图','1 / 4']],
    ['译文对照','日语','复制原文',...replies(1)],['等待识别']],
  ['Turn','548,69/715,820',828,[['显示嵌字','1 / 4']],
    ['2 / 4','看原图',...replies(2)],['等待识别','显示嵌字',...replies(1)]],
  ['Dual','850,551',1701,[],[...replies(1),...replies(2)],['等待识别'],1128,240,'dark','tablet'],
  ['Vertical','411,850',834,[],replies(4),['等待识别']],
  ['Strip','420,850/420,1100,360,427,346',838,[replies(1)],[...replies(2),...replies(3)],['等待识别']],
  ['NoPage','751,61/211,682',810,[['第 68 页','提取文字']],['无法读取原图','重试','68 / 100'],['复制译文']],
  ['Translate','755,65/580,574/397,924',836,[['翻译与嵌字'],['翻译第 1 页','在原图上嵌字']],
    ['译文对照','日语','简体中文',...replies(1)],['无法读取原图']]
]
function walk(o,texts){
  if(['Button','Text'].includes(o.$type)){
    const a=o.$attrs
    if(a)texts.push(a.content||a.label||'')
  }
  for(const child of o.$children??[])walk(child,texts)
}
const check=process.argv.includes('--check')
let passed=0
for(const [label,clicks,w,steps,last,absent,h=1636,dpi=320,theme='light',form='phone'] of cases){
  const tag='Vision'+label,base=out+tag
  if(!check){
    const run=spawnSync(process.execPath,['tools/Capture.mjs','test-output/preview-app',tag,String(w),String(h),String(dpi),'pages/TestPanel',theme,form,clicks],{encoding:'utf8',windowsHide:true,timeout:60000})
    a.equal(run.status,0,run.error?.message||run.stdout+run.stderr)
  }
  a.ok(existsSync(base+'-'+clicks.split('/').length+'.jpg'),tag+' capture missing')
  const log=readFileSync(base+'.log','utf8')
  a.doesNotMatch(log,/Error message:/)
  const snapshots=[]
  for(const part of readFileSync(base+'.events','utf8').split('\0')){
    if(!part.trim())continue
    const data=JSON.parse(part)
    if(data.command!=='inspector')continue
    const values=[]
    walk(JSON.parse(data.result),values)
    snapshots.push(flat(values.join(' ')))
  }
  const final=snapshots.at(-1)??''
  let cursor=0
  for(const group of steps){
    const found=snapshots.findIndex((s,i)=>i>=cursor&&group.every(t=>s.includes(flat(t))))
    a.ok(found>=0,tag+' sequence failed: '+group.join(', '))
    cursor=found+1
  }
  for(const t of last)a.ok(final.includes(flat(t)),tag+' missing '+t+' in '+final.slice(-128))
  for(const t of absent)a.ok(!final.includes(flat(t)),tag+' unexpected '+t)
  console.log('PASS',tag,'ordered states',steps.length,'final checks',last.length+absent.length,'runtime errors 0')
  passed++
}
console.log('Total',passed,'SDK preview groups. Test book, measured offline replay, no device.')
