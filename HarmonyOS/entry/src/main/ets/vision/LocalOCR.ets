import lens from 'libnhocr.so'
import type { resourceManager } from '@kit.LocalizationKit'
import { Observation } from './Detection'
import { Box } from './Lettering'

export class LocalOCR {
  private weights: ArrayBuffer[] = []

  interrupt(): void { lens.cancel() }
  clear(): void { this.weights = [] }

  async read(manager: resourceManager.ResourceManager, data: Uint8Array, w: number, h: number,
    active: () => boolean): Promise<Observation[]> {
    if (!this.weights.length) {
      const files: ArrayBuffer[] = []
      for (const item of ['det.param','det.bin','rec.param','rec.bin','ko.param','ko.bin']) {
        if (!active()) throw new Error('cancelled')
        const value = await manager.getRawFileContent('ocr/' + item)
        const buffer = value.buffer as ArrayBuffer
        files.push(value.byteOffset === 0 && value.byteLength === buffer.byteLength ?
          buffer : buffer.slice(value.byteOffset,value.byteOffset + value.byteLength))
      }
      if (!active()) throw new Error('cancelled')
      this.weights = files
    }
    if (!active()) throw new Error('cancelled')
    const a = this.weights
    const rows = await lens.scan(data.buffer as ArrayBuffer, w, h, a[0], a[1], a[2], a[3], a[4], a[5])
    const result: Observation[] = []
    for (const r of rows) result.push(new Observation(r.value, new Box(r.x, r.y, r.width, r.height)))
    return result
  }
}
