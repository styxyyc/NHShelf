import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool, util } from '@kit.ArkTS'
import { Book, Page, MAX_PAGE, idHash } from '../core/Models'
import { ComicZip, safeMember } from '../core/Archive'
import { crc32, inflate } from '../core/Inflate'
import { FileSource, writeJson, mkdir, exists, folderFor, copyFrom, discardDir, discardFile,
  nameFrom, writeFile, ensureRoom } from './Files'
import { inspectImage } from './Images'

export class ImportJob {
  root: string = ''
  source: string = ''
  mount: string = ''
  relative: string = ''
  site?: Book
  inspectAll: boolean = true
  report: boolean = true
}

export function sourceStamp(source: FileSource): string {
  return source.length + '-' + source.mtime
}

function jobBook(job: ImportJob): Book {
  if (job.site) {
    if (!/^[1-9]\d{0,10}$/.test(job.site.id)) throw new Error('在线编号有误')
    return job.site
  }
  const book = new Book()
  book.title = nameFrom(job.source).replace(/\.(cbz|zip)$/i, '') || '未命名漫画'
  book.mount = job.mount
  book.relative = job.relative
  book.id = job.mount ? 'mounted-' + idHash(job.mount + '/' + job.relative).toString(36) :
    'local-' + util.generateRandomUUID().toLowerCase()
  return book
}

function sendProgress(done: number, total: number): void {
  if (taskpool.Task.isCanceled()) throw new Error('已取消导入')
  if (done === total || done % Math.max(1, Math.ceil(total / 50)) === 0) {
    try {
      taskpool.Task.sendData(done, total)
    } catch (_) {}
  }
}

export async function prepare(job: ImportJob, dir: string): Promise<Book> {
  const book = jobBook(job)
  const core = await import('../core/NativeShelf')
  const input = new FileSource(job.source)
  try {
    const zip = new ComicZip(input)
    if (job.site && book.count > 0 && book.count !== zip.pages.length) throw new Error('下载包页数与作品不一致')
    if (!job.mount) ensureRoom(job.root, input.length)
    book.bytes = input.length
    book.stamp = sourceStamp(input)
    book.count = zip.pages.length
    book.downloaded = job.site !== undefined
    book.added = Date.now()
    if (!job.site) zip.metadata(input, book, core.metadata)
  } finally {
    input.close()
  }
  const archive = job.mount ? job.source : dir + '/book.cbz'
  if (!job.mount) copyFrom(job.source, archive, (done:number,total:number) => {
    if (taskpool.Task.isCanceled()) throw new Error('已取消导入')
    if (job.report) taskpool.Task.sendData(Math.floor(200 * done / total),1000)
  })
  const file = new FileSource(archive)
  const pages: Page[] = []
  try {
    const zip = new ComicZip(file)
    if (file.length !== book.bytes || zip.pages.length !== book.count) throw new Error('源文件已变化，请重试')
    for (let i = 0; i < zip.pages.length; i++) {
      const meta = zip.pages[i]
      let page = new Page('', pages[0]?.width ?? 0, pages[0]?.height ?? 0)
      if (i === 0 || job.inspectAll) {
        const data = zip.extract(file, meta, core.unpack)
        try {
          page = await inspectImage(data.buffer as ArrayBuffer, i === 0 ? dir + '/cover.jpg' : '')
        } catch (_) {
          throw new Error('第 ' + (i + 1) + ' 页无法解码，请检查图片和剩余空间')
        }
      } else {
        zip.locate(file, meta)
      }
      page.src = 'zip:' + (i + 1)
      page.offset = meta.start
      page.length = meta.compressed
      page.size = meta.size
      page.crc = meta.crc
      page.deflate = meta.method === 8
      pages.push(page)
      const total = zip.pages.length
      const done = i + 1
      if (!job.report) {
        if (taskpool.Task.isCanceled()) throw new Error('已停止扫描')
      } else if (job.mount) sendProgress(done,total)
      else if (done === total || done % Math.max(1,Math.ceil(total / 80)) === 0) {
        if (taskpool.Task.isCanceled()) throw new Error('已取消导入')
        taskpool.Task.sendData(200 + Math.floor(800 * done / total),1000)
      }
    }
  } finally {
    file.close()
  }
  writeJson(dir + '/index.json', pages)
  writeJson(dir + '/book.json', book)
  return book
}

export function publishBook(root: string, stage: string, book: Book): void {
  const dest = folderFor(root, book.id)
  const prev = dest + '.prior'
  if (exists(prev) && !exists(dest)) fs.renameSync(prev, dest)
  if (exists(dest)) {
    if (!book.downloaded && !book.mount) throw new Error('本机标识重复')
    discardDir(prev)
    fs.renameSync(dest, prev)
  }
  try {
    fs.renameSync(stage, dest)
  } catch (_) {
    if (exists(prev) && !exists(dest)) fs.renameSync(prev, dest)
    throw new Error('安装书目失败，旧副本已保留')
  }
  discardDir(prev)
}
