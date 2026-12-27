import { LibraryModel } from '../state/LibraryModel'
import { ReadingController } from '../reader/ReadingController'
import { INK, MUTED, CARD, SOFT, Chip, IconButton } from '../ui/Elements'
import { languageName } from './Language'
import { Line } from './Lettering'
import { PageText, stateText } from './Workflow'
import { ModelCard } from './TranslationOptions'

@ComponentV2
export struct TextPanel {
  @Require @Param vm: LibraryModel
  @Require @Param c: ReadingController
  @Param item: PageText | undefined = undefined

  private async copy(result: PageText, target: boolean): Promise<void> {
    if (!result.scan) return
    const lines: string[] = []
    for (let i = 0; i < result.scan.blocks.length; i++) {
      lines.push(target ? result.replies.get(i) ?? result.scan.blocks[i].text : result.scan.blocks[i].text)
    }
    try {
      const copy = await import('./LocalCopy')
      await copy.copyHere(lines.join('\n'))
      this.vm.toast(target ? '已复制译文，未译处保留原文' : '已复制本页原文')
    } catch (_) {
      this.vm.toast('复制失败，可长按文字手动选择')
    }
  }

  @Builder
  entry(block: Line, i: number, reply: string) {
    Row({space:12}) {
      Text(String(i + 1).padStart(2,'0')).fontSize(12).fontWeight(FontWeight.Bold)
        .fontColor(this.vm.accent).margin({top:3})
      Column({space:7}) {
        Text(block.text).fontSize(reply ? 14 : 17).fontColor(reply ? MUTED : INK).lineHeight(reply ? 21 : 25)
          .copyOption(CopyOptions.LocalDevice)
        if (reply) {
          Text(reply).fontSize(17).fontWeight(FontWeight.Medium).fontColor(INK).lineHeight(25)
            .copyOption(CopyOptions.LocalDevice)
        }
      }.layoutWeight(1).alignItems(HorizontalAlign.Start)
    }.alignItems(VerticalAlign.Top).width('100%').padding(16).backgroundColor(CARD).borderRadius(17)
  }

  @Builder
  content() {
    Row({space:8}) {
      if (this.item!.busy()) {
        LoadingProgress().width(18).height(18).color(this.vm.accent)
      }
      Text(this.c.vision.extractOnly && this.item!.scan?.blocks.length ? '已提取 ' + this.item!.scan.blocks.length + ' 处文字' :
        (this.item!.phase === 'done' && this.item!.replies.size ? '已翻译 ' + this.item!.replies.size + ' 处文字' :
        stateText(this.item!))).fontSize(14).fontWeight(FontWeight.Medium).fontColor(INK).layoutWeight(1)
      if (this.c.vision.extractOnly && this.item!.scan) {
        Text(this.item!.scan.embedded ? '内置识别' : '系统识别').fontSize(12).fontColor(MUTED)
      } else if (this.item!.source) {
        Text(languageName(this.item!.source) + '  →  ' + languageName(this.item!.target))
          .fontSize(12).fontColor(MUTED).maxLines(1).constraintSize({maxWidth:'52%'})
          .textOverflow({overflow:TextOverflow.Ellipsis})
      }
    }.width('100%').margin({bottom:10})
    if (this.item!.phase === 'translating' && this.item!.scan) {
      Progress({value:this.item!.done,total:this.item!.scan.blocks.length,type:ProgressType.Linear})
        .width('100%').color(this.vm.accent).margin({bottom:10})
    }
    Scroll() {
      Column({space:10}) {
        if (this.item!.needsModel && !this.c.vision.extractOnly) {
          ModelCard({vm:this.vm,changed: () => this.c.vision.refresh(this.c.options)})
        }
        if (this.item!.scan?.limited) {
          Text('本页文字较多，仅处理前 240 行。').fontSize(13).fontColor(MUTED)
        }
        if (this.item!.phase === 'partial' && this.item!.issue) {
          Text(this.item!.issue).fontSize(13).fontColor(MUTED)
        }
        if (this.item!.scan?.blocks.length) {
          ForEach(this.item!.scan.blocks, (line: Line, index: number) => {
            this.entry(line, index, this.c.vision.extractOnly ? '' : this.item!.replies.get(index) ?? '')
          }, (line: Line, index: number) => String(index) + '/' + line.text + '/' + (this.item!.replies.get(index) ?? '') +
            '/' + this.c.vision.extractOnly)
          Text(this.c.vision.extractOnly ? '长按可选择文字。' : ((this.item!.scan.embedded ? '内置识别' : '系统识别') + ' · 机器翻译仅供参考。')).fontSize(12).fontColor(MUTED).margin({top:6})
        } else if (!this.item!.busy()) {
          Column({space:14}) {
            SymbolGlyph($r('sys.symbol.character_viewfinder')).fontSize(40).fontColor([MUTED])
            Text(this.item!.phase === 'empty' ? '图片可能没有文字，或字体过于特殊。' : '可以重试本页，或返回继续阅读。')
              .fontSize(14).fontColor(MUTED).textAlign(TextAlign.Center)
          }.width('100%').padding({top:18,left:24,right:24})
        }
      }.alignItems(HorizontalAlign.Start).width('100%').padding({bottom:12})
    }.width('100%').layoutWeight(1).align(Alignment.Top).scrollBar(BarState.Auto)
    Scroll() {
      Row({space:8}) {
        if (this.item!.busy()) {
          Chip({text:'停止',action: () => this.c.vision.cancel()})
        }
        if (this.c.vision.extractOnly && this.item!.scan?.blocks.length) {
          Chip({text:'翻译本页',active:true,color:this.vm.accent,action: () => this.c.openText(this.item!.page,false)})
        } else if (this.item!.replies.size && this.c.options.showLettering !== false && this.c.vision.visible.includes(this.item!.page)) {
          Chip({text:this.c.vision.original ? '显示嵌字' : '看原图',active:true,color:this.vm.accent,action: () => {
            this.c.vision.original = !this.c.vision.original
            this.c.panel = ''
          }})
        }
        if (!this.c.vision.extractOnly && this.item!.replies.size) {
          Chip({text:'复制译文',action: () => { this.copy(this.item!,true) }})
        }
        if (this.item!.scan?.blocks.length) {
          Chip({text:'复制原文',action: () => { this.copy(this.item!,false) }})
        }
        if (!this.item!.busy()) {
          Chip({text:this.item!.phase === 'done' || this.item!.phase === 'text' ? '重新识别' : '重试',
            action: () => this.c.openText(this.item!.page,this.c.vision.extractOnly,true)})
        }
      }
    }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).align(Alignment.Start).width('100%')
      .height(54)
  }

  build() {
    Column() {
      Row({space:4}) {
        Text(this.c.vision.extractOnly ? '提取文字' : '译文对照').fontSize(21).fontWeight(FontWeight.Bold).fontColor(INK)
        Text('第 ' + this.c.actionPage + ' 页').fontSize(13).fontColor(MUTED).layoutWeight(1).margin({left:5})
        IconButton({icon:$r('sys.symbol.gearshape'),label:'翻译与嵌字',
          action: () => { this.c.panel = 'translation' }})
        IconButton({icon:$r('sys.symbol.xmark'),label:'关闭文字面板',action: () => { this.c.panel = '' }})
      }.width('100%').height(60)
      if (this.item) {
        this.content()
      } else {
        Button('重新提取').backgroundColor(this.vm.accent).margin({top:24})
          .onClick(() => this.c.openText(this.c.actionPage,this.c.vision.extractOnly,true))
      }
    }.width('100%').height('100%').padding({left:18,right:18,bottom:10})
  }
}
