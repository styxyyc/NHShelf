import { PageTone } from '../core/PageTone'
import { samplePage } from './PageSample'
import { uiMaterial } from '@kit.ArkUI'
import { Book, Page, isLocal } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'

export const INK: Resource = $r('app.color.ink')
export const MUTED: Resource = $r('app.color.muted')
export const SOFT: Resource = $r('app.color.soft')
export const BASE: Resource = $r('app.color.canvas')
export const CARD: Resource = $r('app.color.surface')
export const LINE: Resource = $r('app.color.line')

let checkedMaterial: boolean = false
let canShow: boolean = false

export function glass(thick: boolean = false, interactive: boolean = false): uiMaterial.Material | undefined {
  try {
    if (!checkedMaterial) {
      canShow = uiMaterial.isImmersiveMaterialSupported() &&
        uiMaterial.getMaterialInfo().state !== uiMaterial.MaterialState.DISABLE
      checkedMaterial = true
    }
    if (canShow) return new uiMaterial.ImmersiveMaterial({
      style: thick ? uiMaterial.ImmersiveStyle.THICK : uiMaterial.ImmersiveStyle.REGULAR,
      applyShadow: !interactive, interactive: interactive
    })
  } catch (_) {}
  return undefined
}

@ComponentV2
export struct IconButton {
  @Require @Param icon: Resource
  @Require @Param label: string
  @Param color: ResourceColor = INK
  @Param bg: ResourceColor = Color.Transparent
  @Param glyphSize: number = 20
  @Param diameter: number = 44
  @Param glassy: boolean = false
  @Event action: () => void = () => {}

  build() {
    Button({ type: ButtonType.Circle }) {
      SymbolGlyph(this.icon).fontSize(this.glyphSize).fontColor([this.color])
    }
    .width(this.diameter).height(this.diameter)
    .backgroundColor(this.bg)
    .border({width:this.glassy ? 0.6 : 0,color:LINE})
    .systemMaterial(this.glassy ? glass(false, true) : undefined)
    .accessibilityText(this.label)
    .onClick(() => this.action())
  }
}

@ComponentV2
export struct Chip {
  @Require @Param text: string
  @Param active: boolean = false
  @Param color: string = '#ED2B50'
  @Param symbol: Resource | undefined = undefined
  @Event action: () => void = () => {}

  build() {
    Button({ type: ButtonType.Capsule }) {
      Row({ space: 5 }) {
        if (this.symbol) {
          SymbolGlyph(this.symbol).fontSize(15).fontColor([this.active ? Color.White : MUTED])
        }
        Text(this.text).fontSize(14).fontWeight(this.active ? FontWeight.Bold : FontWeight.Medium)
          .fontColor(this.active ? Color.White : INK).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
      }.padding({ left: 15, right: 15 })
    }.height(36).backgroundColor(this.active ? this.color : SOFT)
    .accessibilityText(this.text).onClick(() => this.action())
  }
}

@ComponentV2
export struct BarTitle {
  @Require @Param vm: LibraryModel
  @Require @Param title: string
  @Param subtitle: string = ''
  @Param back: boolean = false
  @BuilderParam controls: () => void = this.empty

  @Builder
  empty() {}

  build() {
    if (!this.back && !this.subtitle) {
      Stack() {
        if (!this.vm.topTabs) {
          Text(this.title).fontSize(16).fontWeight(FontWeight.Bold).fontColor(INK)
        }
        Row({space:10}) {
          Blank()
          this.controls()
        }.width('100%')
      }.width('100%').height(this.vm.wide ? 76 : 64)
        .padding({left:this.vm.wide ? 26 : 18,right:this.vm.wide ? 26 : 18})
    } else {
    Row({ space: 6 }) {
      if (this.back) {
        IconButton({ icon: $r('sys.symbol.chevron_left'), label: '返回', bg: SOFT, glassy: true,
          action: () => { this.vm.back() } })
      }
      Column({ space: 2 }) {
        Text(this.title).fontColor(INK).fontSize(this.back ? 19 : 23).fontWeight(FontWeight.Bold)
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        if (this.subtitle) {
          Text(this.subtitle).fontSize(12).fontColor(MUTED).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
      }.alignItems(HorizontalAlign.Start).layoutWeight(1).margin({left: this.back ? 6 : 0})
      this.controls()
    }.width('100%').constraintSize({minHeight: 64})
    .padding({ top: 6, bottom: 8, left: this.vm.wide ? 26 : 18, right: this.vm.wide ? 26 : 16 })
    }
  }
}

@ComponentV2
export struct SectionTitle {
  @Event openTitle: () => void = () => {}
  @Require @Param text: string
  @Param more: string = ''
  @Param tint: ResourceColor = MUTED
  @Event action: () => void = () => {}

  build() {
    Row() {
      Text(this.text).fontSize(20).fontWeight(FontWeight.Bold).fontColor(INK).layoutWeight(1).onClick(() => this.openTitle())
        .maxLines(1).textOverflow({overflow: TextOverflow.Ellipsis})
      if (this.more) {
        Button({type: ButtonType.Capsule}) {
          Row({space: 4}) {
            Text(this.more).fontColor(this.tint).fontSize(13)
            SymbolGlyph($r('sys.symbol.chevron_right')).fontSize(12).fontColor([this.tint])
          }.padding({left: 10, right: 4})
        }.backgroundColor(Color.Transparent).height(38).onClick(() => this.action())
      }
    }.width('100%').height(44)
  }
}

@ComponentV2
export struct Note {
  @Param icon: Resource = $r('sys.symbol.bookshelf')
  @Require @Param text: string
  @Param hint: string = ''
  @Param button: string = ''
  @Param tint: string = '#ED2B50'
  @Event action: () => void = () => {}

