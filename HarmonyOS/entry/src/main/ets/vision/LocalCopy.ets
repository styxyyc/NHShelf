import { image } from '@kit.ImageKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import { pasteboard } from '@kit.BasicServicesKit'

// Only published after a user gesture, restricted to this device.
async function putLocal(data: pasteboard.PasteData): Promise<void> {
  const options = data.getProperty()
  options.shareOption = pasteboard.ShareOption.LOCALDEVICE
  data.setProperty(options)
  await pasteboard.getSystemPasteboard().setData(data)
}

export async function copyHere(text: string): Promise<void> {
  await putLocal(pasteboard.createData(pasteboard.MIMETYPE_TEXT_PLAIN,text))
}

export async function copyPicture(uri: string, active: () => boolean): Promise<void> {
  const file = await fs.open(uri,fs.OpenMode.READ_ONLY)
  try {
    const src = image.createImageSource(file.fd)
    try {
      const size = (await src.getImageInfo(0)).size
      if (size.width < 1 || size.height < 1 || size.width * size.height > 8000000) throw new Error('large')
      if (!active()) return
      const pixels = await src.createPixelMap({desiredPixelFormat:image.PixelMapFormat.RGBA_8888,
        desiredDynamicRange:image.DecodingDynamicRange.SDR})
      try {
        if (active()) await putLocal(pasteboard.createData(pasteboard.MIMETYPE_PIXELMAP,pixels))
      } finally {
        await pixels.release().catch(() => {})
      }
    } finally {
      await src.release().catch(() => {})
    }
  } finally {
    await fs.close(file).catch(() => {})
  }
}
