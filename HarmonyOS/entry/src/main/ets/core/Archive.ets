import { MAX_BOOK, MAX_PAGE, MAX_COUNT, Book, Tag, idHash, normalize, TAG_TYPES } from './Models'
import { inflate, crc32 } from './Inflate'

const META_LIMIT: number = 256 * 1024
const DIR_LIMIT: number = 32 * 1024 * 1024
const IMAGE_EXT: string[] = ['png', 'jpg', 'jpeg', 'gif', 'webp', 'avif', 'heic', 'heif', 'tif', 'tiff', 'bmp']

export interface ByteSource {
  length: number
  read(at: number, size: number): Uint8Array
}

export class ZipEntry {
  name: string = ''
  nameBytes: Uint8Array = new Uint8Array(0)
  local: number = 0
  method: number = 0
  flags: number = 0
  crc: number = 0
  compressed: number = 0
  size: number = 0
  start: number = 0
}

function checked(value: boolean, msg: string = '文件目录损坏或内容不完整'): void {
  if (!value) throw new Error(msg)
}

function readAt(source: ByteSource, pos: number, length: number): Uint8Array {
  checked(pos >= 0 && length >= 0 && pos + length <= source.length)
  const buf = source.read(pos, length)
  checked(buf.length === length)
  return buf
}

function short(buf: Uint8Array, i: number): number {
  return buf[i] | (buf[i + 1] << 8)
}
function long(buf: Uint8Array, i: number): number {
  return (short(buf, i) | (short(buf, i + 2) << 16)) >>> 0
}

export function imageName(name: string): boolean {
  const dot = name.lastIndexOf('.')
  return dot > 0 && IMAGE_EXT.includes(name.substring(dot + 1).toLowerCase())
}

export function safeMember(name: string): boolean {
  return name.length > 0 && name.length <= 4096 && !name.startsWith('/') &&
    !/[\\:\u0000-\u001F]/.test(name) && !name.split('/').includes('..')
}

export function visibleMember(name: string): boolean {
  return !name.split('/').some((segment: string) => segment.startsWith('.') || segment === '__MACOSX')
}

function digit(c: number): boolean {
  return c >= 48 && c <= 57
}

// 避免把长编号转为浮点数。数值相等时短写法优先，结果跨启动稳定。
export function natural(first: string, second: string): number {
  const a = first.toLowerCase()
  const b = second.toLowerCase()
  let i = 0
  let j = 0
  while (i < a.length && j < b.length) {
    if (digit(a.charCodeAt(i)) && digit(b.charCodeAt(j))) {
      const left = i
      const right = j
      while (digit(a.charCodeAt(i))) i++
      while (digit(b.charCodeAt(j))) j++
      const x = a.substring(left, i).replace(/^0+/, '')
      const y = b.substring(right, j).replace(/^0+/, '')
      if (x.length !== y.length) return x.length - y.length
      if (x !== y) return x < y ? -1 : 1
      if (i - left !== j - right) return (i - left) - (j - right)
    } else {
      const cmp = a.charCodeAt(i++) - b.charCodeAt(j++)
      if (cmp !== 0) return cmp
    }
  }
  return a.length - b.length || (first === second ? 0 : first < second ? -1 : 1)
}

export function utf8(bytes: Uint8Array): string {
  let text = ''
  for (let i = 0; i < bytes.length;) {
    const first = bytes[i++]
    if (first < 128) {
      text += String.fromCharCode(first)
      continue
    }
    const more = first >= 240 ? 3 : first >= 224 ? 2 : 1
    if (first < 194 || first > 244 || i + more > bytes.length) {
      text += '\uFFFD'
      continue
    }
    let point = first & (127 >>> (more + 1))
    let ok = true
    for (let k = 0; k < more; k++) {
      if ((bytes[i] & 192) !== 128) {
        ok = false
        break
      }
      point = (point << 6) | (bytes[i++] & 63)
    }
    if (!ok || point > 1114111 || (point >= 55296 && point <= 57343) ||
      (more === 2 && point < 2048) || (more === 3 && point < 65536)) text += '\uFFFD'
    else text += String.fromCodePoint(point)
  }
  return text
}

export class ComicZip {
  pages: ZipEntry[] = []
  info?: ZipEntry
  directory: number = 0
  expanded: number = 0

