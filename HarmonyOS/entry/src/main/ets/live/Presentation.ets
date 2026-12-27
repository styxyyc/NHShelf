// 独立扩展只接收三个数值，不读书库、不访问网络、不接收用户输入的字符串。
export function safeCount(value:string, min:number, max:number): number {
  const n = Number(value)
  return Number.isSafeInteger(n) ? Math.max(min,Math.min(n,max)) : min
}

export function durationText(seconds:number): string {
  const mins = Math.floor(seconds / 60)
  if (mins < 1) return '不足 1 分钟'
  if (mins < 60) return mins + ' 分钟'
  const rest = mins % 60
  return Math.floor(mins / 60) + ' 小时' + (rest ? ' ' + rest + ' 分钟' : '')
}

export function values(page:string,count:string,seconds:string): LocalStorage {
  const storage = new LocalStorage()
  const total = safeCount(count,1,20000)
  storage.setOrCreate('count',total)
  storage.setOrCreate('page',safeCount(page,1,total))
  storage.setOrCreate('seconds',safeCount(seconds,0,315360000))
  return storage
}
