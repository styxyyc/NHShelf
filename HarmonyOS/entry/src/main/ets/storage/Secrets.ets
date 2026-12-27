import { asset } from '@kit.AssetStoreKit'
import { util } from '@kit.ArkTS'
import { BusinessError } from '@kit.BasicServicesKit'
import { validOwner } from '../core/Snapshot'
import { utf8 } from '../core/Archive'
import { keyValue, problem } from '../net/Policy'

function alias(owner: string): asset.AssetMap {
  if (!validOwner(owner) || owner === 'guest') throw problem(401)
  const query: asset.AssetMap = new Map<asset.Tag,asset.Value>()
  query.set(asset.Tag.ALIAS,new util.TextEncoder().encodeInto('nhshelf-api-' + owner))
  return query
}

export async function keepKey(owner: string, value: string): Promise<void> {
  const item = alias(owner)
  const bytes = new util.TextEncoder().encodeInto(keyValue(value))
  item.set(asset.Tag.SECRET,bytes)
  item.set(asset.Tag.ACCESSIBILITY,asset.Accessibility.DEVICE_UNLOCKED)
  item.set(asset.Tag.SYNC_TYPE,asset.SyncType.NEVER)
  item.set(asset.Tag.IS_PERSISTENT,false)
  item.set(asset.Tag.CONFLICT_RESOLUTION,asset.ConflictResolution.OVERWRITE)
  try {
    await asset.add(item)
  } catch (_) {
    throw new Error('系统安全存储写入失败，请解锁后重试')
  } finally {
    bytes.fill(0)
    item.clear()
  }
}

export async function loadKey(owner: string): Promise<string> {
  const query = alias(owner)
  query.set(asset.Tag.RETURN_TYPE,asset.ReturnType.ALL)
  query.set(asset.Tag.RETURN_LIMIT,1)
  try {
    const result = await asset.query(query)
    const bytes = result[0]?.get(asset.Tag.SECRET) as Uint8Array
    if (!bytes) throw problem(401)
    try {
      return keyValue(utf8(bytes))
    } finally {
      bytes.fill(0)
    }
  } catch (_) {
    throw problem(401)
  }
}

export async function forgetKey(owner: string): Promise<void> {
  try {
    await asset.remove(alias(owner))
  } catch (error) {
    if ((error as BusinessError).code !== asset.ErrorCode.NOT_FOUND) {
      throw new Error('移除密钥失败，请解锁后再试')
    }
  }
}