  constructor(source: ByteSource) {
    checked(source.length >= 22)
    checked(source.length <= MAX_BOOK, '压缩包超过 2 GiB')
    const tail = Math.max(0, source.length - 65557)
    const data = readAt(source, tail, source.length - tail)
    let footer = data.length - 22
    while (footer >= 0 && (long(data, footer) !== 0x06054b50 ||
      footer + 22 + short(data, footer + 20) !== data.length)) footer--
    checked(footer >= 0, '未找到 ZIP 目录，请选择完整的 CBZ 或 ZIP')
    const count = short(data, footer + 10)
    checked(count < 65535 && short(data, footer + 4) === 0 && short(data, footer + 6) === 0 &&
      short(data, footer + 8) === count, '暂不支持多卷压缩或 ZIP64')
    this.directory = long(data, footer + 16)
    const length = long(data, footer + 12)
    checked(this.directory + length === tail + footer && length <= DIR_LIMIT)
    const dir = readAt(source, this.directory, length)
    let cursor = 0
    for (let n = 0; n < count; n++) {
      const i = cursor
      checked(i + 46 <= length && long(dir, i) === 0x02014b50)
      const nameLength = short(dir, i + 28)
      cursor = i + 46 + nameLength + short(dir, i + 30) + short(dir, i + 32)
      checked(nameLength > 0 && nameLength <= 4096 && cursor <= length && short(dir, i + 34) === 0)
      const nameBytes = dir.slice(i + 46, i + 46 + nameLength)
      const name = utf8(nameBytes)
      checked(safeMember(name) && (long(dir, i + 38) >>> 28) !== 10, '压缩包含越界路径或符号链接')
      const flags = short(dir, i + 8)
      checked((flags & 0x2041) === 0, '不支持加密压缩包')
      if (!visibleMember(name) || name.endsWith('/')) continue
      const meta = name.substring(name.lastIndexOf('/') + 1).toLowerCase() === 'comicinfo.xml'
      if (!meta && !imageName(name)) continue
      const entry = new ZipEntry()
      entry.name = name
      entry.nameBytes = nameBytes
      entry.flags = flags
      entry.method = short(dir, i + 10)
      entry.crc = long(dir, i + 16)
      entry.compressed = long(dir, i + 20)
      entry.size = long(dir, i + 24)
      entry.local = long(dir, i + 42)
      if (meta && (entry.size > META_LIMIT || entry.compressed > META_LIMIT || entry.size === 0)) continue
      checked(entry.method === 0 || entry.method === 8, '仅支持 Store 和 Deflate 压缩')
      checked(entry.compressed > 0 && entry.size > 0 && entry.compressed <= MAX_PAGE + 65536 && entry.size <= MAX_PAGE,
        '书页为空或单图超过 48 MiB')
      checked(entry.local + 30 + nameLength + entry.compressed <= this.directory)
      if (entry.method === 0) checked(entry.compressed === entry.size)
      if (meta) {
        if (!this.info || !name.includes('/')) this.info = entry
      } else {
        this.expanded += entry.size
        checked(this.expanded <= MAX_BOOK && this.pages.length < MAX_COUNT, '展开后超过 2 GiB 或 20,000 页')
        this.pages.push(entry)
      }
    }
    checked(cursor === length)
    checked(this.pages.length > 0, '压缩包中没有可读图片')
    this.pages.sort((a: ZipEntry, b: ZipEntry) => natural(a.name, b.name) || a.local - b.local)
  }

  locate(source: ByteSource, item: ZipEntry): number {
    const h = readAt(source, item.local, 30 + item.nameBytes.length)
    checked(long(h, 0) === 0x04034b50 && short(h, 6) === item.flags && short(h, 8) === item.method &&
      short(h, 26) === item.nameBytes.length)
    for (let i = 0; i < item.nameBytes.length; i++) checked(h[i + 30] === item.nameBytes[i])
    if ((item.flags & 8) === 0) {
      checked(long(h, 14) === item.crc && long(h, 18) === item.compressed && long(h, 22) === item.size)
    }
    const start = item.local + h.length + short(h, 28)
    checked(start + item.compressed <= this.directory)
    item.start = start
    return start
  }

  extract(source: ByteSource, item: ZipEntry,
    unpack?: (source:ArrayBuffer, deflate:boolean, size:number, crc:number) => ArrayBuffer): Uint8Array {
    const bytes = readAt(source, this.locate(source, item), item.compressed)
    if (unpack) return new Uint8Array(unpack(bytes.buffer as ArrayBuffer, item.method === 8, item.size, item.crc))
    const out = item.method === 8 ? inflate(bytes, item.size) : bytes
    checked(out.length === item.size && crc32(out) === item.crc, '书页 CRC 校验失败，源文件可能已经损坏')
    return out
  }

