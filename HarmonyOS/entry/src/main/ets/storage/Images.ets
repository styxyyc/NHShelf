import { image } from '@kit.ImageKit'
import { Page, MAX_PAGE } from '../core/Models'
import { writeFile } from './Files'

export function ensureImage(width: number, height: number): void {
  if (width < 1 || height < 1 || width > 65535 || height > 65535 || width * height > 100000000) {
    throw new Error('书页分辨率超出设备读取限制')
  }
}

export async function inspectImage(buffer: ArrayBuffer, cover: string = ''): Promise<Page> {
  if (buffer.byteLength === 0 || buffer.byteLength > MAX_PAGE) throw new Error('图片文件大小无效')
  const source = image.createImageSource(buffer)
  if (!source) throw new Error('系统无法解析此图片格式')
  try {
    const info = source.getImageInfoSync()
    const w = info.size.width
    const h = info.size.height
    ensureImage(w, h)
    if (cover) {
      const factor = Math.min(1, 640 / w, 960 / h)
      const pixel = source.createPixelMapSync({
        desiredSize: { width: Math.max(1, Math.round(w * factor)), height: Math.max(1, Math.round(h * factor)) }
      })
      if (!pixel) throw new Error('图片解码失败')
      try {
        const packer = image.createImagePacker()
        try {
          const data = await packer.packToData(pixel, { format: 'image/jpeg', quality: 88 })
          writeFile(cover, data)
        } finally {
          await packer.release()
        }
      } finally {
        await pixel.release()
      }
    }
    return new Page('', w, h)
  } finally {
    await source.release()
  }
}
