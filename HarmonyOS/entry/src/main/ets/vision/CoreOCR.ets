import { textRecognition } from '@kit.CoreVisionKit'
import { image } from '@kit.ImageKit'
import { Box } from './Lettering'
import { Observation } from './Detection'

function rectangle(line: textRecognition.TextLine): Box {
  let points = line.cornerPoints ?? []
  if (points.length < 2 && line.words) {
    points = []
    for (const word of line.words) points = points.concat(word.cornerPoints ?? [])
  }
  let x = Infinity
  let y = Infinity
  let right = -Infinity
  let bottom = -Infinity
  for (const point of points) {
    x = Math.min(x, point.x)
    y = Math.min(y, point.y)
    right = Math.max(right, point.x)
    bottom = Math.max(bottom, point.y)
  }
  return new Box(x, y, right - x, bottom - y)
}

export class CoreOCR {
  async start(): Promise<boolean> { return await textRecognition.init() }
  async close(): Promise<void> { await textRecognition.release() }

  async read(pixels: image.PixelMap): Promise<Observation[]> {
    const result = await textRecognition.recognizeText({pixelMap: pixels}, {isDirectionDetectionSupported:true})
    const lines: Observation[] = []
    for (const block of result.blocks ?? []) {
      for (const item of block.lines ?? []) {
        if (!item.value || !item.value.trim()) continue
        const rect = rectangle(item)
        if (rect.valid()) lines.push(new Observation(item.value,rect))
        if (lines.length >= 240) return lines
      }
    }
    return lines
  }
}
