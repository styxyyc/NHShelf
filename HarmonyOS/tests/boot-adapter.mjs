// 限于 Node 主机试验，所有系统边界都在内存中，禁用实际网络。
import {registerHooks,stripTypeScriptTypes} from 'node:module'
import {readFileSync} from 'node:fs'
export {fileIo,fileUri,statfs,cloudSync,fileShare,util,taskpool,image} from './fs-adapter.mjs'
export const calls=[],notes=[]
export const hash={}
export let watcher
export class UIAbility {}
export const hilog={
  info:(domain,tag,fmt,value)=>notes.push(value),
  error:(domain,tag,fmt,value)=>notes.push(value)
}
export const hiAppEvent={
  event:{APP_CRASH:'APP_CRASH'},domain:{OS:'OS'},
  addWatcher(w){watcher=w},removeWatcher(w){if(w===watcher)watcher=undefined}
}
export const rcp={
  createSession(){calls.push('web');throw new TypeError('offline test')}
}
export const bundleManager={async getAlternateIcons(){calls.push('icons');return []}}
export const vibrator={getVibratorInfoSync(){calls.push('vibrate');throw new Error('no vibrator')}}
export const notificationManager={async cancel(){calls.push('cancel')}}
export const ConfigurationConstant={ColorMode:{COLOR_MODE_DARK:2,COLOR_MODE_LIGHT:1,COLOR_MODE_NOT_SET:0}}
export const window={},picker={},UIContext={},Want={},AbilityConstant={},wantAgent={},WantAgent={},
  common={},BusinessError={},asset={},liveViewManager={},backgroundTaskManager={}
globalThis.$r=s=>s
const root=import.meta.url
registerHooks({
  resolve(spec,ctx,next){
    if(spec.startsWith('@kit.'))return{url:root,shortCircuit:true}
    return next(spec,ctx)
  },
  load(url,ctx,next){
    if(!url.endsWith('.ets'))return next(url,ctx)
    let code=readFileSync(new URL(url),'utf8')
    code=code.replace(/^\s*import type [^\n]+/gm,'').replace(/@(ObservedV2|Trace|Concurrent)\s+/g,'')
    const source=stripTypeScriptTypes(code,{mode:'transform',sourceUrl:url})
    return {format:'module',shortCircuit:true,source}
  }
})
