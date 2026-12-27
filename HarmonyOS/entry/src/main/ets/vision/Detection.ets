import { Box, Line } from './Lettering'
import { clamp } from '../core/Models'

export class Observation {
  value: string
  rect: Box
  constructor(value: string, rect: Box) {
    this.value = value
    this.rect = rect
  }
}

export class Slice {
  crop: Box
  keep: Box
  w: number
  h: number
  constructor(crop: Box, keep: Box) {
    this.crop = crop
    this.keep = keep
    const max = Math.max(crop.w, crop.h)
    const min = Math.min(crop.w, crop.h)
    const ratio = Math.min(2400 / max, Math.sqrt(3000000 / (max * min)), Math.max(1, 128 / min))
    this.w = Math.round(crop.w * ratio)
    this.h = Math.round(crop.h * ratio)
  }
}

// Neighbouring tiles overlap, but only the tile owning the centre of a line may emit it.
export function planSlices(width: number, height: number): Slice[] {
  const long = Math.max(width, height)
  const short = Math.min(width, height)
  if (!Number.isSafeInteger(width) || !Number.isSafeInteger(height) || short < 48 ||
    long > 96000 || long > short * 60 || width * height > 132000000) return []
  const vertical = height >= width
  const count = Math.max(1, Math.ceil(long / Math.max(200, short * 2.6)))
  const overlap = Math.round(short * 0.13)
  const result: Slice[] = []
  for (let i = 0; i < count; i++) {
    const a = Math.floor(long * i / count)
    const b = Math.floor(long * (i + 1) / count)
    const start = Math.max(0, a - overlap)
    const end = Math.min(long, b + overlap)
    const crop = vertical ? new Box(0, start, width, end - start) : new Box(start, 0, end - start, height)
    const keep = vertical ? new Box(0, a, width, b - a) : new Box(a, 0, b - a, height)
    result.push(new Slice(crop, keep))
  }
  return result
}

export function darkBalloon(data: Uint8Array, width: number, height: number, rect: Box): boolean {
  if (!rect.valid() || width * height * 4 > data.length) return false
  let dark = 0
  let count = 0
  // Sample just inside and outside each edge, away from most glyph strokes.
  for (let i = 0; i < 9; i++) {
    const u = (i + 0.5) / 9
    for (const side of [-0.04, 0.07, 0.93, 1.04]) {
      for (const swap of [true, false]) {
        const x = clamp(Math.floor(rect.x + (swap ? side : u) * rect.w), 0, width - 1)
        const y = clamp(Math.floor(rect.y + (swap ? u : side) * rect.h), 0, height - 1)
        const pos = (y * width + x) * 4
        if (data[pos+3] < 96) continue
        if (data[pos] * 0.299 + data[pos+1] * 0.587 + data[pos+2] * 0.114 < 118) dark++
        count++
      }
    }
  }
  return count > 0 && dark > count * 0.54
}

export function placeLine(text: string, bounds: Box, tile: Slice, width: number, height: number,
  data: Uint8Array): Line | undefined {
  const rect = bounds.clip(new Box(0, 0, tile.w, tile.h))
  if (!rect.valid() || rect.w < 2 || rect.h < 2) return undefined
  const x = tile.crop.x + tile.crop.w * rect.x / tile.w
  const y = tile.crop.y + tile.crop.h * rect.y / tile.h
  const w = rect.w * tile.crop.w / tile.w
  const h = rect.h * tile.crop.h / tile.h
  if (x + w / 2 < tile.keep.x || x + w / 2 >= tile.keep.right() ||
    y + h / 2 < tile.keep.y || y + h / 2 >= tile.keep.bottom()) return undefined
  return new Line(text, new Box(x / width, y / height, w / width, h / height),
    h > w * 1.38, darkBalloon(data, tile.w, tile.h, rect))
}
