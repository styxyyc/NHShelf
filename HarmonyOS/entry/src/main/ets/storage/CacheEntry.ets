import { fileIo as fs } from '@kit.CoreFileKit'

export class CacheEntry {
  path: string
  time: number
  bytes: number

  constructor(path: string, stat: fs.Stat) {
    this.path = path
    this.time = stat.mtime
    this.bytes = stat.size
  }
}
