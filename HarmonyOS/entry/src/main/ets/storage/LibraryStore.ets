import { fileIo as fs } from '@kit.CoreFileKit'
import type { BusinessError } from '@kit.BasicServicesKit'
import { Shelf, Book, Page, ReadingRecord } from '../core/Models'
import { Accounts, decodeAccounts, decodeShelf, ReadingDelta, replay, validOwner } from '../core/Snapshot'
import { mkdir, exists, encoded, put, discardFile, folderFor, writeFile, writeJson, textFile, localUri } from './Files'

// 仅“文件不存在”可视作新书库。权限或 I/O 错误必须交给启动重试，不能被空快照覆盖。
function snapshotExists(path: string): boolean {
  try { return fs.accessSync(path) }
  catch (e) {
    if ((e as BusinessError).code === 13900002) return false
    throw e as Error
  }
}

function candidates(path: string): string[] {
  // 主文件仍在时以已提交的版本为准。两次换名之间中断时，完整的 .next 比 .prev 更新。
  return [path, path + '.next', path + '.prev'].filter((v: string) => snapshotExists(v))
}

function saveSnapshot(path: string, value: Object, recovering: boolean): void {
  if (!recovering) {
    writeJson(path, value, true)
    return
  }
  // .next 或 .prev 可能是唯一可用的数据。先写入独立临时文件，成功后才清理。
  const temp = path + '.repair'
  try {
    writeFile(temp, encoded(JSON.stringify(value)), true)
    fs.renameSync(temp, path)
    discardFile(path + '.next')
  } finally {
    discardFile(temp)
  }
}

export class LibraryStore {
  root: string = ''
  cache: string = ''
  base: string = ''
  accounts: Accounts = new Accounts()
  shelf: Shelf = new Shelf()
  private recoveredAccounts: boolean = false
  private recoveredShelf: boolean = false
  get recovered(): boolean { return this.recoveredAccounts || this.recoveredShelf }
  private entries: number = 0
  private known: Set<string> = new Set<string>()

  initialize(files: string, cache: string): void {
    this.base = files + '/library'
    mkdir(this.base)
    const path = this.base + '/accounts.json'
    const options = candidates(path)
    this.accounts = new Accounts()
    this.recoveredAccounts = false
    let valid = false
    for (const item of options) {
      const text = textFile(item, 262144)
      try {
        this.accounts = decodeAccounts(text)
        this.recoveredAccounts = item !== path
        valid = true
        break
      } catch (_) {}
    }
    if (!valid && options.length > 0) throw new Error('账号索引无法读取，已保留原始文件')
    this.open(this.accounts.active, cache)
  }

  open(owner: string, cache: string): void {
    if (!validOwner(owner)) throw new Error('用户编号无效')
    const dir = this.base + '/' + owner
    const media = cache + '/media/' + owner
    mkdir(dir + '/books')
    mkdir(dir + '/partial')
    mkdir(dir + '/online')
    // 媒体缓存按需创建。系统暂时无法写缓存时，仍允许浏览本机书架和恢复进度。
    let shelf = new Shelf()
    shelf.owner = owner
    const path = dir + '/shelf.json'
    const options = candidates(path)
    let valid = false
    let fallback = false
    for (const item of options) {
      const text = textFile(item)
      try {
        shelf = decodeShelf(text, owner)
        fallback = item !== path
        valid = true
        break
      } catch (_) {}
    }
    if (options.length > 0 && !valid) throw new Error('书库主文件和备份均无法读取，已暂停写入')
    const journal = dir + '/reading.log'
    this.entries = snapshotExists(journal) ? replay(shelf, textFile(journal, 33554432)) : 0
    this.recoveredShelf = fallback
    this.known = new Set<string>(Object.keys(shelf.titles))
    this.root = dir
    this.cache = media
    this.shelf = shelf
    this.accounts.active = owner
    for (const transfer of shelf.transfers) {
      if (transfer.state === 'running' || transfer.state === 'checking') transfer.state = 'paused'
    }
  }

  // 系统持久授权归应用所有，断开一个账号时不能撤销另一个账号仍使用的同一目录。
  sharedVolume(uri:string):boolean {
    try {
      for (const owner of fs.listFileSync(this.base)) {
        if (!validOwner(owner) || owner === this.shelf.owner) continue
        const paths = candidates(this.base + '/' + owner + '/shelf.json')
        if (!paths.length) continue
        const other = decodeShelf(textFile(paths[0]),owner)
        if (other.mounts.some(m => !m.inactive && m.uri === uri)) return true
      }
    } catch (_) {
      return true
    }
    return false
  }

  saveAccounts(): void {
    saveSnapshot(this.base + '/accounts.json', this.accounts, this.recoveredAccounts)
    this.recoveredAccounts = false
  }

  save(): void {
    if (!this.root) throw new Error('书库尚未打开')
    this.shelf.revision++
    const path = this.root + '/shelf.json'
    // 从上一份快照恢复时，保留那份可用快照，直至当前快照成功写入。
    saveSnapshot(path, this.shelf, this.recoveredShelf)
    this.recoveredShelf = false
    discardFile(this.root + '/reading.log')
    this.entries = 0
    this.known = new Set<string>(Object.keys(this.shelf.titles))
  }

  saveReading(record: ReadingRecord, book: Book): void {
    if (this.shelf.records[book.id] !== record || record.id !== book.id) return
    const delta = new ReadingDelta(++this.shelf.revision, record, this.known.has(book.id) ? undefined : book)
    const data = encoded('\n' + JSON.stringify(delta) + '\n')
    const path = this.root + '/reading.log'
    const handle = fs.openSync(path, fs.OpenMode.CREATE | fs.OpenMode.WRITE_ONLY | fs.OpenMode.APPEND)
    try {
      put(handle.fd, data)
    } finally {
      fs.closeSync(handle)
    }
    this.known.add(book.id)
    this.entries++
    if (this.entries >= 96 || data.byteLength > 65536) this.save()
  }

  index(book: Book): Page[] {
    const path = book.downloaded || book.mount || book.id.startsWith('local-') ?
      folderFor(this.root, book.id) + '/index.json' : this.root + '/online/' + book.id + '.json'
    if (!exists(path)) return []
    try {
      const pages = JSON.parse(textFile(path, 16777216)) as Page[]
      if (Array.isArray(pages) && pages.length > 0 && pages.length === book.count &&
        pages.every((p: Page) => !!p && typeof p.src === 'string' && p.src.length > 0 &&
          Number.isFinite(p.width) && Number.isFinite(p.height))) return pages
    } catch (_) {}
    return []
  }

  saveOnline(book: Book, pages: Page[]): void {
    if (/^[1-9]\d{0,10}$/.test(book.id) && pages.length === book.count) {
      writeJson(this.root + '/online/' + book.id + '.json', pages)
    }
  }

  cover(book: Book): string {
    if (book.downloaded || book.id.startsWith('local-') || book.mount) {
      const file = folderFor(this.root, book.id) + '/cover.jpg'
      if (exists(file)) return localUri(file)
    }
    return book.cover
  }
}
