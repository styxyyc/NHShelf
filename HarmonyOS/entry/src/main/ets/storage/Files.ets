import { fileIo as fs, fileUri, statfs } from '@kit.CoreFileKit'
import { util } from '@kit.ArkTS'
import type { ByteSource } from '../core/Archive'
import { MAX_BOOK } from '../core/Models'

export function exists(path: string): boolean {
  try {
    return fs.accessSync(path)
  } catch (_) {
    return false
  }
}

export function mkdir(dir: string): void {
  if (!exists(dir)) fs.mkdirSync(dir, true)
}

export function discardFile(path: string): void {
  try {
    if (exists(path)) fs.unlinkSync(path)
  } catch (_) {}
}

// 调用方只能传应用内部生成的工作目录。永远不递归操作 Picker 的 URI。
export function discardDir(dir: string): void {
  if (!dir.startsWith('/') || dir.includes('..') || dir.length < 16) return
  try {
    if (exists(dir)) fs.rmdirSync(dir)
  } catch (_) {}
}

export function folderFor(root: string, id: string): string {
  if (!/^(?:local-[a-z0-9-]+|mounted-[a-z0-9-]+|[1-9]\d{0,10})$/.test(id)) throw new Error('作品编号无效')
  return root + '/books/' + id
}

export function nameFrom(uri: string): string {
  try {
    const value = new fileUri.FileUri(uri).name
    try {
      return decodeURIComponent(value).slice(0, 512)
    } catch (_) {
      return value.slice(0, 512)
    }
  } catch (_) {
    return '漫画'
  }
}

export function localUri(path: string): string {
  return fileUri.getUriFromPath(path)
}

export function ensureRoom(dir: string, bytes: number): void {
  if (statfs.getFreeSizeSync(dir) < bytes + 67108864) throw new Error('设备空间不足，请先清理存储空间')
}

export function put(fd: number, bytes: ArrayBuffer): void {
  let wrote = 0
  while (wrote < bytes.byteLength) {
    const len = fs.writeSync(fd, wrote === 0 ? bytes : bytes.slice(wrote))
    if (len <= 0) throw new Error('保存失败，空间可能不足')
    wrote += len
  }
}

export function writeFile(path: string, bytes: ArrayBuffer, sync: boolean = false): void {
  const file = fs.openSync(path, fs.OpenMode.WRITE_ONLY | fs.OpenMode.CREATE | fs.OpenMode.TRUNC)
  try {
    put(file.fd, bytes)
    if (sync) fs.fsyncSync(file.fd)
  } finally {
    fs.closeSync(file)
  }
}

export function encoded(data: string): ArrayBuffer {
  const bytes = new util.TextEncoder().encodeInto(data)
  return bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer
}

export function writeJson(path: string, obj: Object, backup: boolean = false): void {
  const next = path + '.next'
  try {
    writeFile(next, encoded(JSON.stringify(obj)), backup)
    if (backup && exists(path)) fs.renameSync(path, path + '.prev')
    fs.renameSync(next, path)
  } catch (error) {
    discardFile(next)
    if (backup && !exists(path) && exists(path + '.prev')) fs.renameSync(path + '.prev', path)
    throw new Error('数据未能保存，请检查剩余空间')
  }
}

export function textFile(path: string, limit: number = 67108864): string {
  if (fs.statSync(path).size > limit) throw new Error('索引或备份过大')
  return fs.readTextSync(path)
}

export class FileSource implements ByteSource {
  file: fs.File
  length: number
  mtime: number

  constructor(path: string) {
    const handle = fs.openSync(path, fs.OpenMode.READ_ONLY)
    try {
      const stat = fs.statSync(handle.fd)
      this.length = stat.size
      this.mtime = stat.mtime
      this.file = handle
    } catch (_) {
      fs.closeSync(handle)
      throw new Error('读取源文件失败，请重新选择')
    }
  }

  close(): void {
    fs.closeSync(this.file)
  }

  read(at: number, count: number): Uint8Array {
    if (at < 0 || count < 0 || at + count > this.length || count > 67108864) throw new Error('文件读取超出范围')
    const output = new ArrayBuffer(count)
    if (fs.lseek(this.file.fd, at, fs.WhenceType.SEEK_SET) !== at) throw new Error('文件无法定位')
    let offset = 0
    while (offset < count) {
      const piece = offset === 0 ? output : new ArrayBuffer(count - offset)
      const length = fs.readSync(this.file.fd, piece)
      if (length <= 0) throw new Error('文件未完全读取')
      if (offset > 0) new Uint8Array(output).set(new Uint8Array(piece, 0, length), offset)
      offset += length
    }
    return new Uint8Array(output)
  }
}

export function copyData(source: FileSource, dest: string, progress?: (n:number,total:number) => void): void {
  if (source.length <= 0 || source.length > MAX_BOOK) throw new Error('空文件或文件超过 2 GiB')
  const mode = dest.startsWith('file:') ? fs.OpenMode.WRITE_ONLY :
    fs.OpenMode.CREATE | fs.OpenMode.WRITE_ONLY
  const file = fs.openSync(dest, mode)
  try {
    const input = fs.statSync(source.file.fd)
    const output = fs.statSync(file.fd)
    if (input.ino === output.ino) throw new Error('请选择与源文件不同的导出位置')
    if (output.size > 0) {
      if (dest.startsWith('file:')) throw new Error('目标已有内容，请选择新的空文件')
      fs.truncateSync(file.fd,0)
    }
    let previous = 0
    for (let at = 0; at < source.length; at += 1048576) {
      put(file.fd, source.read(at, Math.min(1048576, source.length - at)).buffer as ArrayBuffer)
      const done = Math.min(source.length,at + 1048576)
      if (progress && (done === source.length || done - previous >= source.length / 80)) {
        progress(done,source.length)
        previous = done
      }
    }
    fs.fsyncSync(file.fd)
  } finally {
    fs.closeSync(file)
  }
}

export function copyFrom(path: string, dest: string, progress?: (n:number,total:number) => void): void {
  const source = new FileSource(path)
  try {
    copyData(source, dest, progress)
  } finally {
    source.close()
  }
}