  build() {
    Column({ space: 10 }) {
      SymbolGlyph(this.icon).fontSize(36).fontColor([this.tint]).margin({bottom: 4})
      Text(this.text).fontColor(INK).fontSize(18).fontWeight(FontWeight.Bold).textAlign(TextAlign.Center)
      if (this.hint) {
        Text(this.hint).fontColor(MUTED).fontSize(14).lineHeight(21).textAlign(TextAlign.Center)
          .constraintSize({maxWidth: 360})
      }
      if (this.button) {
        Button(this.button).fontSize(15).fontColor(Color.White).backgroundColor(this.tint)
          .height(44).padding({left: 24, right: 24}).margin({top: 6}).onClick(() => this.action())
      }
    }.padding({ top: 40, bottom: 40, left: 22, right: 22 }).width('100%')
  }
}

@ComponentV2
export struct Picture {
  @Param crop: boolean = false
  @Param night: number = 0
  @Local sample: PageTone = new PageTone()
  @Local frameW: number = 0
  @Local frameH: number = 0

  @Monitor('night','crop','url')
  analyze(): void {
    const path = this.url
    if (!this.full || !path || (!this.crop && !this.night)) return
    samplePage(path).then((value:PageTone) => {
      if (path === this.url) this.sample = value
    }).catch(() => {})
  }

  private zoom(): number {
    return this.crop ? this.sample.zoom(this.frameW,this.frameH) : 1
  }

  private tint(): ColorFilter | undefined {
    if (!this.night) return undefined
    if (this.night === 2 || (this.night === 1 && !this.sample.color)) {
      return new ColorFilter([-0.86,0,0,0,235, 0,-0.86,0,0,235, 0,0,-0.86,0,235, 0,0,0,1,0])
    }
    return new ColorFilter([0.88,0,0,0,0, 0,0.79,0,0,0, 0,0,0.65,0,0, 0,0,0,1,0])
  }
  @Require @Param vm: LibraryModel
  @Require @Param book: Book
  @Param page: Page | undefined = undefined
  @Param thumb: boolean = true
  @Param mode: ImageFit = ImageFit.Cover
  @Param dim: boolean = false
  @Param full: boolean = false
  @Event loaded: (width: number, height: number) => void = () => {}
  @Local url: string = ''
  @Local failed: boolean = false
  private serial: number = 0

  aboutToAppear(): void {
    this.obtain()
  }

  aboutToDisappear(): void {
    this.serial++
  }

  @Monitor('book', 'page', 'vm.memoryGeneration')
  reload(): void {
    this.obtain()
  }

  private async obtain(retry: boolean = false): Promise<void> {
    const token = ++this.serial
    const refresh = retry && this.url.length > 0
    if (this.full) this.sample = new PageTone()
    this.url = ''
    this.failed = false
    try {
      let src = ''
      if (this.page) {
        if (retry && !this.vm.media.remote && !isLocal(this.book) && !this.book.downloaded) {
          this.vm.web.connectService()
        }
        src = await this.vm.media.get(this.book, this.page, this.thumb, this.full, refresh)
      } else {
        src = await this.vm.media.cover(this.book,this.vm.record(this.book).coverPage)
      }
      if (this.serial !== token) return
      if (src) this.url = src
      else this.failed = true
    } catch (_) {
      if (this.serial === token) this.failed = true
    }
  }

  build() {
    Stack() {
      if (this.failed) {
        if (this.full) {
          Column({ space: 12 }) {
            SymbolGlyph($r('sys.symbol.exclamationmark_circle')).fontSize(30).fontColor(['#FF8E98'])
            Text('书页加载失败').fontColor('#CBC9CA').fontSize(14)
            Button('重新加载').fontSize(14).backgroundColor(this.vm.primaryFill).onClick(() => { this.obtain(true) })
          }
        } else {
          SymbolGlyph(this.book.cloud ? $r('sys.symbol.cloud') : $r('sys.symbol.book_pages')).fontColor([MUTED]).fontSize(28)
        }
      } else if (this.url) {
        Image(this.url).width('100%').height('100%').objectFit(this.mode).autoResize(true)
          .colorFilter(this.tint())
          .scale({x:this.zoom(),y:this.zoom()})
          .onAreaChange((_,area) => {
            if (this.full) { this.frameW = Number(area.width); this.frameH = Number(area.height) }
          })
          .interpolation(this.full ? ImageInterpolation.High : ImageInterpolation.Medium)
          .onError(() => { this.failed = true })
          .onComplete((event) => {
            if (event && event.loadingStatus === 1) this.loaded(event.width, event.height)
          })
          .draggable(false).accessibilityText(this.book.title)
      } else if (this.full) {
        LoadingProgress().width(32).height(32).color(this.vm.accent)
      }
    }.width('100%').height('100%').backgroundColor(this.full ? Color.Transparent : SOFT)
      .clip(this.full).opacity(this.dim ? 0.62 : 1)
  }
}
