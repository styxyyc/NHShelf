import { Book, BookList } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'
import { BarTitle, CARD, BASE, INK, SOFT, MUTED } from '../ui/Elements'
import { Picture } from '../ui/Elements'

@ComponentV2
export struct ListsPage {
  @Require @Param vm: LibraryModel
  @Local draft: string = ''
  @Local renaming: string = ''
  @Local moving: string = ''
  @Local distance: number = 0
  @Local expanded: string = ''

  private async remove(list: BookList): Promise<void> {
    if (!this.vm.ui) return
    try {
      const result = await this.vm.ui.getPromptAction().showDialog({
        title:'删除书单「' + list.name + '」？',message:'只删除书单，保留作品、下载和阅读进度。',
        buttons:[{text:'取消',color:'#84848A'},{text:'删除书单',color:this.vm.accent}]
      })
      if (result.index !== 1 || !this.vm.lists().includes(list)) return
      this.vm.shelf.bookLists = this.vm.lists().filter(v => v !== list)
      this.expanded = ''
      this.draft = ''
      this.renaming = ''
      this.vm.persist()
    } catch (_) {}
  }

  @Builder
  entries(list: BookList) {
    if (!list.ids.length) {
      Text('长按作品封面，加入这个书单。').fontSize(14).fontColor(MUTED)
    }
    ForEach(list.ids,(id:string) => {
      if (this.vm.shelf.titles[id]) {
        this.item(list,this.vm.shelf.titles[id])
      }
    },(id:string) => id)
    Row({space:12}) {
      Button('重命名').backgroundColor(SOFT).fontColor(INK).onClick(() => {
        this.draft = list.name
        this.renaming = list.name
      })
      Button('删除书单').backgroundColor(SOFT).fontColor(this.vm.accent).onClick(() => this.remove(list))
    }
  }

  @Builder
  item(list: BookList, book: Book) {
    Row({space:12}) {
      Row({space:10}) {
        Stack() { Picture({vm:this.vm,book:book}) }.width(46).height(64).borderRadius(6).clip(true)
        Text(book.title).layoutWeight(1).fontColor(INK).fontSize(15).maxLines(2)
      }.layoutWeight(1).onClick(() => this.vm.detail(book))
      SymbolGlyph($r('sys.symbol.list_bullet')).fontSize(18).fontColor([MUTED]).width(40).height(46)
        .accessibilityText('上下拖动调整顺序').priorityGesture(PanGesture({direction:PanDirection.Vertical,distance:5})
          .onActionStart(() => { this.moving = book.id; this.distance = 0 })
          .onActionUpdate((event:GestureEvent) => { this.distance = event.offsetY })
          .onActionCancel(() => { this.moving = ''; this.distance = 0 })
          .onActionEnd((event:GestureEvent) => {
            this.moving = ''
            this.distance = 0
            this.vm.moveTitle(list,book.id,event.offsetY/76)
          }))
      Button('移出').fontSize(13).backgroundColor(SOFT).fontColor(MUTED)
        .onClick(() => this.vm.changeList(list,book))
    }.width('100%').translate({y:this.moving === book.id ? this.distance : 0})
      .backgroundColor(this.moving === book.id ? SOFT : CARD).borderRadius(10).zIndex(this.moving === book.id ? 2 : 0)
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:this.vm.batchBooks.length ? '加入书单 · ' + this.vm.batchBooks.length + ' 本' : this.vm.listBook ? '加入或移出书单' : '我的书单',back:true})
      if (this.vm.listBook) {
        Text(this.vm.listBook.title).fontSize(15).fontColor(MUTED).maxLines(2).margin({bottom:10})
      }
      Row({space:8}) {
        TextInput({text:this.draft,placeholder:this.renaming ? '新名称' : '新书单名称'}).layoutWeight(1)
          .maxLength(36).onChange((s:string) => { this.draft = s })
        Button(this.renaming ? '保存' : '新建').backgroundColor(this.vm.primaryFill).fontColor(Color.White)
          .enabled(this.draft.trim().length > 0).onClick(() => {
            if (this.vm.nameList(this.draft,this.renaming)) {
              if (this.vm.batchBooks.length) { this.vm.back(); return }
              this.expanded = this.draft.trim()
              this.draft = ''
              this.renaming = ''
            }
          })
        if (this.renaming) {
          Button('取消').backgroundColor(SOFT).fontColor(INK).onClick(() => { this.renaming = ''; this.draft = '' })
        }
      }.width('100%').padding({left:16,right:16})
      if (!this.vm.visibleLists.length) {
        Text('把喜欢的作品收进同一个书单').fontColor(MUTED).margin({top:36})
      }
      List({space:12}) {
        ForEach(this.vm.visibleLists,(list:BookList) => {
          ListItem() {
            Column({space:12}) {
              Row({space:12}) {
                Text(list.name).layoutWeight(1).fontSize(17).fontWeight(FontWeight.Medium).fontColor(INK)
                Text(list.ids.length + ' 本').fontColor(MUTED).fontSize(14)
                if (this.vm.listBook) {
                  Text(list.ids.includes(this.vm.listBook.id) ? '已加入 ✓' : '加入').fontColor(this.vm.accent)
                } else {
                  SymbolGlyph(this.expanded === list.name ? $r('sys.symbol.chevron_down') : $r('sys.symbol.chevron_right'))
                    .fontColor([MUTED]).fontSize(15)
                }
              }.height(44).width('100%').onClick(() => {
                if (this.vm.batchBooks.length) this.vm.addBatch(list)
                else if (this.vm.listBook) this.vm.changeList(list,this.vm.listBook)
                else this.expanded = this.expanded === list.name ? '' : list.name
              })
              if (!this.vm.listBook && this.expanded === list.name) { this.entries(list) }
            }.width('100%').backgroundColor(CARD).padding(14).borderRadius(20)
          }
        },(list:BookList) => this.vm.revision + '-' + list.name)
      }.width('100%').padding(16).layoutWeight(1)
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
