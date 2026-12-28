import { LibraryModel } from '../state/LibraryModel'
import { Book, Transfer, formatBytes } from '../core/Models'
import { transferLabel } from '../state/Downloads'
import { BarTitle, IconButton, Picture, Chip, SectionTitle, Note, INK, CARD, MUTED, SOFT, BASE } from '../ui/Elements'
import { BookGrid } from '../ui/BookViews'

@ComponentV2
export struct DownloadsPage {
  @Require @Param vm: LibraryModel

  private label(t: Transfer): string {
    const current = this.vm.downloads.active === t.id
    const size = current ? this.vm.downloads.total : t.size
    const done = current ? this.vm.downloads.received : t.bytes
    const stage = current ? this.vm.downloads.stage : t.state
    return transferLabel(stage) + (stage === 'checking' ? '  ' + this.vm.downloads.progress + '%' :
      (done ? '  ' + formatBytes(done) + (size ? ' / ' + formatBytes(size) : '') : ''))
  }

  @Builder
  item(t: Transfer, b: Book) {
    Row({space:10}) {
      Picture({vm:this.vm, book:b}).width(51).height(73).borderRadius(8).clip(true)
        .onClick(() => this.vm.detail(b))
      Column({space:7}) {
        Text(b.title).fontColor(INK).fontWeight(FontWeight.Medium).fontSize(14).maxLines(2)
          .textOverflow({overflow:TextOverflow.Ellipsis}).onClick(() => this.vm.detail(b))
        if (t.state === 'queued' && this.vm.shelf.transfers.find((task:Transfer) => task.state === 'queued')?.id !== t.id) {
          Text('优先下载').fontColor(this.vm.accent).fontSize(14).height(36)
            .onClick(() => this.vm.downloads.prioritize(t))
        }
        Text(this.label(t)).fontColor(MUTED).fontSize(12)
        if (t.message) { Text(t.message).fontColor(this.vm.accent).fontSize(12).maxLines(2) }
        if (this.vm.downloads.active === t.id) {
          Progress({value:this.vm.downloads.progress,total:100}).color(this.vm.accent).width('100%')
        }
      }.alignItems(HorizontalAlign.Start).layoutWeight(1)
      if (t.state === 'paused' || t.state === 'failed') {
        IconButton({icon:t.state === 'failed' ? $r('sys.symbol.arrow_clockwise') : $r('sys.symbol.play'),
          label:t.state === 'failed' ? '重试' : '继续下载',diameter:38,glyphSize:17,color:this.vm.accent,
          bg:SOFT,action: () => this.vm.downloads.resume(t)})
      } else {
        IconButton({icon:$r('sys.symbol.pause'),label:'暂停下载',diameter:38,glyphSize:17,bg:SOFT,
          action: () => this.vm.downloads.pause(t)})
      }
      IconButton({icon:$r('sys.symbol.xmark'),label:'取消下载',color:MUTED,diameter:36,glyphSize:14,
        action: () => { this.vm.downloads.remove(t) }})
    }.width('100%').padding(12).backgroundColor(CARD).borderRadius(18)
  }

  @LocalBuilder
  jobs() {
    Column({space: 10}) {
      if (this.vm.downloads.rows.length) {
        Row({space: 8}) {
          Text('队列  ' + this.vm.downloads.rows.length).fontSize(17).fontColor(INK)
            .fontWeight(FontWeight.Bold).layoutWeight(1)
          Chip({text:'全部暂停',action: () => this.vm.downloads.all(false)})
          Chip({text:'全部继续',action: () => this.vm.downloads.all(true)})
        }.width('100%')
        ForEach(this.vm.downloads.rows, (t: Transfer) => {
          if (this.vm.shelf.titles[t.id]) {
            this.item(t,this.vm.shelf.titles[t.id])
          }
        },(t: Transfer) => t.id + ':' + t.state + ':' + t.message)
      }
      if (this.vm.downloads.completed.length) {
        SectionTitle({text:'已下载  ' + this.vm.downloads.completed.length})
      } else if (!this.vm.downloads.rows.length) {
        Note({icon:$r('sys.symbol.arrow_down_circle'),text:'还没有下载',
          hint:this.vm.web.active.id === 'guest' ? '连接官网账号后，在作品详情中下载。完成后即可离线阅读。' :
            '在作品详情中点按下载按钮，完整校验后就会出现在这里。',
          button:this.vm.web.active.id === 'guest' ? '连接账号' : '去发现',tint:this.vm.accent,
          action: () => {
            if (this.vm.web.active.id === 'guest') this.vm.navigate('accounts')
            else this.vm.tab(0)
          }})
      }
    }.width('100%')
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'下载',subtitle:this.vm.web.remaining > 0 ?
        '站点等待中，剩余 ' + this.vm.web.remaining + ' 秒' : ''})
      Column() {
        BookGrid({vm:this.vm,items:this.vm.downloads.completed,density:this.vm.shelf.settings.density,header:this.jobs})
      }.layoutWeight(1)
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
