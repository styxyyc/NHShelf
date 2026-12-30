import { LibraryModel } from '../state/LibraryModel'
import { Rows } from '../ui/Rows'
import { Picture, BASE, BarTitle } from '../ui/Elements'
import { Book, SECTIONS } from '../core/Models'
import { IconButton, Note, INK, MUTED, CARD, SOFT, LINE, glass } from '../ui/Elements'
import { BookGrid } from '../ui/BookViews'

@ComponentV2
export struct ShelfPage {
  @Require @Param vm: LibraryModel
  @Builder
  sortMenu() {
    Menu() {
      MenuItem({content:'我的书单'}).onClick(() => this.vm.openLists())
      MenuItem({content:'多选作品'}).enabled(this.vm.grid.length > 0).onClick(() => this.vm.navigate('batch'))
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
    Row({space:8}) {
      Search({value:this.vm.filter,placeholder:'搜索书架'}).height(42).layoutWeight(1).maxLength(256)
        .backgroundColor(CARD).border({width:0.6,color:LINE,radius:22})
        .onChange((s:string) => { this.vm.filter = s; this.vm.update() })
      Button('智能筛选').height(42).backgroundColor(CARD).fontColor(this.vm.accent)
        .onClick(() => this.vm.navigate('smart'))
    }.width('100%').margin({bottom:10})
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

@ComponentV2
export struct BatchPage {
  @Require @Param vm: LibraryModel
  @Local chosen: string[] = []
  private books: Book[] = []
  private rows: Rows = new Rows()

  aboutToAppear(): void {
    this.books = this.vm.grid.slice()
    this.rows.set(this.books.length)
  }

  private selected(): Book[] {
    const ids = new Set<string>(this.chosen)
    return this.books.filter(b => ids.has(b.id))
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'已选 ' + this.chosen.length + ' 本',back:true})
      Button(this.chosen.length === this.books.length ? '取消全选' : '全选当前结果')
        .backgroundColor(Color.Transparent).fontColor(this.vm.accent).onClick(() => {
          this.chosen = this.chosen.length === this.books.length ? [] : this.books.map(b => b.id)
        })
      List({space:8}) {
        LazyForEach(this.rows,(i:number) => {
          ListItem() {
            Row({space:12}) {
              Picture({vm:this.vm,book:this.books[i]}).width(42).height(58).borderRadius(6).clip(true)
              Text(this.books[i].title).fontSize(15).fontColor(INK).layoutWeight(1).maxLines(2)
              SymbolGlyph(this.chosen.includes(this.books[i].id) ? $r('sys.symbol.checkmark_circle') : $r('sys.symbol.circle'))
                .fontSize(24).fontColor([this.chosen.includes(this.books[i].id) ? this.vm.accent : MUTED])
            }.padding(10).width('100%').backgroundColor(CARD).borderRadius(16).onClick(() => {
              const id = this.books[i].id
              this.chosen = this.chosen.includes(id) ? this.chosen.filter(k => k !== id) : this.chosen.concat([id])
            })
          }
        },(i:number) => this.books[i].id)
      }.layoutWeight(1).width('100%')
      Row({space:12}) {
        Button('加入待读').layoutWeight(1).backgroundColor(SOFT).fontColor(this.vm.accent).onClick(() => {
          const now = Date.now()
          for (const b of this.selected()) {
            const r = this.vm.shelf.records[b.id]
            if (r && !r.laterAt) r.laterAt = now
          }
          if (this.vm.persist()) this.vm.back()
        })
        Button('加入书单').layoutWeight(1).backgroundColor(this.vm.primaryFill).fontColor(Color.White)
          .onClick(() => this.vm.openLists(undefined,this.selected()))
      }.width('100%').enabled(this.chosen.length > 0).opacity(this.chosen.length ? 1 : 0.45).margin({top:12,bottom:20})
    }.padding({left:16,right:16}).width('100%').height('100%').backgroundColor(BASE)
  }
}
