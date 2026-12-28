// The Previewer keeps the home tree behind detail and reader overlays.
// Check the transition in both directions, including disappearance of overlay text.
import { spawnSync } from 'node:child_process'
import { existsSync, readFileSync } from 'node:fs'
import { strict as assert } from 'node:assert'
const phone=[880,1912,320,'light','phone']
const pad=[1686,1128,240,'dark','tablet']
const padHome=[1683,1128,240,'light','tablet']
const cases=[
  ['Batch10',[802,1636,320,'light','phone'],'90,64/150,305/400,167/586,1550',[
    ['已选 0 本','全选当前结果'],['已选 12 本','取消全选'],['加入书单 · 12 本','新建']]],
  ['Pin10',phone,'398,453,800/150,710',[['已固定 · 第 2 页','!相关作品']]],
  ['Tone10',pad,'966,256/1619,46/624,915',[
    ['68 / 100'],['保存原图到文件','阅读设置'],['夜间显示','智能','自动裁去空边','读完提示下一本','休息提醒']]],

  ['Look9',pad,'966,256/553,991/746,850/553,991/916,850/54,48',[
    ['68 / 100'],['64 / 100','回到第 68 页','从此页继续'],['68 / 100','!从此页继续'],
    ['64 / 100','从此页继续'],['64 / 100','!从此页继续'],['上次读到第 64 页','!64 / 100']]],
  ['Select9',pad,'57,766/265,440/56,44',[['选择试读页'],['从此页开始阅读','临时预览'],['上次读到第 68 页','!从此页开始阅读']]],
  ['Lists9',[802,1636,320,'light','phone'],'90,64/145,200',[['我的书单','新建']]],

  ['PhoneBody8',phone,'412,446/85,143',[
    ['第 2 页，共 4 页','!相关作品'],['上次读到第 2 页','相关作品','!2 / 4'],['第 2 页，共 4 页','!相关作品']]],
  ['PhoneResume8',phone,'763,457/714,861/64,148',[
    ['第 2 页，共 4 页'],['2 / 4','!相关作品'],['3 / 4','!临时预览'],['第 3 页，共 4 页','!3 / 4']]],
  ['PhoneSwipe8',phone,'575,466,340,101,462',[
    ['@第 2 页，共 4 页'],['@第 4 页，共 9 页','!相关作品','!2 / 4','!4 / 9']]],
  ['PadPreview8',pad,'714,923/67,46/967,255',[
    ['上次读到第 68 页','!临时预览'],['5 / 100','临时预览','从此页开始阅读'],
    ['上次读到第 68 页','!临时预览','!5 / 100'],['68 / 100','!从此页开始阅读']]],
  ['PadConfirm8',pad,'714,923/850,875/55,51/967,255',[
    ['上次读到第 68 页'],['从此页开始阅读','5 / 100'],['5 / 100','!临时预览'],
    ['上次读到第 5 页','!5 / 100'],['5 / 100','!临时预览']]],
  ['PadRelated8',pad,'879,742,380,885,125/120,825/970,315/57,48/55,44',[
    ['@上次读到第 68 页'],['@相关作品','!@上次读到第 68 页'],['@阅读','@赤色轨道','@椿工作室','!上次读到第 68 页'],
    ['1 / 22','!临时预览'],['@上次读到第 1 页','!1 / 22'],['@上次读到第 68 页']]],
  ['PadAll8',pad,'1600,762/834,914,340,830,160/834,913,310,833,146/80,515/60,40',[
    ['@展开全部'],['@收起','@1'],['@65'],['@100','@相关作品'],['100 / 100','临时预览'],['@100','!临时预览']]],
  ['PadNav8',padHome,'875,55/564,57',[
    ['最新上架','今日热门'],['排序','在读','本机','!最新上架'],['发现 探索 书架 下载 我的 书架 排序','!最新上架']]]
]
function walk(node,snapshot){
  if(['Text','Button'].includes(node.$type)){
    const label=node.$attrs?.content||node.$attrs?.label||''
    if(label){
      snapshot.text.push(label)
      const rect=(node.$rect??'').split(',').map(Number)
      if(rect[2]>0&&rect[3]>0)snapshot.visible.add(label)
    }
  }
  for(const child of node.$children??[])walk(child,snapshot)
}
function contains(state,term){
  if(term.startsWith('@'))return state.visible.has(term.slice(1))
  if(term.startsWith('!'))return !contains(state,term.slice(1))
  return state.text.includes(term)
}
for(const [tag,[w,h,dpi,theme,form],actions,expected] of cases){
  const base='test-output/previews/'+tag
  if(!process.argv.includes('--check')){
    const run=spawnSync(process.execPath,['tools/Capture.mjs','test-output/preview-app',tag,String(w),
      String(h),String(dpi),'pages/TestPanel',theme,form,actions],{encoding:'utf8',windowsHide:true,timeout:60000})
    assert.equal(run.status,0,run.error?.message||run.stdout+run.stderr)
  }
  assert.ok(existsSync(base+'-'+actions.split('/').length+'.jpg'),tag+' missing screenshot')
  assert.doesNotMatch(readFileSync(base+'.log','utf8'),/Error message:/)
  const states=[]
  for(const record of readFileSync(base+'.events','utf8').split('\0')){
    if(!record.trim())continue
    const event=JSON.parse(record)
    if(event.command!=='inspector')continue
    const snapshot={text:[],visible:new Set()}
    walk(JSON.parse(event.result),snapshot)
    states.push({text:snapshot.text.join(' '),visible:snapshot.visible})
  }
  let start=0
  for(const terms of expected){
    const i=states.findIndex((state,n)=>n>=start&&terms.every(t=>contains(state,t)))
    assert.ok(i>=0,tag+' missing transition '+terms.join(', '))
    start=i+1
  }
  for(const term of expected.at(-1))assert.ok(contains(states.at(-1),term),tag+' wrong final state '+term)
  console.log('PASS',tag,expected.length,'ordered states')
}
console.log('Total',cases.length,'SDK interaction groups. Synthetic books only.')
