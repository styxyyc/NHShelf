import { clamp } from '../core/Models'

// OCR is measured in the source image. Only layout converts it to the view's vp.
export class Box {
  x: number
  y: number
  w: number
  h: number
  constructor(x: number, y: number, w: number, h: number) {
    this.x = x
    this.y = y
    this.w = w
    this.h = h
  }
  right(): number { return this.x + this.w }
  bottom(): number { return this.y + this.h }
  valid(): boolean {
    return this.w > 0 && this.h > 0 && Number.isFinite(this.x + this.y + this.w + this.h)
  }
  clip(other: Box): Box {
    const x = Math.max(this.x, other.x)
    const y = Math.max(this.y, other.y)
    return new Box(x, y, Math.min(this.right(), other.right()) - x, Math.min(this.bottom(), other.bottom()) - y)
  }
  union(other: Box): Box {
    const x = Math.min(this.x, other.x)
    const y = Math.min(this.y, other.y)
    return new Box(x, y, Math.max(this.right(), other.right()) - x, Math.max(this.bottom(), other.bottom()) - y)
  }
  map(view: Box): Box {
    return new Box(view.x + this.x * view.w, view.y + this.y * view.h, this.w * view.w, this.h * view.h)
  }
}

export class Line {
  text: string
  box: Box
  vertical: boolean
  dark: boolean
  constructor(text: string, box: Box, vertical: boolean = false, dark: boolean = false) {
    this.text = text
    this.box = box
    this.vertical = vertical
    this.dark = dark
  }
}

export class Scan {
  width: number
  height: number
  blocks: Line[]
  limited: boolean
  embedded: boolean = false
  constructor(w: number, h: number, blocks: Line[], limited: boolean = false) {
    this.width = w
    this.height = h
    this.blocks = blocks
    this.limited = limited
  }
}

class Bubble {
  full: Line
  last: Box
  count: number = 1
  constructor(line: Line) {
    this.full = line
    this.last = line.box
  }
  gap(line: Line): number {
    const v = line.vertical
    if (this.full.vertical !== v || this.count >= 8 || line.text.length + this.full.text.length >= 800) return Infinity
    const a = this.last
    const b = line.box
    const t = v ? b.w : b.h
    const prior = v ? a.w : a.h
    if (Math.min(t, prior) < Math.max(t, prior) * 0.54) return Infinity
    const gap = v ? a.x - b.right() : b.y - a.bottom()
    if (gap <= -0.24 * t || gap >= 0.8 * t) return Infinity
    const overlap = v ? Math.min(a.bottom(), b.bottom()) - Math.max(a.y, b.y) :
      Math.min(a.right(), b.right()) - Math.max(a.x, b.x)
    const span = v ? Math.min(a.h, b.h) : Math.min(a.w, b.w)
    return overlap >= 0.53 * span ? gap : Infinity
  }
  add(line: Line): void {
    const join = line.vertical || (line.text.charCodeAt(0) > 127 && this.full.text.charCodeAt(this.full.text.length - 1) > 127)
    this.full.text += (join ? '' : ' ') + line.text
    this.full.box = this.full.box.union(line.box)
    this.last = line.box
    this.count++
  }
}

export function groupLines(input: Line[], w: number, h: number): Line[] {
  if (!(w > 0 && h > 0)) return []
  const page = new Box(0, 0, 1, 1)
  const lines: Line[] = []
  for (const item of input.slice(0, 240)) {
    const box = item.box.clip(page)
    const text = item.text.trim()
    if (box.valid() && text.length > 0 && text.length <= 800) lines.push(new Line(text, box, item.vertical, item.dark))
  }
  lines.sort((a: Line, b: Line) => {
    if (a.vertical !== b.vertical) return a.vertical ? 1 : -1
    return a.vertical ? b.box.right() - a.box.right() : a.box.y - b.box.y
  })
  const groups: Bubble[] = []
  for (const line of lines) {
    let best = -1
    let minimum = Infinity
    for (let i = 0; i < groups.length; i++) {
      const gap = groups[i].gap(line)
      if (gap >= minimum) continue
      const union = groups[i].full.box.union(line.box)
      if (union.w * union.h >= 0.15 || groups.some((g: Bubble, k: number) => k !== i && union.clip(g.full.box).valid())) continue
      best = i
      minimum = gap
    }
    if (best < 0) groups.push(new Bubble(line))
    else groups[best].add(line)
  }
  return groups.map((g: Bubble) => g.full).filter((x: Line) => /\p{L}/u.test(x.text))
    .sort((a: Line, b: Line) => {
      if (a.box.y !== b.box.y) return a.box.y - b.box.y
      if (a.vertical !== b.vertical) return a.vertical ? 1 : -1
      return a.vertical ? b.box.right() - a.box.right() : a.box.x - b.box.x
    })
}

