import { Page, clamp, boundPage } from './Models'

// 以视口高度的 32% 作为阅读焦点。分页比例累加后按宽度换算，旋转和分屏无须重算整本书。
export class StripGeometry {
  offsets: number[] = [0]
  count: number

  constructor(pages: Page[]) {
    this.count = pages.length
    let total = 0
    for (const page of pages) {
      total += page.width > 0 && page.height > 0 ? clamp(page.height / page.width, 0.08, 50) : 1.42
      this.offsets.push(total)
    }
  }

  height(page: number, width: number): number {
    return (this.offsets[page] - this.offsets[page - 1]) * width
  }

  atOffset(y: number, width: number): number {
    const target = Math.max(0, y) / Math.max(1, width)
    let lo = 0
    let hi = this.count
    while (lo < hi) {
      const mid = (lo + hi) >>> 1
      if (this.offsets[mid] <= target) lo = mid + 1
      else hi = mid
    }
    return boundPage(lo, this.count)
  }

  visible(top: number, width: number, height: number, focus: number): number[] {
    if (this.count < 1) return []
    const first = this.atOffset(top, width)
    const last = this.atOffset(top + height - 0.01, width)
    const priority: number[] = [boundPage(focus, this.count)]
    for (let n = first; n <= last && priority.length < 6; n++) {
      if (n !== focus) priority.push(n)
    }
    return priority
  }

  pageAt(top: number, width: number, height: number): number {
    if (top > 0.5 && top + height >= this.offsets[this.count] * width - 1) return this.count
    if (top <= 0.5) return 1
    return this.atOffset(top + height * 0.32, width)
  }

  fraction(page: number, top: number, width: number, height: number): number {
    if (top <= 0.5) return 0
    if (top + height >= this.offsets[this.count] * width - 1) return 1
    return clamp((top + height * 0.32 - this.offsets[page - 1] * width) /
      Math.max(1, this.height(page, width)), 0, 1)
  }

  fromPage(page: number, fraction: number, width: number, height: number): number {
    const start = this.offsets[page - 1] * width
    const max = Math.max(0, this.offsets[this.count] * width - height)
    if (page === this.count && fraction >= 1) return max
    const delta = fraction === 0 ? 0 : fraction * this.height(page, width) - height * 0.32
    return clamp(start + delta, 0, max)
  }
}

export class Transform {
  scale: number = 1
  x: number = 0
  y: number = 0

  at(ratio: number, dx: number, dy: number, width: number, height: number, content: number): Transform {
    const next = new Transform()
    next.scale = clamp(ratio, 1, 5)
    const edgeX = width * (next.scale - 1) / 2
    const edgeY = Math.max(0, (content * next.scale - height) / 2)
    next.x = edgeX > 0 ? clamp(dx, -edgeX, edgeX) : 0
    next.y = edgeY > 0 ? clamp(dy, -edgeY, edgeY) : 0
    return next
  }

  zoom(target: number, focalX: number, focalY: number, width: number, height: number, content: number): Transform {
    const factor = clamp(target, 1, 5) / this.scale
    const x = (focalX - width / 2) * (1 - factor) + this.x * factor
    const y = (focalY - height / 2) * (1 - factor) + this.y * factor
    return this.at(target, x, y, width, height, content)
  }
}
