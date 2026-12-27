import { Want } from '@kit.AbilityKit'
import { picker } from '@kit.CoreFileKit'
import { ReaderOptions } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'
import { INK, MUTED, SOFT, CARD, LINE, IconButton } from '../ui/Elements'
import { ModelStore, modelStore } from './ModelStore'
import { MODEL_URL, MODEL_NAME } from './ModelPackage'
import { languageName, language, CODES, NAMES } from './Language'

@ComponentV2
export struct ModelCard {
  @Require @Param vm: LibraryModel
  @Event changed: () => void = () => {}
  @Local store: ModelStore = modelStore()
  private alive: boolean = false

  aboutToAppear(): void {
    this.alive = true
    this.store.inspect(this.vm.context?.filesDir ?? '')
  }

  aboutToDisappear(): void { this.alive = false }

  private async openDownload(): Promise<void> {
    if (!this.vm.context) return
    try {
      const want: Want = {action: 'ohos.want.action.viewData', entities: ['entity.system.browsable'], uri: MODEL_URL}
      await this.vm.context.startAbility(want)
    } catch (_) {
      this.store.status = '未能打开浏览器，可从交付目录复制模型到设备后导入'
    }
  }

  private async install(): Promise<void> {
    if (!this.vm.context || this.store.busy) return
    // Opening the system picker can suspend the reader and destroy this sheet.
    // Use the captured book/account identity, never a detached component, for the result.
    const vm = this.vm
    const context = this.vm.context
    const shelf = vm.shelf
    const reader = vm.reader
    const store = this.store
    try {
      const pickerView = new picker.DocumentViewPicker(context)
      const paths = await pickerView.select({maxSelectNumber: 1})
      if (!paths.length || vm.shelf !== shelf || vm.reader !== reader) return
      const revision = store.revision
      await store.install(context.filesDir, paths[0])
      if (vm.shelf !== shelf || vm.reader !== reader || store.revision === revision) return
      if (reader) vm.onTranslationModelChanged?.()
      else if (this.alive) this.changed()
    } catch (_) {
      if (vm.onScreen && vm.shelf === shelf && vm.reader === reader) vm.toast('未选择模型文件')
    }
  }

  private async remove(): Promise<void> {
    if (!this.vm.ui || this.store.busy) return
    try {
      const choice = await this.vm.ui.getPromptAction().showDialog({
        title: '移除离线模型？', message: '将释放约 1.31 GB 空间。外部文件、漫画和阅读记录会保留。',
        buttons: [{text:'取消',color:'#86868B'}, {text:'移除',color:this.vm.accent}]
      })
      if (choice.index !== 1 || !this.alive) return
      await this.store.remove()
      if (this.alive) this.changed()
    } catch (_) {}
  }

  build() {
    Column({space: 10}) {
      Row({space: 10}) {
        SymbolGlyph($r('sys.symbol.translate')).fontSize(23).fontColor([this.vm.accent])
        Column({space: 3}) {
          Text('离线翻译模型').fontSize(16).fontColor(INK).fontWeight(FontWeight.Medium)
          Text('Index-Translate 2B  ·  1.31 GB').fontSize(12).fontColor(MUTED)
        }.layoutWeight(1).alignItems(HorizontalAlign.Start)
        if (!this.store.busy && this.store.installed) {
          IconButton({icon:$r('sys.symbol.trash'),label:'移除模型副本',diameter:38,glyphSize:17,
            action: () => { this.remove() }})
        } else if (!this.store.busy) {
          Text('未导入').fontSize(12).fontColor(MUTED)
        }
      }.width('100%')
      if (this.store.busy) {
        Progress({value: Math.max(0,this.store.percent),total:100,type:ProgressType.Linear}).width('100%')
          .color(this.vm.accent)
        Button('取消导入').backgroundColor(SOFT).fontColor(INK).height(38).fontSize(14)
          .onClick(() => this.store.stopImport())
      } else {
        if (!this.store.ready) {
          Text('已有文件可直接导入。点“获取模型”会打开浏览器，下载完成后请选取下方文件。')
            .fontColor(MUTED).fontSize(13).lineHeight(20)
          Text(MODEL_NAME).fontColor(INK).fontSize(12).copyOption(CopyOptions.LocalDevice)
        }
        Row({space:10}) {
          if (!this.store.ready) {
            Button('获取模型').fontSize(14).height(40).fontColor(INK).backgroundColor(SOFT)
              .layoutWeight(1).onClick(() => { this.openDownload() })
          } else {
            Text('已导入 · 可离线使用').fontSize(13).fontColor(MUTED).layoutWeight(1)
          }
          Button(this.store.ready ? '重新导入' : '导入文件').fontSize(14).height(40)
            .fontColor(this.store.ready ? this.vm.accent : Color.White)
            .backgroundColor(this.store.ready ? SOFT : this.vm.accent).layoutWeight(1)
            .id('mt-import').onClick(() => { this.install() })
        }.width('100%')
      }
      if (this.store.status) {
        Text(this.store.status).fontSize(13).fontColor(MUTED).lineHeight(19)
      }
    }.alignItems(HorizontalAlign.Start).padding(16).width('100%').backgroundColor(CARD).borderRadius(19)
  }
}