export function contain(width: number, height: number, viewW: number, viewH: number): Box {
  if (Math.min(width, height, viewW, viewH) <= 0) return new Box(0, 0, 0, 0)
  const ratio = Math.min(viewW / width, viewH / height)
  return new Box((viewW - width * ratio) / 2, (viewH - height * ratio) / 2, width * ratio, height * ratio)
}

export class Caption {
  index: number
  value: string
  rect: Box
  dark: boolean
  radius: number
  constructor(index: number, value: string, box: Box, dark: boolean, radius: number) {
    this.index = index
    this.value = value
    this.rect = box
    this.dark = dark
    this.radius = radius
  }
}

// Preserve a narrow East Asian column. A long Latin translation may wrap normally
// inside the measured text region, without obscuring the drawing on either side.
export function captionText(value: string, vertical: boolean, frame: Box): string {
  if (!vertical) {
    // Prefer a pause near the middle to a break inside a word. Preserve the original
    // reply for comparison and copy. One-line bands should stay one line.
    if (value.length < 8 || value.length > 32 || value.includes('\n') || frame.h < 17 ||
      frame.w > frame.h * 0.34 * value.length || !/[\u3400-\u9fff]/.test(value)) return value
    let split = -1
    const mid = value.length / 2
    for (let i = Math.ceil(value.length * 0.36); i <= Math.floor(value.length * 0.64); i++) {
      if ('，、。！？；：'.includes(value[i-1]) && !'，、。！？；：”」』）…'.includes(value[i]) &&
        (split < 0 || Math.abs(mid-i) < Math.abs(mid-split))) split = i
    }
    return split < 0 ? value : value.slice(0,split) + '\n' + value.slice(split)
  }
  if (frame.h < frame.w * 1.55 || !/^[\u3000-\u30ff\u3400-\u9fff\uac00-\ud7af\uff01-\uff60\s]+$/.test(value)) return value
  const run = value.replace(/\s/g,'')
  if (!run || run.length > 18 || frame.h / run.length < 4) return value
  return run.split('').join('\n')
}

export function lettering(scan: Scan, replies: Map<number, string>, width: number, height: number): Caption[] {
  const image = contain(scan.width, scan.height, width, height)
  if (!image.valid()) return []
  // Reserve every original, including untranslated text. A longer reply must not cover a neighbour.
  const occupied = scan.blocks.map((b: Line) => b.box.map(image).clip(image))
  const labels: Caption[] = []
  for (let i = 0; i < scan.blocks.length; i++) {
    const block = scan.blocks[i]
    const text = replies.get(i)?.trim()
    const box = occupied[i]
    if (!text || text === block.text || !box.valid()) continue
    const m = clamp(Math.min(box.w, box.h) * 0.12, 1.5, 4)
    const dx = m
    const dy = m
    let frame = box
    for (const f of [1, 0.5, 0.2]) {
      const test = new Box(box.x - dx * f, box.y - dy * f, box.w + 2 * dx * f, box.h + 2 * dy * f).clip(image)
      if (!occupied.some((b: Box, k: number) => k !== i && b.clip(test).valid())) {
        frame = test
        break
      }
    }
    // Tiny OCR specks and face-sized erroneous masks are safer in the comparison sheet.
    if (frame.w < 5 || frame.h < 5 || box.w * box.h > image.w * image.h * 0.32 ||
      text.length * 5 > frame.w * frame.h) continue
    occupied[i] = frame
    labels.push(new Caption(i, captionText(text,block.vertical,frame), frame, block.dark, Math.min(m, frame.h * 0.14)))
  }
  return labels
}
