import type { LibraryModel } from '../state/LibraryModel'
import type { ReadingSession } from '../core/Reading'
import type { ImageReader } from './HarmonyVision'
import type { VisionIO } from './Workflow'
import { util } from '@kit.ArkTS'
import { ScriptTable } from './Language'
import { modelStore } from './ModelStore'
import { Scan } from './Lettering'

export class DeviceVision implements VisionIO {
  contextual: boolean = true
  private vm: LibraryModel
  private session: ReadingSession
  private reader?: ImageReader
  private table?: ScriptTable
  private direction: string = ''
  private translated: boolean = false
  constructor(vm: LibraryModel, session: ReadingSession) {
    this.vm = vm
    this.session = session
  }

  async scan(n: number, active: () => boolean, embedded: boolean): Promise<Scan> {
    const current = (): boolean => active() && this.session === this.vm.reader && this.vm.onScreen
    if (!current()) throw new Error('cancelled')
    const page = this.vm.pages[n - 1]
    if (!page) throw new Error('page')
    let path = ''
    try {
      path = await this.vm.media.get(this.session.book, page, false, true)
    } catch (_) {
      throw new Error('page')
    }
    if (!current()) throw new Error('cancelled')
    const kit = await import('./HarmonyVision')
    if (!current()) throw new Error('cancelled')
    const manager = this.vm.context?.resourceManager
    if (!manager) throw new Error('resource')
    if (!this.reader) this.reader = new kit.ImageReader()
    return await this.reader.recognize(path, manager, current, embedded)
  }

  available(): boolean {
    const store = modelStore()
    store.inspect(this.vm.context?.filesDir ?? '')
    return store.ready
  }

  async convert(target: string, input: string, active: () => boolean): Promise<string> {
    const direction = target === 'zh' ? 'TS' : 'ST'
    if (this.direction !== direction || !this.table) {
      const table = new ScriptTable()
      const manager = this.vm.context?.resourceManager
      if (!manager) throw new Error('resource')
      for (const part of ['Characters','Phrases']) {
        const raw = await manager.getRawFileContent(direction + part + '.txt')
        const data = util.TextDecoder.create('utf-8').decodeToString(raw)
        // Cooperatively parse the larger phrase list instead of blocking a page turn.
        let start = 0
        while (start < data.length) {
          if (!active()) throw new Error('cancelled')
          const end = data.indexOf('\n', start + 32768)
          table.add(data.slice(start, end < 0 ? data.length : end))
          if (end < 0) break
          start = end + 1
          await new Promise<void>((resolve) => { setTimeout(() => resolve(), 0) })
        }
      }
      if (!active()) throw new Error('cancelled')
      this.table = table
      this.direction = direction
    }
    return this.table.convert(input)
  }

  async translate(target: string, text: string, active: () => boolean): Promise<string> {
    this.translated = true
    return await modelStore().translate(target, text, active)
  }

  interrupt(): void {
    this.reader?.interrupt()
    if (this.translated) modelStore().interrupt()
  }

  release(): void {
    this.reader?.release()
    this.table = undefined
    this.direction = ''
    if (this.translated) modelStore().release()
    this.translated = false
  }
}
