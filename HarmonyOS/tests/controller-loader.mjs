// 仅供无设备测试。保留真实控制器和算法，替换 ArkUI 状态装饰器、跨线程传输和设备缓存边界。
import {registerHooks, stripTypeScriptTypes} from 'node:module'
import {readFileSync} from 'node:fs'
registerHooks({
  load(url,ctx,next){
    if(url.endsWith('/storage/RecommendationCache.ets')){
      return {shortCircuit:true,format:'module',source:"export class RecommendationCache { get(){} put(){} clear(){} }"}
    }
    if(url.endsWith('/explore/Worker.ets')){
      return {shortCircuit:true,format:'module',source:"import {rankJob} from './RankingJob';export async function runRanking(job){await Promise.resolve();return JSON.parse(rankJob(JSON.stringify(job)))}"}
    }
    if(url.endsWith('/state/ExploreModel.ets') || url.endsWith('/state/FeedState.ets')){
      let t=readFileSync(new URL(url),'utf8').replace(/^\s*import type [^\n]+/gm,'').replace(/@(ObservedV2|Trace)\s+/g,'')
      return {shortCircuit:true,format:'module',source:stripTypeScriptTypes(t,{mode:'transform',sourceUrl:url})}
    }
    return next(url,ctx)
  }
})
