import { fileIo as fs } from '@kit.CoreFileKit'
import type { Memory } from '../explore/Sources'
import { Source, ResultPage } from '../explore/Sources'
import { validId } from '../core/Snapshot'
import { Book, isLocal } from '../core/Models'
import { CacheEntry } from './CacheEntry'
import { exists, mkdir, discardFile, discardDir, textFile, writeJson } from './Files'

// 分账号保留有限数量的公开列表。绝不保存请求头、搜索内容、下载凭证或本地书名。
export class RecommendationCache implements Memory {
  private dir:string
  constructor(root:string) {
    this.dir = root + '/recommendations'
  }

  private path(source:Source):string {
    const name = source.cacheKey()
    if (!/^(?:chart|topic|related)-\d{1,11}-\d-\d{1,6}$/.test(name)) throw new Error('无效的推荐来源')
    return this.dir + '/' + name + '.json'
  }

  get(source:Source):ResultPage | undefined {
    try {
      const name = this.path(source)
      if (!exists(name)) return undefined
      const row = JSON.parse(textFile(name,2097152)) as ResultPage
      if (Number.isFinite(row.stored) && Number.isSafeInteger(row.result.count) &&
        Array.isArray(row.result.books) && row.result.books.length <= 100 &&
        row.result.books.every((b:Book) => validId(b.id) && !isLocal(b) &&
          typeof b.title === 'string' && Array.isArray(b.tagIds) && Array.isArray(b.tags))) return row
    } catch (_) {}
    return undefined
  }

  put(source:Source,result:ResultPage):void {
    if (result.result.books.some(isLocal)) return
    try {
      const name = this.path(source)
      mkdir(this.dir)
      writeJson(name,result)
      const entries:CacheEntry[] = []
      for (const item of fs.listFileSync(this.dir)) {
        const file = this.dir + '/' + item
        if (item.endsWith('.json')) entries.push(new CacheEntry(file,fs.statSync(file)))
      }
      entries.sort((a:CacheEntry,b:CacheEntry) => b.time-a.time)
      let bytes = 0
      entries.forEach((entry:CacheEntry,i:number) => {
        bytes += entry.bytes
        if (i >= 48 || bytes > 12582912 || entry.bytes > 2097152) discardFile(entry.path)
      })
    } catch (_) {}
  }

  clear():void {
    discardDir(this.dir)
  }
}
