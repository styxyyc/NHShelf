import { LibraryModel } from '../state/LibraryModel'
import { SECTIONS } from '../core/Models'
import { IconButton, Note, INK, MUTED, CARD, SOFT, LINE, glass } from '../ui/Elements'
import { BookGrid } from '../ui/BookViews'

@ComponentV2
export struct ShelfPage {
  @Require @Param vm: LibraryModel
  @Builder
  sortMenu() {
    Menu() {
      MenuItem({content:'我的书单'}).onClick(() => this.vm.openLists())
      ForEach(['默认排序','按标题','按页数','按进度'], (label:string, i:number) => {
        MenuItem({content:label}).selected(this.vm.sort === i).onClick(() => {
          this.vm.sort = i
          this.vm.shelf.settings.shelfSort = i
          this.vm.persist()
        })
      },(label:string) => label)
    }
  }

  @Builder
  shelfBar() {
    Stack() {
      if (!this.vm.topTabs) {
        Text('书架').fontSize(16).fontWeight(FontWeight.Bold).fontColor(INK)
      }
      Row() {
        Button({type:ButtonType.Capsule}) {
          Row({space:4}) {
            Text('排序').fontSize(14).fontWeight(FontWeight.Medium).fontColor(INK)
            SymbolGlyph($r('sys.symbol.chevron_down')).fontSize(11).fontColor([MUTED])
          }
        }.height(42).padding({left:14,right:12}).accessibilityText('书架排序')
          .backgroundColor(CARD).border({width:0.6,color:LINE}).systemMaterial(glass()).bindMenu(this.sortMenu)
        Blank()
        Row({space:2}) {
          IconButton({icon:this.vm.shelf.settings.list ? $r('sys.symbol.square_grid_2x2') : $r('sys.symbol.list_bullet'),
            label:'切换书架布局',glyphSize:19,action:() => {
              this.vm.shelf.settings.list = !this.vm.shelf.settings.list
              this.vm.persist(false)
            }})
          IconButton({icon:$r('sys.symbol.plus'),label:'导入漫画',action:() => { this.vm.pick() }})
        }.height(44).backgroundColor(CARD).border({width:0.6,color:LINE}).borderRadius(22).systemMaterial(glass())
      }.width('100%')
    }.height(this.vm.wide ? 76 : 64).width('100%')
    Search({value:this.vm.filter,placeholder:'搜索书架'}).height(42).width('100%').maxLength(256)
      .backgroundColor(CARD).border({width:0.6,color:LINE,radius:22}).margin({bottom:10})
      .onChange((s:string) => { this.vm.filter = s; this.vm.update() })
  }

  @LocalBuilder
  emptyShelf() {
    if (!this.vm.grid.length) {
      Note({text: this.vm.filter ? '没有匹配的作品' : ['还没有在读作品','还没有收藏','待读清单是空的',
        '导入第一本漫画','还没有书签','没有阅读记录','还没有读完的作品'][this.vm.section],
        hint: this.vm.filter ? '试试作品名、编号或作者名' : this.vm.section === 3 ?
          '从文件管理或云盘选择 CBZ、ZIP，导入后可离线阅读。' :
          ['读过的作品可以从这里继续。','点按封面右上角的心形图标即可收藏。','在作品详情中加入待读。','',
          '在阅读器中点按书签图标，稍后可以回到这一页。','无痕阅读不会出现在这里。','读到最后一页或在详情中手动标记。'][this.vm.section],
        button: !this.vm.filter && (this.vm.section === 3 || this.vm.section === 0) ? '导入 CBZ 或 ZIP' : '',
        tint: this.vm.accent, action: () => { this.vm.pick() }})
    }
  }

  build() {
    Column() {
      Column() {
        this.shelfBar()
      }.width('100%').padding({left:this.vm.wide ? 26 : 18,right:this.vm.wide ? 26 : 18})
      Row() {
        Row({space:2}) {
          ForEach(SECTIONS,(label:string,i:number) => {
            Button({type:ButtonType.Normal}) {
              Text(label).fontColor(INK).fontSize(this.vm.width < 360 ? 11 : 12.5)
                .fontWeight(this.vm.section === i ? FontWeight.Bold : FontWeight.Medium)
                .maxLines(1).minFontSize(10).maxFontSize(13)
            }.height(31).layoutWeight(1).padding(0).borderRadius(15)
              .backgroundColor(this.vm.section === i ? CARD : Color.Transparent)
              .accessibilityText(label).accessibilitySelected(this.vm.section === i)
              .onClick(() => this.vm.chooseSection(i))
          },(s:string) => s)
        }.padding(3).borderRadius(18).backgroundColor(SOFT).width('100%').constraintSize({maxWidth:700})
      }.width('100%').padding({left:this.vm.wide ? 26 : 18,right:this.vm.wide ? 26 : 18,top:2,bottom:0})
        .justifyContent(FlexAlign.Center)
      Column() {
        BookGrid({vm: this.vm, items: this.vm.grid, list: this.vm.shelf.settings.list,
          density: this.vm.shelf.settings.density, marker: this.vm.section + '-' + this.vm.sort + this.vm.filter,
          footer: this.emptyShelf})
      }.layoutWeight(1)
      .parallelGesture(PanGesture({direction:PanDirection.Horizontal,distance:26}).onActionEnd((ev:GestureEvent) => {
        if (Math.abs(ev.offsetX) < 60 || Math.abs(ev.offsetX) < Math.abs(ev.offsetY)*1.6) return
        const next = this.vm.section + (ev.offsetX < 0 ? 1 : -1)
        if (next >= 0 && next < SECTIONS.length) this.vm.chooseSection(next)
      }))
    }.width('100%').height('100%')
  }
}
