export interface Page {
  count: number
  name: string
  bytes: ArrayBuffer
}
export const readPage: (path: string, index: number) => Page
