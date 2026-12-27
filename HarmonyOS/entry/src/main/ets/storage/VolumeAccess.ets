import { fileIo as fs, fileShare, cloudSync } from '@kit.CoreFileKit'
import { taskpool } from '@kit.ArkTS'
import { Book, Mount, Page, MAX_PAGE } from '../core/Models'
import type { VolumeSource } from '../core/Volumes'
import { VolumeBook, mountedUri, EntryInfo, Listing, archiveInfo, enumerate, newVolumeBook,
  relativeOK, documentUri } from '../core/Volumes'
import { applyMetadata, utf8 } from '../core/Archive'
import { FileSource, mkdir, discardFile, writeFile, writeJson } from './Files'
import { inspectImage } from './Images'

function policy(uri:string):fileShare.PolicyInfo[] {
  if (!documentUri(uri)) throw new Error('不支持此文件位置')
  return [{uri:uri,operationMode:fileShare.OperationMode.READ_MODE}]
}

export async function rememberVolume(uri:string):Promise<boolean> {
  try {
    if (!canIUse('SystemCapability.FileManagement.AppFileService.FolderAuthorization')) return false
    const policies = policy(uri)
    await fileShare.persistPermission(policies)
    const ok = await fileShare.checkPersistentPermission(policies)
    return ok[0] === true
  } catch (_) { return false }
}

export async function activateVolume(mount:Mount):Promise<void> {
  if (!mount.persistent) return
  try {
    await fileShare.activatePermission(policy(mount.uri))
  } catch (_) {
    // 临时授权仍可能有效，由实际的只读操作判定。
  }
}

export async function releaseVolume(mount:Mount):Promise<boolean> {
  if (!mount.persistent) return true
  try {
    await fileShare.revokePermission(policy(mount.uri))
    return true
  } catch (_) { return false }
}

// 文件名取自系统列表，逐级检查链接。目录遍历和页面读取均在任务池中执行。
export function checkedUri(root:string,relative:string):string {
  let uri = mountedUri(root,'')
  if (fs.lstatSync(uri).isSymbolicLink()) throw new Error('跳过符号链接')
  if (!relative) return uri
  if (!relativeOK(relative)) throw new Error('目录项有误')
  for (const part of relative.split('/')) {
    uri = mountedUri(uri,part)
    if (fs.lstatSync(uri).isSymbolicLink()) throw new Error('跳过符号链接')
  }
  return uri
}

// SDK 26 的 Stat.location 使用未导出的 LocationType，声明中仅云端为 1 << 1。
export function cloudOnly(stat:fs.Stat):boolean { return Number(stat.location) === (1 << 1) }

function inspect(name:string,stat:fs.Stat):EntryInfo {
  return new EntryInfo(name,stat.size,stat.mtime,stat.isDirectory(),cloudOnly(stat))
}

export class PickerVolume implements VolumeSource {
  root:string
  inaccessible:number = 0
  constructor(uri:string) { this.root = uri }
  canceled():boolean { return taskpool.Task.isCanceled() }

  children(relative:string):EntryInfo[] {
    const records:EntryInfo[] = []
    const uri = checkedUri(this.root,relative)
    const dir = fs.openSync(uri,fs.OpenMode.READ_ONLY | fs.OpenMode.DIR)
    try {
      const path = dir.path
      if (!path || !path.startsWith('/') || path === '/') throw new Error('无法枚举此目录')
      const names = fs.listFileSync(path,{listNum:60001})
      if (names.length > 60000) throw new Error('目录过大')
      for (const name of names) {
        if (this.canceled()) throw new Error('已停止')
        if (!relativeOK(name) || name.includes('/')) continue
        try {
          const stat = fs.lstatSync(path.replace(/\/$/,'') + '/' + name)
          if (stat.isSymbolicLink() || !(stat.isDirectory() || stat.isFile())) continue
          records.push(inspect(name,stat))
        } catch (_) { this.inaccessible++ }
      }
    } finally { fs.closeSync(dir) }
    return records
  }
}

