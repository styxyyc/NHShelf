import { Book, ReaderOptions, Preset, editRecord } from '../core/Models'
import { TranslationOptions } from '../vision/TranslationOptions'
import { languageName } from '../vision/Language'
import { LibraryModel } from '../state/LibraryModel'
import { Chip, IconButton, SectionTitle, INK, MUTED, SOFT, CARD, BASE } from '../ui/Elements'

export function copyOptions(o: ReaderOptions): ReaderOptions {
  return JSON.parse(JSON.stringify(o)) as ReaderOptions
}

@ComponentV2
export struct ReaderSettings {
  @Require @Param vm: LibraryModel
  @Require @Param options: ReaderOptions
  @Param current: Book | undefined = undefined
  @Param readonlySession: boolean = false
  @Event change: (value: ReaderOptions) => void = () => {}
  @Event done: () => void = () => {}
  @Local name: string = ''
  @Local translation: boolean = false
  @Event modelChanged: () => void = () => {}

  private apply(patch: (o: ReaderOptions) => void): void {
    const o = copyOptions(this.options)
    patch(o)
    this.change(o)
  }

  @Builder
  choice(label: string, labels: string[], active: number, select: (i: number) => void) {
    Column({space: 9}) {
      Text(label).fontSize(15).fontColor(INK).fontWeight(FontWeight.Medium)
      Scroll() {
        Row({space: 7}) {
          ForEach(labels, (item: string, i: number) => {
            Chip({text: item, active: active === i, color:this.vm.accent, action: () => select(i)})
          }, (item: string) => item)
        }
      }.width('100%').align(Alignment.Start).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
    }.alignItems(HorizontalAlign.Start).width('100%').margin({top: 4, bottom: 8})
  }

  @Builder
  toggle(label: string, flag: boolean, select: (enabled: boolean) => void) {
    Row() {
      Text(label).fontSize(15).fontColor(INK).layoutWeight(1)
      Toggle({type:ToggleType.Switch, isOn:flag}).selectedColor(this.vm.accent).onChange(select)
        .accessibilityText(label)
    }.height(45).width('100%')
  }

  private savePreset(): void {
    const name = this.name.trim()
    if (!name) return
    const ps = this.vm.shelf.settings.presets
    const index = ps.findIndex((p: Preset) => p.name === name)
    if (index >= 0) {
      this.vm.toast('已有同名方案，请换一个名称')
      return
    }
    if (ps.length >= 20) {
      this.vm.toast('最多保存 20 个方案')
      return
    }
    const preset = new Preset()
    preset.name = name
    preset.options = copyOptions(this.options)
    ps.push(preset)
    this.vm.persist(false)
    this.name = ''
  }

  @Builder
  presets() {
    SectionTitle({text:'阅读方案'})
    if (this.current) {
      Row({space: 8}) {
        Chip({text:'设为默认', action: () => {
          this.vm.shelf.settings.reader = copyOptions(this.options)
          this.vm.persist(false)
          this.vm.toast('已保存默认阅读设置')
        }})
        Chip({text:'使用默认设置', action: () => {
          this.change(copyOptions(this.vm.shelf.settings.reader))
          if (this.current) editRecord(this.vm.shelf, this.current).preset = undefined
          this.vm.persist(false)
        }})
      }.width('100%')
    }
    ForEach(this.vm.shelf.settings.presets, (p: Preset) => {
      Row() {
        Text(p.name).fontColor(INK).fontSize(15).layoutWeight(1).maxLines(1)
        Button('应用').backgroundColor(SOFT).fontColor(this.vm.accent).fontSize(14)
          .onClick(() => { this.change(copyOptions(p.options)) })
        IconButton({icon: $r('sys.symbol.trash'), label:'删除方案', glyphSize:17,
          action: () => {
            this.vm.shelf.settings.presets = this.vm.shelf.settings.presets.filter((v: Preset) => v.name !== p.name)
            this.vm.persist(false)
          }})
      }.width('100%')
    }, (p: Preset) => p.name)
    Row({space: 8}) {
      TextInput({text:this.name,placeholder:'新方案名称'}).maxLength(24).showCounter(false).layoutWeight(1)
        .onChange((s: string) => { this.name = s })
      Button('保存').enabled(!!this.name.trim()).backgroundColor(this.vm.accent)
        .fontColor(Color.White).onClick(() => this.savePreset())
    }.width('100%')
  }

