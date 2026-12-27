import { fileIo as fs, hash, statfs } from '@kit.CoreFileKit'
import { exists, discardFile } from '../storage/Files'
import type { InstallIO } from './ModelPackage'
import { importPackage, MODEL_NAME, MODEL_BYTES, MODEL_SHA } from './ModelPackage'
import { languageName } from './Language'
import type { NativeRuntime } from './NativeRuntime'

class DeviceFiles implements InstallIO {
  private source: fs.File
  private dest?: fs.File
  private path: string
  private part: string
  private root: string
  constructor(input: fs.File, root: string) {
    this.source = input
    this.root = root
    this.path = root + '/' + MODEL_NAME
    this.part = this.path + '.part'
  }
  async inputSize(): Promise<number> { return (await fs.stat(this.source.fd)).size }
  async free(): Promise<number> { return await statfs.getFreeSize(this.root) }
  async openPart(): Promise<void> {
    this.dest = await fs.open(this.part, fs.OpenMode.WRITE_ONLY | fs.OpenMode.CREATE | fs.OpenMode.TRUNC)
  }
  async read(data: ArrayBuffer): Promise<number> { return await fs.read(this.source.fd, data) }
  async write(data: ArrayBuffer): Promise<number> {
    if (!this.dest) throw new Error('write')
    return await fs.write(this.dest.fd, data)
  }
  async closePart(): Promise<void> {
    if (!this.dest) return
    const file = this.dest
    this.dest = undefined
    try {
      await fs.fsync(file.fd)
    } finally {
      await fs.close(file)
    }
  }
  async digest(): Promise<string> { return await hash.hash(this.part, 'sha256') }
  async replace(): Promise<void> { await fs.rename(this.part, this.path) }
  async discard(): Promise<void> {
    if (this.dest) await fs.close(this.dest).catch(() => {})
    this.dest = undefined
    discardFile(this.part)
  }
}

// Only the public weights are app-wide. Words, caches and OCR results belong to one reader.
@ObservedV2
export class ModelStore {
  @Trace ready: boolean = false
  @Trace installed: boolean = false
  @Trace busy: boolean = false
  @Trace status: string = ''
  @Trace percent: number = -1
  @Trace revision: number = 0
  private path: string = ''
  private checked: string = ''
  private invalid: boolean = false
  private cancelled: boolean = false
  private runtime?: NativeRuntime
  private idle: number = -1

  inspect(root: string): void {
    if (!root || this.busy) return
    const path = root + '/' + MODEL_NAME
    if (this.path !== path) {
      this.path = path
      this.invalid = false
      this.checked = ''
      discardFile(path + '.part')
    }
    this.installed = exists(path)
    this.ready = !this.invalid && this.installed
  }

  async install(root: string, uri: string): Promise<void> {
    if (!root || !uri || this.busy) return
    this.inspect(root)
    this.busy = true
    this.cancelled = false
    this.percent = 0
    this.status = '正在检查模型'
    try {
      const file = await fs.open(uri, fs.OpenMode.READ_ONLY)
      try {
        const io = new DeviceFiles(file, root)
        await importPackage(io, () => !this.cancelled, (p: number) => {
          this.percent = p
          this.status = p === 100 ? '正在校验 SHA-256' : '正在导入 · ' + p + '%'
        })
      } finally {
        await fs.close(file).catch(() => {})
      }
      this.invalid = false
      this.ready = true
      this.installed = true
      this.checked = ''
      this.release()
      this.revision++
      this.status = '模型校验通过，可断网使用'
    } catch (e) {
      const code = (e as Error).message
      if (code === 'cancel') this.status = '已取消导入'
      else if (code === 'space') this.status = '请至少留出 1.4 GB 可用空间'
      else if (code === 'digest' || code === 'size') this.status = '文件不匹配，请选择完整的 Q4_K_M 版本'
      else this.status = '导入失败，请检查文件授权和存储空间'
    } finally {
      this.percent = -1
      this.busy = false
    }
  }

  stopImport(): void {
    this.cancelled = true
    this.status = '正在取消导入'
  }

  async remove(): Promise<void> {
    if (this.busy || !this.path) return
    this.busy = true
    try {
      this.release()
      if (exists(this.path)) await fs.unlink(this.path)
      this.checked = ''
      this.ready = false
      this.installed = false
      this.invalid = false
      this.revision++
      this.status = '已移除应用内的模型副本'
    } catch (_) {
      this.status = '移除失败，请稍后重试'
    } finally {
      this.busy = false
    }
  }

  private async verified(active: () => boolean): Promise<void> {
    const path = this.path
    if (!this.ready || !path) throw new Error('model')
    const stat = await fs.stat(path)
    if (!active()) throw new Error('cancelled')
    const stamp = path + '|' + stat.mtime + '|' + stat.size
    if (this.checked === stamp) return
    if (stat.size !== MODEL_BYTES || (await hash.hash(path, 'sha256')).toLowerCase() !== MODEL_SHA) {
      if (active() && !this.busy) {
        this.checked = ''
        this.invalid = true
        this.ready = false
        this.status = '模型校验失败，请重新导入'
        this.release()
      }
      throw new Error('digest')
    }
    if (active()) this.checked = stamp
  }

  async translate(code: string, input: string, active: () => boolean): Promise<string> {
    const revision = this.revision
    const valid = (): boolean => revision === this.revision && active()
    clearTimeout(this.idle)
    try {
      await this.verified(valid)
      if (!valid()) throw new Error('cancelled')
      if (!this.runtime) {
        const module = await import('./NativeRuntime')
        if (!valid()) throw new Error('cancelled')
        this.runtime = new module.NativeRuntime()
      }
      const result = await this.runtime.translate(this.path, languageName(code), input)
      if (!valid()) throw new Error('cancelled')
      return result
    } finally {
      if (this.runtime) this.idle = setTimeout(() => this.release(), 45000)
    }
  }

  interrupt(): void {
    try { this.runtime?.cancel() } catch (_) {}
  }

  release(): void {
    clearTimeout(this.idle)
    try { this.runtime?.release().catch(() => {}) } catch (_) {}
  }
}

let shared: ModelStore | undefined = undefined
export function modelStore(): ModelStore {
  if (!shared) shared = new ModelStore()
  return shared
}
