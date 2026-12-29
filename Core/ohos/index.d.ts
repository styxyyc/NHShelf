export interface Page {
  count: number
  title: string
  name: string
  bytes: ArrayBuffer
}
export const discovery: (request: ArrayBuffer) => string
export const listing: (response: ArrayBuffer, hot: boolean) => string
export const exchange: (local: ArrayBuffer, incoming: ArrayBuffer, delta: boolean) => string
export const readPage: (path: string, index: number) => Page
export const unpack: (source: ArrayBuffer, deflate: boolean, size: number, crc: number) => ArrayBuffer
export const metadata: (xml: ArrayBuffer) => string
export const search: (fields: string, query: string, language: boolean) => boolean
