import { fileIo as fs } from '@kit.CoreFileKit'
import { WireRequest, ResponseMeta, strongValidator, resumeSize, problem } from './Policy'
import { writeJson, discardFile, exists, ensureRoom, put, textFile, FileSource } from '../storage/Files'
import { MAX_BOOK } from '../core/Models'

export class RangeMarker {
  offset: number = 0
  validator: string = ''
  total: number = 0
}

export function marker(path: string): RangeMarker {
  if (exists(path) && exists(path + '.info')) {
    try {
      const old = JSON.parse(textFile(path + '.info',2048)) as RangeMarker
      const size = fs.statSync(path).size
      if (size > 0 && size < MAX_BOOK && strongValidator(old.validator) && !(old.total > 0 && size >= old.total)) {
        old.offset = size
        return old
      }
    } catch (_) {}
  }
  return new RangeMarker()
}

export class Incoming {
  req: WireRequest
  path: string
  progress: (bytes:number,total:number) => void
  private file?: fs.File
  private received: number = 0
  private start: number = 0
  private expected: number = 0
  private checkpoint: number = 0
  private delayed: boolean = false
  private newValidator: string = ''

  constructor(req: WireRequest,path: string,progress:(bytes:number,total:number) => void) {
    this.req = req
    this.path = path
    this.progress = progress
  }

  private open(meta: ResponseMeta): void {
    this.expected = resumeSize(this.req,meta)
    this.start = meta.status === 206 ? this.req.offset : 0
    if (this.start && (!exists(this.path) || fs.statSync(this.path).size !== this.start)) throw problem(416)
    if (this.expected > 0) ensureRoom(this.path.substring(0,this.path.lastIndexOf('/')),this.expected-this.start)
    this.newValidator = strongValidator(meta.etag) ? meta.etag : strongValidator(meta.modified) ? meta.modified : ''
    if (this.start === 0) discardFile(this.path + '.info')
    this.file = fs.openSync(this.path,fs.OpenMode.WRITE_ONLY | fs.OpenMode.CREATE |
      (this.start > 0 ? fs.OpenMode.APPEND : fs.OpenMode.TRUNC))
    const tag = new RangeMarker()
    tag.validator = this.newValidator
    tag.total = this.expected
    if (tag.validator) writeJson(this.path + '.info',tag)
    this.progress(this.start,this.expected)
  }

  accept(data: ArrayBuffer,meta?: ResponseMeta): void {
    if (this.req.canceled()) throw problem(499)
    if (!data.byteLength) return
    if (!this.file) {
      if (meta) this.open(meta)
      else {
        // 部分系统在收到首块时尚未交付响应头。先单独落盘，确认状态、范围与校验标识后才拼接。
        this.delayed = true
        this.file = fs.openSync(this.path + '.segment',fs.OpenMode.WRITE_ONLY | fs.OpenMode.CREATE | fs.OpenMode.TRUNC)
      }
    }
    if (!this.file) throw new Error('下载文件无法打开')
    const bytes = this.received + data.byteLength
    if (this.start + bytes > MAX_BOOK || (this.expected > 0 && this.start + bytes > this.expected)) throw problem(413)
    put(this.file.fd,data)
    this.received = bytes
    if (Date.now() - this.checkpoint > 170) {
      this.checkpoint = Date.now()
      this.progress(this.start + bytes,this.expected)
    }
  }

  private closeFile(): void {
    if (this.file) {
      const handle = this.file
      this.file = undefined
      fs.closeSync(handle)
    }
  }

  close(): void {
    this.closeFile()
    discardFile(this.path + '.segment')
  }

  async finish(meta: ResponseMeta): Promise<void> {
    const size = resumeSize(this.req,meta)
    const start = meta.status === 206 ? this.req.offset : 0
    if (this.req.canceled()) throw problem(499)
    if (this.received <= 0 || (size && start + this.received !== size)) throw new Error('下载中断，请尝试续传')
    if (this.delayed) {
      this.closeFile()
      const temp = new FileSource(this.path + '.segment')
      try {
        this.open(meta)
        if (!this.file || temp.length !== this.received) throw problem(416)
        const fd = this.file.fd
        for (let i = 0; i < temp.length; i += 1048576) {
          if (this.req.canceled()) throw problem(499)
          const chunk = temp.read(i,Math.min(1048576,temp.length-i))
          await fs.write(fd,chunk.buffer as ArrayBuffer).then((written:number) => {
            if (written !== chunk.byteLength) throw new Error('磁盘写入不完整')
          })
        }
      } finally {
        temp.close()
      }
    }
    if (this.start !== start) throw problem(416)
    if (this.file) await fs.fsync(this.file.fd)
    this.closeFile()
    if (fs.statSync(this.path).size !== start + this.received) throw problem(416)
    discardFile(this.path + '.info')
    this.progress(start + this.received,start + this.received)
  }
}
