// Only model a full snapshot against an empty shelf. Rust tests cover real merges.
import { strict as assert } from 'node:assert'
export function exchange(local, incoming, delta) {
  const decode = bytes => JSON.parse(new TextDecoder().decode(bytes))
  const base = decode(local), packet = decode(incoming)
  assert.equal(delta, false)
  assert.deepEqual(base, {version:1, profile:packet.profile, records:[]})
  assert.equal(packet.version, 1)
  assert.ok(Array.isArray(packet.records))
  return JSON.stringify(packet)
}
import { inflateRawSync, crc32 } from 'node:zlib'
export function unpack(bytes, compressed, size, crc) {
  const data = compressed ? inflateRawSync(new Uint8Array(bytes), {maxOutputLength:size}) : new Uint8Array(bytes)
  assert.equal(data.length, size)
  assert.equal(crc32(data), crc >>> 0)
  return Uint8Array.from(data).buffer
}
// Use Archive.ets's own optional metadata fallback.
export const metadata = undefined
export function search() { throw Error('Native Core required for search') }
export function discovery() { throw Error('Native Core required for discovery') }
