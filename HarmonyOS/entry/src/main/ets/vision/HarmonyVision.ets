// Only loaded when text is explicitly requested or enabled for the book.
import { image } from '@kit.ImageKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import type { resourceManager } from '@kit.LocalizationKit'
import type { CoreOCR } from './CoreOCR'
import type { LocalOCR } from './LocalOCR'
import { Line, Scan, groupLines } from './Lettering'
import { Slice, Observation, placeLine, planSlices } from './Detection'

// Core Vision Kit owns process-wide state. Never initialize it while a previous book is releasing.
let pending: Promise<void> = Promise.resolve()

export class ImageReader {
  private kit?: CoreOCR
  private local?: LocalOCR
  private usedLocal: boolean = false
  private idle: number = -1

  interrupt(): void { this.local?.interrupt() }
  release(): void {
    clearTimeout(this.idle)
    this.local?.clear()
  }

  private async prepare(embedded: boolean): Promise<void> {
    this.usedLocal = false
    if (embedded || !canIUse('SystemCapability.AI.OCR.TextRecognition')) return
    try {
      const module = await import('./CoreOCR')
      const kit = new module.CoreOCR()
      if (await kit.start()) this.kit = kit
    } catch (_) {
      this.kit = undefined
    }
  }

  private async close(): Promise<void> {
    const right = this.kit
    this.kit = undefined
    if (right) {
      try { await right.close() } catch (_) {}
    }
  }

  private async analyze(manager: resourceManager.ResourceManager, source: image.ImageSource, tile: Slice,
    width: number, height: number, lines: Line[], active: () => boolean): Promise<void> {
    const crop = tile.crop
    const options: image.DecodingOptions = {
      desiredSize: {width: tile.w, height: tile.h},
      desiredRegion: {x: crop.x, y: crop.y, size: {width: crop.w, height: crop.h}},
      cropAndScaleStrategy: image.CropAndScaleStrategy.CROP_FIRST,
      desiredPixelFormat: image.PixelMapFormat.RGBA_8888,
      desiredDynamicRange: image.DecodingDynamicRange.SDR
    }
    const pixels = await source.createPixelMap(options)
    try {
      const info = await pixels.getImageInfo()
      tile.w = info.size.width
      tile.h = info.size.height
      if (tile.w * tile.h > 3100000 || tile.w <= 100 || tile.h <= 100 ||
        info.pixelFormat !== image.PixelMapFormat.RGBA_8888) throw new Error('imageSize')
      if (!active()) throw new Error('cancelled')
      let observations: Observation[] = []
      if (this.kit) {
        try {
          observations = await this.kit.read(pixels)
        } catch (_) {
          await this.close()
        }
      }
      if (!active()) throw new Error('cancelled')
      let data = new Uint8Array(0)
      try {
        const buffer = new ArrayBuffer(tile.w * tile.h * 4)
        await pixels.readPixelsToBuffer(buffer)
        data = new Uint8Array(buffer)
      } catch (_) {
        if (!observations.length) throw new Error('pixels')
      }
      if (!observations.length) {
        if (!active()) throw new Error('cancelled')
        if (!this.local) {
          const module = await import('./LocalOCR')
          this.local = new module.LocalOCR()
        }
        this.usedLocal = true
        observations = await this.local.read(manager, data, tile.w, tile.h, active)
      }
      if (!active()) throw new Error('cancelled')
      for (const observation of observations) {
        const line = placeLine(observation.value, observation.rect, tile, width, height, data)
        if (line) lines.push(line)
        if (lines.length >= 240) return
      }
    } finally {
      await pixels.release().catch(() => {})
    }
  }

  private async detect(uri: string, manager: resourceManager.ResourceManager, active: () => boolean,
    embedded: boolean): Promise<Scan> {
    clearTimeout(this.idle)
    const file = await fs.open(uri, fs.OpenMode.READ_ONLY)
    try {
      const source = image.createImageSource(file.fd)
      try {
        const info = await source.getImageInfo(0)
        const w = info.size.width
        const h = info.size.height
        const slices = planSlices(w,h)
        if (!slices.length) throw new Error('imageSize')
        if (!active()) throw new Error('cancelled')
        const lines: Line[] = []
        await this.prepare(embedded)
        try {
          for (const tile of slices) {
            if (!active()) throw new Error('cancelled')
            await this.analyze(manager, source, tile, w, h, lines, active)
            if (lines.length >= 240) break
          }
        } finally {
          await this.close()
        }
        const scan = new Scan(w, h, groupLines(lines,w,h), lines.length >= 240)
        scan.embedded = this.usedLocal
        return scan
      } finally {
        await source.release().catch(() => {})
      }
    } finally {
      await fs.close(file).catch(() => {})
      if (this.local) this.idle = setTimeout(() => this.release(), 20000)
    }
  }

  async recognize(uri: string, manager: resourceManager.ResourceManager, active: () => boolean,
    embedded: boolean): Promise<Scan> {
    const job = pending.then(() => {
      if (!active()) throw new Error('cancelled')
      return this.detect(uri, manager, active, embedded)
    })
    pending = job.then(() => {}).catch(() => {})
    return await job
  }
}