  metadata(source: ByteSource, book: Book, parse?: (xml:ArrayBuffer) => string): void {
    if (this.info === undefined) return
    try {
      const bytes = this.extract(source, this.info)
      if (!parse) return applyMetadata(utf8(bytes), book)
      const data = JSON.parse(parse(bytes.buffer as ArrayBuffer)) as Record<string,string>
      const fields: Record<string,string> = {}
      for (const key of Object.keys(data)) fields[key.toLowerCase()] = data[key]
      applyFields(fields, book)
    } catch (_) {
      // ComicInfo 是可选信息，损坏时使用文件名。书页本身仍逐一严格验证。
    }
  }
}

function entity(s: string): string {
  if (s === '&amp;') return '&'
  if (s === '&lt;') return '<'
  if (s === '&gt;') return '>'
  if (s === '&quot;') return '"'
  if (s === '&apos;') return "'"
  const n = s.startsWith('&#x') ? parseInt(s.slice(3, -1), 16) : parseInt(s.slice(2, -1), 10)
  return n > 0 && n <= 0x10ffff && (n < 0xd800 || n > 0xdfff) ? String.fromCodePoint(n) : ''
}

// 纯文本有限子集。无 DTD、外部实体、样式表、文件访问或 URL 加载。
export function applyMetadata(input: string, book: Book): void {
  if (input.length > META_LIMIT || /<!\s*(?:DOCTYPE|ENTITY)|[\u0000\uFFFD]/i.test(input)) return
  const xml = input.replace(/<!--[\s\S]*?-->/g, '').trim().replace(/^<\?xml[^?]*\?>\s*/i, '')
  if (!/^<ComicInfo(?:\s[^>]*)?>[\s\S]*<\/ComicInfo>$/i.test(xml)) return
  const fields: Record<string, string> = {}
  const stack: string[] = []
  let body = ''
  let i = 0
  let closed = false
  while (i < xml.length) {
    if (closed) return
    const j = xml.indexOf('<', i)
    if (j < 0) return
    if (stack.length === 2 && body.length < 4096) {
      body += xml.substring(i, j).slice(0, 4096).replace(/&(?:amp|quot|apos|gt|lt|#[0-9]{1,7}|#x[0-9a-fA-F]{1,6});/g, entity)
    }
    if (xml.startsWith('<![CDATA[', j)) {
      const end = xml.indexOf(']]>', j + 9)
      if (end < 0) return
      if (stack.length === 2 && body.length < 4096) body += xml.substring(j + 9, end).slice(0, 4096)
      i = end + 3
      continue
    }
    const end = xml.indexOf('>', j + 1)
    if (end < 0 || end - j > 4096) return
    const node = xml.substring(j + 1, end).trim()
    const closing = node.startsWith('/')
    const key = node.substring(closing ? 1 : 0).split(/[\s/]/)[0].toLowerCase()
    if (!/^[a-z][a-z0-9_.:-]*$/.test(key)) return
    if (closing) {
      if (stack.pop() !== key) return
      if (stack.length === 1 && body.trim() && key !== 'constructor') fields[key] = body.trim().slice(0, 4096)
      if (!stack.length) closed = true
    } else if (!node.endsWith('/')) {
      stack.push(key)
      if (stack.length > 12) return
      if (stack.length === 2) body = ''
    }
    i = end + 1
  }
  if (!closed || stack.length > 0) return
  applyFields(fields, book)
}

function applyFields(fields: Record<string,string>, book: Book): void {
  if (fields['title']) book.title = fields['title'].slice(0, 512)
  const url = /^https:\/\/(?:www\.)?nhentai\.net\/g\/([1-9]\d{0,9})\/?$/i.exec(fields['web'] ?? '')
  if (url) book.sourceId = Number(url[1])
  const names: string[] = ['writer','penciller','group','publisher','series','genre','characters','languageiso','tags']
  const kinds: string[] = ['artist','artist','group','publisher','series','category','character','language','tag']
  const seen = new Set<number>()
  const tags: Tag[] = []
  for (let n = 0; n < names.length; n++) {
    const value = fields[names[n]]
    if (!value) continue
    const parts = [3, 4].includes(n) ? [value] : value.split(/[,;，；]/).slice(0, 64)
    for (const part of parts) {
      let type = kinds[n]
      let item = part.trim().slice(0, 160)
      const prefix = /^([A-Za-z]+)\s*[:：]\s*/.exec(item)
      if (type === 'tag' && prefix && TAG_TYPES.includes(prefix[1].toLowerCase())) {
        type = prefix[1].toLowerCase()
        item = item.substring(prefix[0].length).trim()
      }
      if (!item || tags.length === 160) continue
      const id = -1 - idHash(type + '/' + normalize(item))
      if (seen.has(id)) continue
      seen.add(id)
      tags.push(new Tag(id, type, item))
    }
  }
  book.tags = tags
  book.tagIds = tags.map((t: Tag) => t.id)
}
