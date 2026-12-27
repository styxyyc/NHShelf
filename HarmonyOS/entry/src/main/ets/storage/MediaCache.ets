import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool } from '@kit.ArkTS'
import { Book, Page, idHash, clamp } from '../core/Models'
import { exists, localUri, discardFile, folderFor, mkdir } from './Files'
import { activateVolume } from './VolumeAccess'
import { mountedUri, unzipPage, getFolderImage } from './BookWorker'
import { LibraryStore } from './LibraryStore'

import { CacheEntry } from './CacheEntry'

export interface PictureSource {
  loadImage(src: string, thumbnail: boolean, dest: string, eager: boolean): Promise<void>
}

@Concurrent
function trimFiles(dir: string, capacity: number, pinned: string[]): number {
  const entries: CacheEntry[] = []
  let bytes = 0
  const protects = new Set<string>(pinned)
  for (const name of fs.listFileSync(dir)) {
    if (!/^p[a-z0-9]+\.img$/.test(name)) continue
    const file = dir + '/' + name
    try {
      const item = new CacheEntry(file, fs.statSync(file))
      entries.push(item)
      bytes += item.bytes
    } catch (_) {}
  }
  if (bytes <= capacity || capacity < 0) return bytes
  entries.sort((a: CacheEntry, b: CacheEntry) => a.time - b.time)
  for (const item of entries) {
    if (bytes <= capacity * 0.88) break
    if (protects.has(item.path)) continue
    try {
      fs.unlinkSync(item.path)
      bytes -= item.bytes
    } catch (_) {}
  }
  return bytes
}

export class MediaCache {
  private pending: Map<string, Promise<string>> = new Map<string, Promise<string>>()
  private waiting: Array<() => void> = []
  private running: number = 0
  private sinceTrim: number = 0
  private trimming: boolean = false
  private generation: number = 0
  private pinned: string[] = []
  remote?: PictureSource
  store: LibraryStore

  constructor(store: LibraryStore) {
    this.store = store
  }

  reset(): void {
    this.generation++
    this.pinned = []
    this.remote = undefined
    this.sinceTrim = 0
  }

  private key(book: Book, src: string): string {
    return this.store.cache + '/p' + idHash(book.id + '|' + book.stamp + '|' + src).toString(36) + '.img'
  }

  pin(book: Book, pages: Page[], indices: number[]): void {
    this.pinned = []
    for (const n of indices) {
      if (pages[n - 1]) this.pinned.push(this.key(book, pages[n - 1].src))
    }
  }

  async trim(limit: number = this.store.shelf.settings.cacheMiB, clear: boolean = false): Promise<number> {
    if (!this.store.cache) return 0
    mkdir(this.store.cache)
    const size = clear ? 0 : (limit < 0 ? -1 : clamp(limit, 64, 2048) * 1048576)
    return await taskpool.execute(trimFiles, this.store.cache, size, clear ? [] : this.pinned) as number
  }

  private enforce(): void {
    if (this.trimming) return
    this.trimming = true
    this.sinceTrim = 0
    this.trim().catch(() => {}).finally(() => { this.trimming = false })
  }

  archive(book: Book): string {
    if (!book.mount) return folderFor(this.store.root, book.id) + '/book.cbz'
    const volume = this.store.shelf.mounts.find((v) => v.id === book.mount)
    if (!volume) throw new Error('挂载不可用，请在文件管理重新授权')
    return mountedUri(volume.uri, book.relative)
  }

  async cover(book: Book, coverPage: number): Promise<string> {
    if (coverPage > 0) {
      const item = this.store.index(book)[coverPage - 1]
      if (item) {
        try { return await this.get(book,item,true,false) } catch (_) {}
      }
    }
    const cover = this.store.cover(book)
    if (!cover || cover.startsWith('file:')) return cover
    return await this.get(book,new Page(cover,0,0,cover),true,false)
  }

  async get(book: Book, page: Page, thumbnail: boolean = false, eager: boolean = true,
    refresh: boolean = false): Promise<string> {
    const src = (thumbnail && page.thumb) || page.src
    if (!src) throw new Error('没有图片来源')
    const key = this.key(book, src)
    const loading = this.pending.get(key)
    if (loading) return loading
    // 解码失败后用户点重试，绕开出错的派生文件，重新从 CBZ 或原站读取。
    // 加载器写入临时文件，成功后才替换已有缓存，不触碰原始书籍。
    if (!refresh && exists(key)) {
      try {
        fs.utimes(key, Date.now())
      } catch (_) {}
      return localUri(key)
    }
    if (this.waiting.length >= 64) throw new Error('图片加载繁忙')
    const job = this.fetch(key, book, page, src, thumbnail && !!page.thumb, eager, this.generation)
    this.pending.set(key, job)
    try {
      return await job
    } finally {
      this.pending.delete(key)
    }
  }

  private async fetch(key: string, book: Book, page: Page, src: string, thumb: boolean,
    eager: boolean, generation: number): Promise<string> {
    if (this.running >= 3) {
      await new Promise<void>((ready: () => void) => {
        if (eager) this.waiting.unshift(ready)
        else this.waiting.push(ready)
      })
    } else {
      this.running++
    }
    try {
      if (generation !== this.generation) throw new Error('书库已切换')
      mkdir(this.store.cache)
      if (book.mount) {
        const mount = this.store.shelf.mounts.find(v => v.id === book.mount)
        if (!mount || mount.inactive || book.cloud) throw new Error('挂载未就绪，请重新扫描')
        await activateVolume(mount)
        if (generation !== this.generation) throw new Error('书库已切换')
        if (src.startsWith('folder:')) await getFolderImage(mount.uri,page,key)
        else if (src.startsWith('zip:')) await unzipPage(this.archive(book),book.stamp,page,key,mount.uri,book.relative)
        else throw new Error('无法读取外部书页')
      } else if (src.startsWith('zip:')) {
        await unzipPage(this.archive(book), book.mount ? book.stamp : '', page, key)
      } else {
        if (!this.remote) throw new Error('联网服务未初始化')
        await this.remote.loadImage(src, thumb, key, eager)
      }
      if (generation !== this.generation) throw new Error('书库已切换')
      this.sinceTrim += fs.statSync(key).size
      if (this.sinceTrim > 12582912) this.enforce()
      return localUri(key)
    } finally {
      const next = this.waiting.shift()
      if (next) next()
      else this.running--
    }
  }
}
