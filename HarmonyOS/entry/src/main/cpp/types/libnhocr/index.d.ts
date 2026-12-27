export interface WordLine {
  value: string
  x: number
  y: number
  width: number
  height: number
}
export const scan: (pixels: ArrayBuffer, width: number, height: number, detector: ArrayBuffer, detWeights: ArrayBuffer,
  reader: ArrayBuffer, recWeights: ArrayBuffer, korean: ArrayBuffer, koWeights: ArrayBuffer) => Promise<WordLine[]>
export const cancel: () => void
