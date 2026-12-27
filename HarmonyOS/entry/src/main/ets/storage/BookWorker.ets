import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool, util } from '@kit.ArkTS'
import { Book, Page, MAX_PAGE, idHash } from '../core/Models'
import { ComicZip, safeMember } from '../core/Archive'
import { crc32, inflate } from '../core/Inflate'
import { FileSource, writeJson, mkdir, exists, folderFor, copyFrom, discardDir, discardFile,
  nameFrom, writeFile, ensureRoom } from './Files'
import { checkedUri, readFolderPage } from './VolumeAccess'
import { inspectImage } from './Images'

import { sourceStamp, prepare, publishBook, ImportJob } from './ImportService'
export { ImportJob } from './ImportService'

@Concurrent
async function runImport(json: string): Promise<string> {
  const job = JSON.parse(json) as ImportJob
  const stage = fs.mkdtempSync(job.root + '/books/.import-')
  try {
    const book = await prepare(job, stage)
    if (taskpool.Task.isCanceled()) throw new Error('已取消导入')
    publishBook(job.root, stage, book)
    return JSON.stringify(book)
  } catch (error) {
    discardDir(stage)
    throw new Error((error as Error).message || '导入失败，检查文件授权和空间')
  }
}

export class BookImport {
  private task?: taskpool.Task

  async run(job: ImportJob, onProgress: (n: number, total: number) => void): Promise<Book> {
    if (this.task) throw new Error('正在处理另一份漫画')
    const t = new taskpool.Task(runImport, JSON.stringify(job))
    t.onReceiveData(onProgress)
    this.task = t
    try {
      return JSON.parse(await taskpool.execute(t) as string) as Book
    } finally {
      this.task = undefined
    }
  }

  cancel(): void {
    if (!this.task) return
    try {
      taskpool.cancel(this.task)
    } catch (_) {}
  }
}

@Concurrent
function exportCopy(input: string, dest: string): void {
  if (!dest.startsWith('file:')) throw new Error('未选择目标文件')
  copyFrom(input, dest, (n:number,total:number) => { taskpool.Task.sendData(n,total) })
}

export async function exportArchive(path: string, uri: string, report: (n:number,total:number) => void = () => {}): Promise<void> {
  const t = new taskpool.Task(exportCopy,path,uri)
  t.onReceiveData(report)
  await taskpool.execute(t)
}

@Concurrent
async function extractPage(path: string, stamp: string, json: string, output: string,
  volume:string, relative:string): Promise<string> {
  if (volume && checkedUri(volume,relative) !== path) throw new Error('外部文件位置已变化')
  const page: Page = JSON.parse(json) as Page
  if (page.length <= 0 || page.length > MAX_PAGE + 65536 || page.size <= 0 || page.size > MAX_PAGE) {
    throw new Error('无效页索引')
  }
  const file = new FileSource(path)
  let data: Uint8Array
  try {
    if (stamp && stamp !== sourceStamp(file)) throw new Error('挂载文件已变化，请重新扫描')
    const bytes = file.read(page.offset, page.length)
    data = page.deflate ? inflate(bytes, page.size) : bytes
    if (data.length !== page.size || crc32(data) !== page.crc) throw new Error('书页校验失败')
  } finally {
    file.close()
  }
  if (stamp) await inspectImage(data.buffer as ArrayBuffer)
  const temp = output + '.part'
  try {
    writeFile(temp, data.buffer as ArrayBuffer)
    fs.renameSync(temp, output)
  } finally {
    discardFile(temp)
  }
  return output
}

export { mountedUri } from '../core/Volumes'

@Concurrent
async function extractImage(root:string,json:string,output:string):Promise<void> {
  await readFolderPage(root,JSON.parse(json) as Page,output)
}

export async function getFolderImage(root:string,page:Page,output:string):Promise<void> {
  await taskpool.execute(extractImage,root,JSON.stringify(page),output)
}

export async function unzipPage(path: string, stamp: string, page: Page, output: string,
  volume:string = '', relative:string = ''): Promise<string> {
  return await taskpool.execute(extractPage, path, stamp, JSON.stringify(page), output, volume, relative) as string
}
