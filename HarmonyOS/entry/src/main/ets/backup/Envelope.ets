import { util } from '@kit.ArkTS'
import { cryptoFramework } from '@kit.CryptoArchitectureKit'

// Storage/FolderBackup.swift 与 Storage/DiskShelf.swift 共用的 CryptoKit combined 格式。
// 恢复码仅存在于本次操作内。算法、随机数、认证均使用系统 CryptoArchitectureKit。
const MAGIC: Uint8Array = new Uint8Array([78,72,83,70,49])
export const INDEX_LIMIT: number = 32 * 1024 * 1024

function random(count:number): Uint8Array {
  return cryptoFramework.createRandom().generateRandomSync(count).data
}

export function recoveryCode(): string {
  const raw = random(32)
  try {
    return new util.Base64Helper().encodeToStringSync(raw)
  } finally {
    raw.fill(0)
  }
}

function keyBytes(code:string):Uint8Array {
  const normalized = code.trim()
  if (!/^[A-Za-z0-9+/]{43}=$/.test(normalized)) throw new Error('请输入 44 位原始恢复码，包括末尾的等号')
  const b64 = new util.Base64Helper()
  const bytes = b64.decodeSync(normalized)
  if (bytes.length !== 32 || b64.encodeToStringSync(bytes) !== normalized) {
    bytes.fill(0)
    throw new Error('恢复码格式错误')
  }
  return bytes
}

function join(pieces:Uint8Array[]):Uint8Array {
  let total = 0
  for (const part of pieces) total += part.length
  const out = new Uint8Array(total)
  let at = 0
  for (const part of pieces) {
    out.set(part, at)
    at += part.length
  }
  return out
}

export function sha256(bytes:Uint8Array):Uint8Array {
  const md = cryptoFramework.createMd('SHA256')
  md.updateSync({ data:bytes })
  return md.digestSync().data
}

function cipherData(raw:Uint8Array, iv:Uint8Array, data:Uint8Array, tag?:Uint8Array):Uint8Array {
  const key = cryptoFramework.createSymKeyGenerator('AES256').convertKeySync({data:raw})
  let part:Uint8Array | undefined
  let last:Uint8Array | undefined
  try {
    const params:cryptoFramework.GcmParamsSpec = {
      algName:'GcmParamsSpec', iv:{data:iv}, aad:{data:new Uint8Array(0)},
      authTag:{data:tag ?? new Uint8Array(16)}
    }
    const cipher = cryptoFramework.createCipher('AES256|GCM')
    const mode = tag ? cryptoFramework.CryptoMode.DECRYPT_MODE : cryptoFramework.CryptoMode.ENCRYPT_MODE
    cipher.initSync(mode,key,params)
    part = cipher.updateSync({data:data})?.data
    // 未通过 doFinal 认证的数据禁止解码、写入或显示。
    last = cipher.doFinalSync(null)?.data
    const result = join([part ?? new Uint8Array(0),last ?? new Uint8Array(0)])
    if (result.length !== data.length + (tag ? 0 : 16)) {
      result.fill(0)
      throw new Error('无效的备份长度')
    }
    return result
  } finally {
    key.clearMem()
    part?.fill(0)
    last?.fill(0)
  }
}

export function seal(json:string,code:string):Uint8Array {
  const raw = keyBytes(code)
  const clear = new util.TextEncoder().encodeInto(json)
  try {
    if (!clear.length || clear.length > INDEX_LIMIT - 65) throw new Error('备份索引超过 32 MiB')
    const iv = random(12)
    return join([MAGIC,sha256(raw),iv,cipherData(raw,iv,clear)])
  } finally {
    raw.fill(0)
    clear.fill(0)
  }
}

export function unlock(bytes:Uint8Array,code:string):string {
  if (bytes.length <= 28 || bytes.length > INDEX_LIMIT) throw new Error('索引长度不符，最大支持 32 MiB')
  const raw = keyBytes(code)
  let plain:Uint8Array | undefined
  try {
    const start = MAGIC.every((n:number,i:number) => bytes[i] === n) ? 37 : 0
    if (bytes.length <= start + 28) throw new Error('备份内容不完整')
    if (start > 0 && !sha256(raw).every((n:number,i:number) => n === bytes[5+i])) throw new Error('恢复码不匹配')
    plain = cipherData(raw,bytes.slice(start,start+12),bytes.slice(start+12,-16),bytes.slice(-16))
    return util.TextDecoder.create('utf-8',{fatal:true}).decodeToString(plain)
  } catch (_) {
    throw new Error('恢复码不匹配，或索引已损坏')
  } finally {
    raw.fill(0)
    plain?.fill(0)
  }
}
