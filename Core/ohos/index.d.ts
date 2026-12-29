export interface Page {
  count: number
  title: string
  name: string
  bytes: ArrayBuffer
}
export const readPage: (path: string, index: number) => Page