@ComponentV2
export struct TranslationOptions {
  @Require @Param vm: LibraryModel
  @Require @Param options: ReaderOptions
  @Param current: boolean = false
  @Param temporary: boolean = false
  @Param page: number = 0
  @Event change: (value: ReaderOptions) => void = () => {}
  @Event done: () => void = () => {}
  @Event runPage: () => void = () => {}
  @Event modelChanged: () => void = () => {}

  private patch(edit: (o: ReaderOptions) => void): void {
    const o = JSON.parse(JSON.stringify(this.options)) as ReaderOptions
    edit(o)
    this.change(o)
  }

  private select(source: boolean, code: string): void {
    this.patch((o: ReaderOptions) => {
      if (source) o.sourceLang = code
      else o.targetLang = code
    })
  }

  @Builder
  menu(source: boolean) {
    Menu() {
      if (source) {
        MenuItem({content:'自动识别'}).onClick(() => this.select(true, 'auto'))
      }
      ForEach(NAMES, (name: string, i: number) => {
        MenuItem({content:name}).onClick(() => this.select(source, CODES[i]))
      }, (name: string) => name)
    }.constraintSize({maxHeight:340})
  }

  @Builder
  fromMenu() { this.menu(true) }

  @Builder
  toMenu() { this.menu(false) }

  @Builder
  label(source: boolean) {
    Column({space: 5}) {
      Text(source ? '原文' : '译文').fontColor(MUTED).fontSize(12)
      Row({space:5}) {
        Text(languageName(source ? language(this.options.sourceLang) : language(this.options.targetLang,'zh'))).fontColor(INK).fontWeight(FontWeight.Medium).fontSize(16)
          .minFontSize(12).maxFontSize(16).maxLines(1)
        SymbolGlyph($r('sys.symbol.chevron_down')).fontColor([MUTED]).fontSize(11)
      }
    }.height(70).justifyContent(FlexAlign.Center).layoutWeight(1).accessibilityText((source ? '原文 ' : '译文 ') + languageName(source ? language(this.options.sourceLang) : language(this.options.targetLang,'zh')))
      .bindMenu(source ? this.fromMenu : this.toMenu)
  }

  @Builder
  switchRow(title: string, value: boolean, fn: (v: boolean) => void) {
    Row({space: 8}) {
      Text(title).fontSize(16).fontColor(INK).layoutWeight(1)
      Toggle({type:ToggleType.Switch,isOn:value}).accessibilityText(title).selectedColor(this.vm.accent)
        .onChange(fn)
    }.height(52).width('100%')
  }

  build() {
    Column() {
      Row() {
        Text('翻译与嵌字').fontSize(21).fontWeight(FontWeight.Bold).fontColor(INK).layoutWeight(1)
        Button('完成').fontSize(16).fontColor(this.vm.accent).backgroundColor(Color.Transparent)
          .onClick(() => this.done())
      }.height(58).width('100%')
      Scroll() {
        Column({space: 14}) {
          Row() {
            this.label(true)
            SymbolGlyph($r('sys.symbol.arrow_right')).fontColor([MUTED]).fontSize(18)
            this.label(false)
          }.width('100%').borderRadius(19).backgroundColor(CARD)
          Column() {
            this.switchRow('自动翻译当前页',this.options.autoTranslate === true,
              (v: boolean) => this.patch((o: ReaderOptions) => {o.autoTranslate = v}))
            Divider().color(LINE).strokeWidth(0.5)
            this.switchRow('在原图上嵌字',this.options.showLettering !== false,
              (v: boolean) => this.patch((o: ReaderOptions) => {o.showLettering = v}))
            Divider().color(LINE).strokeWidth(0.5)
            this.switchRow('优先使用内置识别',this.options.embeddedOCR === true,
              (v: boolean) => this.patch((o: ReaderOptions) => {o.embeddedOCR = v}))
          }.padding({left:16,right:16}).width('100%').backgroundColor(CARD).borderRadius(19)
          Text(this.temporary ? '预览和无痕模式的阅读偏好仅在本次生效。' :
            (this.current ? '这本书的设置会单独保留。' : '未单独设置的作品会使用这里的默认值。'))
            .fontSize(13).fontColor(MUTED).lineHeight(19)
          if (this.page > 0) {
            Button('翻译第 ' + this.page + ' 页').fontSize(16).fontWeight(FontWeight.Medium)
              .height(46).width('100%').fontColor(Color.White).backgroundColor(this.vm.accent)
              .id('mt-current').onClick(() => this.runPage())
          }
          ModelCard({vm:this.vm,changed:this.modelChanged})
          Text('提取文字和简繁转换无需导入模型。默认使用系统识别，未读到文字或不可用时改用内置识别。主要识别中、日、英、韩文。花体字和竖排可能有误。')
            .fontSize(13).fontColor(MUTED).lineHeight(20)
          Text('识别和翻译在本机进行。嵌字仅用于阅读，保存和分享仍使用原图。')
            .fontSize(13).fontColor(MUTED).lineHeight(20)
        }.width('100%').alignItems(HorizontalAlign.Start).padding({bottom:24})
      }.width('100%').layoutWeight(1).scrollBar(BarState.Off)
    }.width('100%').height('100%').padding({left:18,right:18})
  }
}