export function scanVolume(mount:Mount):Listing {
  if (!mount.single) {
    const tree = new PickerVolume(mount.uri)
    const list = enumerate(tree)
    if (tree.inaccessible) {
      list.incomplete = true
      list.skipped += tree.inaccessible
    }
    return list
  }
  const stat = fs.lstatSync(checkedUri(mount.uri,''))
  if (!stat.isFile()) throw new Error('请选择漫画压缩包')
  const list = new Listing()
  list.entries = [archiveInfo('',inspect(mount.title,stat))]
  return list
}

export function folderBytes(root:string,page:Page):ArrayBuffer {
  if (!page.src.startsWith('folder:')) throw new Error('页面索引有误')
  const uri = checkedUri(root,page.src.slice(7))
  const input = new FileSource(uri)
  try {
    if (input.length > MAX_PAGE || input.length < 1 || input.length + '-' + input.mtime !== page.fileStamp) {
      throw new Error('挂载文件已变化，请重新扫描')
    }
    return input.read(0,input.length).buffer as ArrayBuffer
  } finally { input.close() }
}

export async function stageImages(mount:Mount,info:VolumeBook,dir:string):Promise<Book> {
  const book = newVolumeBook(mount,info)
  if (!book.images || book.cloud) throw new Error('所选的图片尚未下载')
  if (info.meta) {
    try {
      const metadata = new FileSource(checkedUri(mount.uri,info.meta))
      try {
        if (metadata.length <= 262144) applyMetadata(utf8(metadata.read(0,metadata.length)),book)
      } finally { metadata.close() }
    } catch (_) {}
  }
  const first = await inspectImage(folderBytes(mount.uri,info.pages[0]),dir + '/cover.jpg')
  for (const page of info.pages) {
    page.width = first.width
    page.height = first.height
  }
  writeJson(dir + '/index.json',info.pages)
  writeJson(dir + '/book.json',book)
  return book
}

export async function readFolderPage(root:string,page:Page,output:string):Promise<void> {
  const data = folderBytes(root,page)
  await inspectImage(data)
  const temp = output + '.part'
  try {
    writeFile(temp,data)
    fs.renameSync(temp,output)
  } finally { discardFile(temp) }
}

export class CloudFetch {
  private cancel?:() => void
  stop():void { this.cancel?.() }

  async waitFor(uri:string,progress:(n:number,total:number) => void):Promise<void> {
    if (!documentUri(uri) || !canIUse('SystemCapability.FileManagement.DistributedFileService.CloudSync.Core')) {
      throw new Error('请先在系统文件管理中下载，再重新扫描')
    }
    const cache = new cloudSync.CloudFileCache()
    await new Promise<void>((resolve:() => void,reject:(reason:Error) => void) => {
      let closed = false
      let timer:number = -1
      const finish = (ok:boolean):void => {
        if (closed) return
        closed = true
        this.cancel = undefined
        clearTimeout(timer)
        try { cache.off('progress') } catch (_) {}
        if (ok) resolve()
        else reject(new Error('云端文件未就绪，请在文件管理中下载后重试'))
      }
      const cancel = ():void => {
        if (closed) return
        try { cache.stop(uri,false).catch(() => {}) } catch (_) {}
        finish(false)
      }
      this.cancel = cancel
      timer = setTimeout(cancel,90000)
      try {
        cache.on('progress',(p:cloudSync.DownloadProgress) => {
          if (p.uri !== uri || closed) return
          if (p.state === cloudSync.State.RUNNING) {
            clearTimeout(timer)
            timer = setTimeout(cancel,90000)
            if (p.size > 0) progress(p.processed,p.size)
          } else finish(p.state === cloudSync.State.COMPLETED)
        })
        cache.start(uri).catch(() => finish(false))
      } catch (_) { finish(false) }
    })
  }
}
