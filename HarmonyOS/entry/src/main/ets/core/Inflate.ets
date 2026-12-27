// 仅处理 ZIP 的 raw DEFLATE 流。输出长度必须等于受限的中央目录声明，不自动扩容。
// 无平台依赖，桌面测试和端侧 TaskPool 执行同一套解码与校验。
const LENGTHS: number[] = [3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258]
const L_BITS: number[] = [0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0]
const DISTANCE: number[] = [1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577]
const D_BITS: number[] = [0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13]
const ORDER: number[] = [16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15]

function invalid(): Error {
  return new Error('压缩数据损坏，请重新获取文件')
}

class BitReader {
  data: Uint8Array
  bit: number = 0

  constructor(data: Uint8Array) {
    this.data = data
  }

  peek(n: number): number {
    const i = this.bit >>> 3
    return ((this.data[i] | (this.data[i + 1] << 8) | (this.data[i + 2] << 16)) >>> (this.bit & 7)) & ((1 << n) - 1)
  }

  take(n: number): number {
    if (this.bit + n > this.data.length * 8) throw invalid()
    const v = this.peek(n)
    this.bit += n
    return v
  }
}

class PrefixCode {
  bits: number = 0
  table: Uint32Array

  constructor(lengths: number[], emptyAllowed: boolean = false) {
    const counts = new Uint16Array(16)
    for (const n of lengths) {
      if (n < 0 || n > 15) throw invalid()
      if (n > 0) counts[n]++
      this.bits = Math.max(this.bits, n)
    }
    if (!this.bits && !emptyAllowed) throw invalid()
    const space = 1 << this.bits
    this.table = new Uint32Array(space)
    const next = new Uint16Array(16)
    let base = 0
    for (let n = 1; n <= this.bits; n++) {
      base = (base + counts[n - 1]) * 2
      if (base + counts[n] > (1 << n)) throw invalid()
      next[n] = base
    }
    if (this.bits > 1 && base + counts[this.bits] !== space) throw invalid()
    for (let i = 0; i < lengths.length; i++) {
      const n = lengths[i]
      if (!n) continue
      let value = next[n]++
      let mirror = 0
      for (let j = 0; j < n; j++) {
        mirror = (mirror << 1) | (value & 1)
        value >>>= 1
      }
      for (let pos = mirror; pos < space; pos += 1 << n) this.table[pos] = (i << 4) | n
    }
  }

  symbol(reader: BitReader): number {
    const item = this.table[reader.peek(this.bits)]
    if (!item) throw invalid()
    reader.bit += item & 15
    if (reader.bit > reader.data.length * 8) throw invalid()
    return item >>> 4
  }
}

function dynamic(reader: BitReader): PrefixCode[] {
  const ln = reader.take(5) + 257
  const dn = reader.take(5) + 1
  const cn = reader.take(4) + 4
  if (ln > 286 || dn > 30) throw invalid()
  const header = new Array<number>(19).fill(0)
  for (let i = 0; i < cn; i++) header[ORDER[i]] = reader.take(3)
  const code = new PrefixCode(header)
  const sizes: number[] = []
  while (sizes.length < ln + dn) {
    const s = code.symbol(reader)
    if (s < 16) {
      sizes.push(s)
    } else {
      if (s === 16 && sizes.length === 0) throw invalid()
      const n = s === 16 ? reader.take(2) + 3 : s === 17 ? reader.take(3) + 3 : reader.take(7) + 11
      const value = s === 16 ? sizes[sizes.length - 1] : 0
      if (sizes.length + n > ln + dn) throw invalid()
      for (let j = 0; j < n; j++) sizes.push(value)
    }
  }
  if (sizes[256] === 0) throw invalid()
  return [new PrefixCode(sizes.slice(0, ln)), new PrefixCode(sizes.slice(ln), true)]
}

function makeFixed(): PrefixCode[] {
  const sizes: number[] = []
  for (let i = 0; i < 288; i++) sizes.push(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8)
  return [new PrefixCode(sizes), new PrefixCode(new Array<number>(32).fill(5))]
}
const FIXED: PrefixCode[] = makeFixed()

export function inflate(data: Uint8Array, size: number): Uint8Array {
  if (size < 0 || size > 50331648 || data.length > 50397184) throw invalid()
  const out = new Uint8Array(size)
  const reader = new BitReader(data)
  let pos = 0
  let last = false
  let blocks = 0
  while (!last) {
    if (++blocks > 65536) throw invalid()
    last = reader.take(1) === 1
    const mode = reader.take(2)
    if (mode === 3) throw invalid()
    if (mode === 0) {
      reader.bit = (reader.bit + 7) & ~7
      const n = reader.take(16)
      if ((reader.take(16) ^ 65535) !== n || pos + n > size || reader.bit + 8 * n > data.length * 8) throw invalid()
      const at = reader.bit >>> 3
      out.set(data.subarray(at, at + n), pos)
      reader.bit += 8 * n
      pos += n
      continue
    }
    const pair = mode === 1 ? FIXED : dynamic(reader)
    while (true) {
      const sym = pair[0].symbol(reader)
      if (sym < 256) {
        if (pos >= size) throw invalid()
        out[pos++] = sym
        continue
      }
      if (sym === 256) break
      if (sym > 285) throw invalid()
      const run = LENGTHS[sym - 257] + reader.take(L_BITS[sym - 257])
      const distCode = pair[1].symbol(reader)
      if (distCode >= 30) throw invalid()
      const distance = DISTANCE[distCode] + reader.take(D_BITS[distCode])
      if (distance > pos || pos + run > size) throw invalid()
      for (let k = 0; k < run; k++) {
        out[pos] = out[pos - distance]
        pos++
      }
    }
  }
  if (pos !== size || Math.ceil(reader.bit / 8) !== data.length) throw invalid()
  return out
}

function crcTable(): Uint32Array {
  const table = new Uint32Array(256)
  for (let i = 0; i < 256; i++) {
    let n = i
    for (let b = 0; b < 8; b++) n = (n & 1) === 1 ? (n >>> 1) ^ 0xedb88320 : n >>> 1
    table[i] = n >>> 0
  }
  return table
}

const CRC: Uint32Array = crcTable()
export function crc32(data: Uint8Array): number {
  let sum = 0xffffffff
  for (let i = 0; i < data.length; i++) sum = (sum >>> 8) ^ CRC[(sum ^ data[i]) & 255]
  return (sum ^ 0xffffffff) >>> 0
}
