import { Mount, Book, Shelf, Page, idHash, MAX_BOOK, MAX_COUNT, MAX_PAGE, boundPage, clamp } from './Models'
import { visibleMember, safeMember, natural, imageName } from './Archive'

export function relativeOK(name:string):boolean {
  return safeMember(name) && visibleMember(name) && !name.split('/').includes('')
}

export function documentUri(uri:string):boolean {
  return /^file:\/\/[^/?#\\]*\/[^?#\\\u0000-\u001f]+$/.test(uri) &&
    !/(?:^|\/)(?:\.|%2e){1,2}(?:\/|$)/i.test(uri) && !/%(?:2f|5c|00)/i.test(uri)
}

export function mountedUri(uri:string,relative:string):string {
  if (!documentUri(uri) || relative && !relativeOK(relative)) throw new Error('挂载位置不正确')
  if (!relative) return uri
  return uri.replace(/\/$/, '') + '/' + relative.split('/').map((s:string) => encodeURIComponent(s)).join('/')
}

export function mountedId(mount:string,relative:string,images:boolean = false):string {
  return 'mounted-' + idHash(mount + '/' + relative + (images ? '/' : '')).toString(36)
}

export class EntryInfo {
  name:string
  length:number
  mtime:number
  directory:boolean
  cloud:boolean
  constructor(name:string,length:number,mtime:number,directory:boolean = false,cloud:boolean = false) {
    this.name = name
    this.length = length
    this.mtime = mtime
    this.directory = directory
    this.cloud = cloud
  }
}

export class VolumeBook {
  relative:string
  bytes:number = 0
  stamp:string = ''
  pages:Page[] = []
  meta:string = ''
  cloud:boolean = false
  constructor(relative:string) {
    this.relative = relative
  }
}

export class Listing {
  entries:VolumeBook[] = []
  skipped:number = 0
  incomplete:boolean = false
}

export interface VolumeSource {
  children(relative:string):EntryInfo[]
  canceled():boolean
}

function appendPath(base:string,name:string):string {
  return base ? base + '/' + name : name
}

export function archiveInfo(path:string,child:EntryInfo):VolumeBook {
  if (child.length > MAX_BOOK || child.length < 0 || !Number.isSafeInteger(child.length) ||
      !/\.(zip|cbz)$/i.test(child.name)) throw new Error('不支持的文件类型或文件超过限制')
  const item = new VolumeBook(path)
  item.stamp = child.length + '-' + child.mtime
  item.bytes = child.length
  item.cloud = child.cloud
  return item
}

// 枚举只读取目录和属性。云端条目在用户点开之前不读封面、不解压。
export function enumerate(source:VolumeSource):Listing {
  const result = new Listing()
  const pending:string[] = ['']
  let checked = 0
  while (pending.length) {
    if (source.canceled()) throw new Error('已停止扫描')
    const path = pending.pop() ?? ''
    let children:EntryInfo[]
    try {
      children = source.children(path)
    } catch (_) {
      if (!path) throw new Error('无法打开文件夹，请检查系统授权')
      result.incomplete = true
      result.skipped++
      continue
    }
    checked += children.length
    if (checked > 60000) throw new Error('目录过大，请选择较小的子文件夹')
    const item = new VolumeBook(path)
    const versions:string[] = []
    const names = new Set<string>()
    let overflow = false
    children.sort((a:EntryInfo,b:EntryInfo) => natural(a.name,b.name))
    for (const child of children) {
      const name = child.name
      const relative = appendPath(path,name)
      if (name.includes('/') || !relativeOK(relative) || names.has(name)) continue
      names.add(name)
      if (child.directory) {
        if (relative.split('/').length <= 64) pending.push(relative)
        else {
          result.incomplete = true
          result.skipped++
        }
      } else if (/\.(cbz|zip)$/i.test(name)) {
        try { result.entries.push(archiveInfo(relative,child)) }
        catch (_) { result.skipped++ }
      } else if (name.toLowerCase() === 'comicinfo.xml' && child.length <= 262144 && !child.cloud) {
        item.meta = relative
        versions.push(relative + '/' + child.length + '-' + child.mtime)
      } else if (imageName(name)) {
        if (child.length > MAX_PAGE || !Number.isSafeInteger(child.length) || child.length < 0) {
          result.skipped++
          continue
        }
        item.cloud = item.cloud || child.cloud
        item.bytes += child.length
        if (item.bytes > MAX_BOOK || item.pages.length >= MAX_COUNT) {
          overflow = true
          continue
        }
        const page = new Page('folder:' + relative,0,0)
        page.size = child.length
        page.fileStamp = child.length + '-' + child.mtime
        item.pages.push(page)
        versions.push(relative + '/' + page.fileStamp)
      }
    }
    if (overflow) result.skipped++
    else if (item.pages.length) {
      item.stamp = 'dir-' + idHash(versions.join('\n')).toString(36)
      result.entries.push(item)
    }
  }
  return result
}

export function newVolumeBook(mount:Mount,info:VolumeBook):Book {
  const b = new Book()
  b.mount = mount.id
  b.relative = info.relative
  b.images = info.pages.length > 0
  b.id = mountedId(mount.id,info.relative,b.images)
  b.title = (info.relative.split('/').pop() || mount.title).replace(/\.(zip|cbz)$/i,'')
  b.bytes = info.bytes
  b.stamp = info.stamp
  b.cloud = info.cloud
  b.count = info.pages.length
  b.added = Date.now()
  return b
}

export function installVolumeBook(shelf:Shelf,b:Book):void {
  const old = shelf.titles[b.id]
  if (old && (old.mount !== b.mount || old.relative !== b.relative || !!old.images !== !!b.images)) {
    throw new Error('挂载编号冲突，请换一个文件夹')
  }
  if (old) b.added = old.added || b.added
  const r = shelf.records[b.id]
  if (r && b.count > 0 && !b.cloud) {
    r.page = r.page ? boundPage(r.page,b.count) : 0
    if (r.coverPage > b.count) r.coverPage = 0
    if (r.groupFrom > b.count) r.groupFrom = 0
    r.marks = r.marks.filter((p:number) => p > 0 && p <= b.count)
    if (old && old.count !== b.count) {
      r.completedRun = false
      r.fraction = 0
    }
  }
  shelf.titles[b.id] = b
}

export function finishScan(shelf:Shelf,mount:Mount,seen:Set<string>,complete:boolean):number {
  let absent = 0
  if (!complete) return 0
  for (const book of Object.values(shelf.titles)) {
    if (book.mount !== mount.id || seen.has(book.id)) continue
    if (!book.missing) absent++
    book.missing = true
  }
  return absent
}
