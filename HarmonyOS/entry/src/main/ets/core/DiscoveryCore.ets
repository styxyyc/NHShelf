import { util } from '@kit.ArkTS'
import { discovery } from './NativeShelf'

export function calculate(request:Object):string {
  const data=new util.TextEncoder().encodeInto(JSON.stringify(request))
  return discovery(data.buffer as ArrayBuffer)
}

class WindowRequest {
  op:string='prefetch'
  first:number
  last:number
  total:number
  reverse:boolean
  explore:boolean
  constructor(first:number,last:number,total:number,reverse:boolean,explore:boolean) {
    this.first=first
    this.last=last
    this.total=total
    this.reverse=reverse
    this.explore=explore
  }
}

export interface CoverPlan {
  indices:number[]
  more:boolean
}

export function ahead(first:number,last:number,total:number,reverse:boolean=false,explore:boolean=false):CoverPlan {
  return JSON.parse(calculate(new WindowRequest(first,last,total,reverse,explore))) as CoverPlan
}