  build() {
    if (this.translation) {
      TranslationOptions({vm:this.vm,options:this.options,temporary:this.readonlySession,current:!!this.current,
        change:(o:ReaderOptions) => this.change(o),done: () => { this.translation = false },
        modelChanged: () => this.modelChanged()})
    } else {
      this.regular()
    }
  }

  @Builder
  regular() {
    Column() {
      Row() {
        Text('阅读设置').fontSize(21).fontWeight(FontWeight.Bold).fontColor(INK).layoutWeight(1)
        Button('完成').fontColor(this.vm.accent).fontSize(16).backgroundColor(Color.Transparent)
          .onClick(() => this.done())
      }.height(56).width('100%')
      Scroll() {
        Column({space: 8}) {
          if (this.readonlySession) {
            Text('预览和无痕模式的更改仅本次生效').fontColor(MUTED).fontSize(13)
          }
          Row({space:10}) {
            SymbolGlyph($r('sys.symbol.translate')).fontSize(21).fontColor([this.vm.accent])
            Text('翻译与嵌字').fontSize(16).fontColor(INK).layoutWeight(1)
            Text(this.options.autoTranslate ? languageName(this.options.targetLang) : '手动')
              .fontSize(13).fontColor(MUTED).maxLines(1)
            SymbolGlyph($r('sys.symbol.chevron_right')).fontSize(13).fontColor([MUTED])
          }.height(50).width('100%').padding({left:14,right:14}).backgroundColor(CARD).borderRadius(16)
            .onClick(() => { this.translation = true })
          this.choice('布局', ['自动','单页','双页','条漫'],this.options.layout,
            (i: number) => this.apply((o: ReaderOptions) => { o.layout = i }))
          if (this.options.layout !== 3) {
            this.choice('阅读方向', ['从左向右','从右向左'],this.options.rtl ? 1 : 0,
              (i:number) => this.apply((o: ReaderOptions) => { o.rtl = i === 1 }))
            this.toggle('适应宽度', this.options.fitWidth, (v:boolean) => this.apply((o: ReaderOptions) => { o.fitWidth = v }))
          }
          if (this.options.layout !== 3) {
            this.toggle('自动裁去空边',!!this.options.cropEdges,(v:boolean) => this.apply((o:ReaderOptions) => { o.cropEdges = v }))
          }
          this.choice('夜间显示',['原色','智能','反色','暖纸'],this.options.nightPage ?? 0,
            (i:number) => this.apply((o:ReaderOptions) => { o.nightPage = i }))
          Text('智能模式下黑白页反色，彩页使用暖纸。裁边仅用于分页原图，保存和分享保留原图。').fontColor(MUTED).fontSize(12)
          this.toggle('读完提示下一本',this.options.nextPrompt !== false,(v:boolean) => this.apply((o:ReaderOptions) => { o.nextPrompt = v }))
          this.choice('休息提醒',['关闭','20 分','30 分','60 分'],Math.max(0,[0,20,30,60].indexOf(this.options.breakMinutes ?? 0)),
            (i:number) => this.apply((o:ReaderOptions) => { o.breakMinutes = [0,20,30,60][i] }))
          this.choice('背景', ['墨黑','纸白','暖灰'],this.options.tone,
            (i: number) => this.apply((o: ReaderOptions) => { o.tone = i }))
          this.choice('向前、向后预加载', ['关闭','1 页','2 页','3 页'],this.options.preload,
            (i:number) => this.apply((o: ReaderOptions) => { o.preload = i }))
          Text('在线预加载会使用流量。').fontColor(MUTED).fontSize(12)
          Row({space: 10}) {
            SymbolGlyph($r('sys.symbol.sun_max')).fontColor([MUTED]).fontSize(21)
            Slider({value: Math.round(this.options.dim * 100), min:0, max:70, step:5}).layoutWeight(1)
              .selectedColor(this.vm.accent).onChange((v:number) => this.apply((o: ReaderOptions) => { o.dim = v / 100 }))
            Text('调暗 ' + Math.round(this.options.dim * 100) + '%').fontColor(MUTED).fontSize(13)
          }.width('100%')
          this.toggle('底部缩略图',this.options.rail,(v:boolean) => this.apply((o: ReaderOptions) => { o.rail = v }))
          this.toggle('显示进度条',this.options.progress,(v:boolean) => this.apply((o: ReaderOptions) => { o.progress = v }))
          this.toggle('收起工具栏后显示页码',this.options.counter,(v:boolean) => this.apply((o: ReaderOptions) => { o.counter = v }))
          this.toggle('打开时隐藏工具栏',this.options.hideOnOpen,(v:boolean) => this.apply((o: ReaderOptions) => { o.hideOnOpen = v }))
          this.toggle('保持屏幕常亮',this.options.keepAwake,(v:boolean) => this.apply((o: ReaderOptions) => { o.keepAwake = v }))
          this.choice('两侧轻点翻页区域', ['关闭','15%','20%','30%','40%'],[0,0.15,0.2,0.3,0.4].indexOf(this.options.tapRatio),
            (i:number) => this.apply((o: ReaderOptions) => { o.tapRatio = [0,0.15,0.2,0.3,0.4][i] }))
          this.toggle('翻页动画',this.options.turnAnimation,(v:boolean) => this.apply((o: ReaderOptions) => { o.turnAnimation = v }))
          this.toggle('长按图片显示菜单',this.options.holdMenu,(v:boolean) => this.apply((o: ReaderOptions) => { o.holdMenu = v }))
          this.toggle('双指轻点退出',this.options.twoFingerExit === true,(v:boolean) => this.apply((o: ReaderOptions) => { o.twoFingerExit = v }))
          Text('轻点中央收放工具栏，双击或双指捏合缩放。分页模式可从页面顶部向下拖动退出。').fontColor(MUTED).fontSize(13)
          if (!this.readonlySession) {
            this.choice('退到后台时的实况窗',['关闭','仅进度','封面和进度'],this.vm.shelf.settings.readWindow,
              (value:number) => {
                this.vm.shelf.settings.readWindow = value
                this.vm.persist(false)
                this.vm.prepareCover()
              })
            if (this.vm.shelf.settings.readWindow > 0) {
              if (this.vm.shelf.settings.readWindow === 2) {
                this.toggle('同时显示书名、作者和语言',this.vm.shelf.settings.readIdentity !== false,(v:boolean) => {
                  this.vm.shelf.settings.readIdentity = v
                  this.vm.persist(false)
                })
              }
              this.toggle('实况不可用时用本机通知',this.vm.shelf.settings.readFallback === true,
                (v:boolean) => { this.vm.fallback(v) })
              Text(this.vm.bookmarkWindow.status || '提醒最多显示 10 分钟。封面可能出现在锁屏上，实况显示方式由系统和应用权益决定。')
                .fontColor(MUTED).fontSize(13).lineHeight(19)
            }
            this.presets()
          }
          Row().height(18)
        }.width('100%').alignItems(HorizontalAlign.Start)
      }.layoutWeight(1).scrollBar(BarState.Off)
    }.width('100%').height('100%').backgroundColor(BASE).padding({left: 20, right: 20})
  }
}
