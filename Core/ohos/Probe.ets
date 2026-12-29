import { fileIo as fs } from '@kit.CoreFileKit'
import { image } from '@kit.ImageKit'
import { util } from '@kit.ArkTS'
import { readPage, listing, exchange } from 'libnhcbz_ohos.so'

@Entry
@Component
struct Probe {
  @State picture: image.PixelMap | undefined = undefined
  @State caption: string = ''
  @State busy: boolean = false
  private index: number = 0
  private path: string = ''

  aboutToAppear(): void {
    try {
      const encode = new util.TextEncoder()
      const body = encode.encodeInto('[{"id":42},{"id":42},{"id":3,"blacklisted":true}]')
      const shelf = '{"version":1,"profile":"test","records":[]}'
      const doc = encode.encodeInto(shelf)
      if (listing(body.buffer, true) !== '{"result":[{"id":42}]}' ||
        exchange(doc.buffer, doc.buffer, true) !== shelf) throw new Error('Catalog or shelf mismatch')
      const context = this.getUIContext().getHostContext()!
      this.path = context.cacheDir + '/pages.cbz'
      const sample = context.resourceManager.getRawFileContentSync('catalog.cbz')
      const file = fs.openSync(this.path, fs.OpenMode.CREATE | fs.OpenMode.TRUNC | fs.OpenMode.WRITE_ONLY)
      try {
        fs.writeSync(file.fd, sample.buffer)
      } finally {
        fs.closeSync(file)
      }
      this.showPage(0)
    } catch (e) {
      this.caption = String(e)
    }
  }

  async showPage(index: number): Promise<void> {
    this.busy = true
    try {
      const page = readPage(this.path, index)
      const names: string[] = ['漫画/1.png', '漫画/2.png', '漫画/10.png']
      if (page.count !== 3 || page.name !== names[index]) throw new Error('Unexpected CBZ index')
      const source = image.createImageSource(page.bytes)
      try {
        this.picture = await source.createPixelMap()
        this.index = index
        this.caption = page.title + ' · ' + page.name + '  ' + (index + 1) + '/' + page.count
      } finally {
        await source.release()
      }
    } catch (e) {
      this.caption = String(e)
    } finally {
      this.busy = false
    }
  }

  build() {
    Column({ space: 12 }) {
      Text(this.caption)
      Image(this.picture).width('80%').height('65%').objectFit(ImageFit.Contain)
      Button('下一页').enabled(!this.busy).onClick(() => { this.showPage((this.index + 1) % 3) })
    }.width('100%').height('100%').justifyContent(FlexAlign.Center)
  }
}
