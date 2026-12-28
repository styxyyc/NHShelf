import { fileIo as fs } from '@kit.CoreFileKit'
import { image } from '@kit.ImageKit'
import { ensureImage } from '../storage/Images'
import { PageTone, measurePage } from '../core/PageTone'

const samples = new Map<string,PageTone>()
export async function samplePage(path:string): Promise<PageTone> {
  if (!path.startsWith('file:')) return new PageTone()
  const file = await fs.open(path,fs.OpenMode.READ_ONLY)
  try {
    const stat = await fs.stat(file.fd)
    const key = path + ':' + stat.mtime + ':' + stat.size
    const hit = samples.get(key)
    if (hit) return hit
    const src = image.createImageSource(file.fd)
    if (!src) return new PageTone()
    try {
      const size = (await src.getImageInfo()).size
      ensureImage(size.width,size.height)
      const scale = Math.min(1,160/Math.max(size.width,size.height))
      const pixels = await src.createPixelMap({desiredPixelFormat:image.PixelMapFormat.RGBA_8888,
        desiredSize:{width:Math.max(1,Math.round(size.width*scale)),height:Math.max(1,Math.round(size.height*scale))}})
      try {
        const info = await pixels.getImageInfo()
        const buffer = new ArrayBuffer(pixels.getPixelBytesNumber())
        await pixels.readPixelsToBuffer(buffer)
        const value = measurePage(new Uint8Array(buffer),info.size.width,info.size.height)
        value.ratio = size.width/size.height
        if (samples.size >= 96) samples.clear()
        samples.set(key,value)
        return value
      } finally { await pixels.release() }
    } finally { await src.release() }
  } finally { fs.closeSync(file) }
}
