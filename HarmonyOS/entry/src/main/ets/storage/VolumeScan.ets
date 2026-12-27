import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool } from '@kit.ArkTS'
import { Mount, Book } from '../core/Models'
import { newVolumeBook, mountedId, documentUri, Listing, VolumeBook } from '../core/Volumes'
import { cloudOnly, checkedUri, scanVolume, stageImages, PickerVolume } from './VolumeAccess'
import { prepare, publishBook, ImportJob } from './ImportService'
import { exists, folderFor, discardDir } from './Files'

export class SavedItem {
  path:string
  stamp:string
  images:boolean
  constructor(b:Book) {
    this.path = b.relative
    this.stamp = b.missing || b.cloud ? '' : b.stamp
    this.images = !!b.images
  }
}

export class ScanRequest {
  mount:Mount
  root:string
  known:Record<string,SavedItem> = {}
  only:string = ''
  constructor(mount:Mount,root:string,books:Book[],only:string = '') {
    this.mount = mount
    this.root = root
    for (const b of books) if (b.mount === mount.id) this.known[b.id] = new SavedItem(b)
    this.only = only
  }
}

export class ScanResult {
  books:Book[] = []
  seen:string[] = []
  skipped:number = 0
  complete:boolean = true
}

async function indexOne(input:ScanRequest,item:VolumeBook,stub:Book):Promise<Book> {
  const stage = fs.mkdtempSync(input.root + '/books/.import-')
  try {
    let b:Book
    if (stub.images) {
      b = await stageImages(input.mount,item,stage)
    } else {
      const job = new ImportJob()
      job.root = input.root
      job.source = checkedUri(input.mount.uri,item.relative)
      job.mount = input.mount.id
      job.relative = item.relative
      job.inspectAll = false
      job.report = false
      b = await prepare(job,stage)
      if (b.stamp !== stub.stamp) throw new Error('文件已变化')
    }
    if (taskpool.Task.isCanceled() || b.id !== stub.id) throw new Error('取消扫描')
    publishBook(input.root,stage,b)
    return b
  } catch (error) {
    discardDir(stage)
    throw new Error((error as Error).message || '索引建立失败')
  }
}

export async function scanAndIndex(input:ScanRequest):Promise<string> {
  const mount = input.mount
  if (!documentUri(mount.uri)) throw new Error('文件授权无效')
  const list = scanVolume(mount)
  const result = new ScanResult()
  result.complete = !list.incomplete && !input.only
  result.skipped = list.skipped
  const ids = new Set<string>()
  const total = list.entries.length
  for (let i=0;i<total;i++) {
    if (taskpool.Task.isCanceled()) throw new Error('已停止扫描')
    const item = list.entries[i]
    const stub = newVolumeBook(mount,item)
    if (input.only && stub.id !== input.only) continue
    const old = input.known[stub.id]
    if (ids.has(stub.id) || old && (old.path !== stub.relative || old.images !== stub.images)) {
      throw new Error('同一挂载出现重复的书目标识')
    }
    ids.add(stub.id)
    result.seen.push(stub.id)
    if (stub.cloud) {
      result.books.push(stub)
    } else if (!old?.stamp || old.stamp !== item.stamp || !exists(folderFor(input.root,stub.id) + '/index.json')) {
      try {
        result.books.push(await indexOne(input,item,stub))
      } catch (_) {
        result.skipped++
      }
    }
    if (i+1 === total || i % Math.max(1,Math.ceil(total/80)) === 0) taskpool.Task.sendData(i+1,total)
  }
  return JSON.stringify(result)
}

export function targets(mount:Mount,b:Book):string[] {
  if (mount.id !== b.mount || mountedId(mount.id,b.relative,!!b.images) !== b.id) throw new Error('挂载标识不符')
  if (!b.images) {
    const uri = checkedUri(mount.uri,b.relative)
    return cloudOnly(fs.lstatSync(uri)) ? [uri] : []
  }
  const tree = new PickerVolume(mount.uri)
  const pages:string[] = []
  for (const node of tree.children(b.relative)) {
    if (node.directory || !node.cloud || !/\.(png|jpe?g|gif|webp|avif|heic|heif|tiff?|bmp)$/i.test(node.name)) continue
    pages.push(checkedUri(mount.uri,(b.relative ? b.relative + '/' : '') + node.name))
  }
  return pages
}
