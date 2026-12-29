import { ahead } from '../core/DiscoveryCore'
import { languages } from '../net/Codec'
import { Book, details, clamp } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'
import { Picture, IconButton, SectionTitle, Note, INK, CARD, SOFT, MUTED, BASE, LINE } from './Elements'
import { Rows, columns, cells } from './Rows'

function language(book: Book): string {
  return languages(book)[0]?.slice(0,4) ?? ''
}

@ComponentV2
export struct ContinueStrip {
  @Require @Param vm: LibraryModel
  @Local selected: Book = new Book()
  @Local options: boolean = false
  @Builder
  continueMenu() {
    Menu() {
      MenuItem({content:this.vm.record(this.selected).continueState === 1 ? '取消固定' : '固定到最前'})
        .onClick(() => this.vm.setContinue(this.selected,this.vm.record(this.selected).continueState === 1 ? 0 : 1))
      MenuItem({content:'从继续阅读隐藏'}).onClick(() => this.vm.setContinue(this.selected,-1))
    }
  }

  private initialX: number = 0
  private travel: number = 0

  private track(e: TouchEvent): void {
    if (e.type === TouchType.Down) {
      this.initialX = e.touches[0]?.windowX ?? 0
      this.travel = 0
    } else if (e.type === TouchType.Move && e.touches.length > 0) {
      this.travel = Math.max(this.travel, Math.abs(e.touches[0].windowX - this.initialX))
    } else if (e.type === TouchType.Cancel) this.travel = 99
  }

  @Builder
  card(book: Book) {
    Stack() {
      Picture({vm: this.vm, book: book}).blur(46).scale({ x: 1.20, y: 1.65 })
        .hitTestBehavior(HitTestMode.None)
      Row({space: 16}) {
        Row({ space: 16 }) {
          Stack({alignContent:Alignment.TopStart}) {
            Picture({ vm: this.vm, book: book })
            if (this.vm.shelf.settings.showLanguages && language(book)) {
              Text(language(book)).fontSize(9).fontColor(Color.White).fontWeight(FontWeight.Bold)
                .padding({left:4,right:4,top:2,bottom:2}).backgroundColor('#A6000000').borderRadius(5).margin(4)
            }
          }.width(this.vm.width < 365 ? 72 : 84).height(this.vm.width < 365 ? 100 : 116)
            .borderRadius(7).clip(true).shadow({radius:12,offsetY:4,color:'#48000000'})
          Column({ space: 6 }) {
            Text(book.title).fontColor(Color.White).fontWeight(FontWeight.Bold).fontSize(15)
              .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
            Text((this.vm.record(book).continueState === 1 ? '已固定 · ' : '') + '第 ' + this.vm.record(book).page + ' 页，共 ' + book.count + ' 页')
              .fontColor('#DBFFFFFF').fontSize(12).maxLines(1)
            Progress({value: this.vm.record(book).page, total: Math.max(1, book.count), type: ProgressType.Linear})
              .color(this.vm.accent).backgroundColor('#29FFFFFF').style({strokeWidth: 4}).width('100%').margin({top:5})
          }.layoutWeight(1).alignItems(HorizontalAlign.Start)
        }.height('100%').layoutWeight(1).padding({left: 14}).onTouch((e: TouchEvent) => this.track(e))
        .accessibilityGroup(true).accessibilityText('作品详情，' + book.title).id('continue-detail-' + book.id)
        .onClick(() => this.vm.continueBook(book, false, this.travel))
        .priorityGesture(LongPressGesture({duration:520}).onAction(() => {
          this.selected = book
          this.options = true
        }))
        Button({ type: ButtonType.Circle }) {
          SymbolGlyph($r('sys.symbol.book_open_fill')).fontSize(21).fontColor([Color.White])
        }.width(44).height(44).backgroundColor('#33FFFFFF').margin({right: 18})
        .accessibilityText('继续阅读，' + book.title + '，第 ' + this.vm.record(book).page + ' 页')
        .id('continue-read-' + book.id).onTouch((e: TouchEvent) => this.track(e))
        .onClick(() => this.vm.continueBook(book, true, this.travel))
      }.linearGradient({angle:135,colors:[['#45000000',0],['#8A000000',1]]}).width('100%').height('100%')
    }.width('100%').height(this.vm.width < 365 ? 132 : 148).backgroundColor('#453945').borderRadius(22).clip(true)
  }

  build() {
    Column() {
      if (this.vm.current.length && this.vm.shelf.settings.showContinue && !this.vm.incognito && this.vm.shelf.settings.history) {
        Row() {
          Text('继续阅读').padding({top:4}).fontSize(21).fontColor(INK).fontWeight(FontWeight.Bolder)
          Blank()
          Row({space:3}) {
            Text('查看全部').fontSize(14).fontColor(this.vm.accent)
            SymbolGlyph($r('sys.symbol.chevron_right')).fontSize(12).fontColor([this.vm.accent])
          }
        }.width('100%').height(46).onClick(() => {
          this.vm.tab(2)
          this.vm.chooseSection(0)
        })
        Swiper() {
          ForEach(this.vm.current, (book: Book) => {
            this.card(book)
          }, (book: Book) => book.id + '-' + this.vm.record(book).page + '-' + this.vm.record(book).continueState)
        }.indicator(false).loop(false).itemSpace(14)
          .displayCount(this.vm.wide && this.vm.width >= 925 && this.vm.current.length > 1 ? 2 : 1)
          .height(this.vm.width < 365 ? 132 : 148).width('100%').margin({ top: 4, bottom: 18 })
      }
    }.width('100%').bindMenu(this.options,this.continueMenu,{onDisappear:() => { this.options = false }})
  }
}

@ComponentV2
export struct BookTile {
  @Require @Param vm: LibraryModel
  @Require @Param book: Book
  @Param row: boolean = false
  @Param rank: number = 0
  @Param compact: boolean = false

  @Local options: boolean = false
  @Builder
  bookMenu() {
    Menu() {
      MenuItem({content:'加入或移出书单'}).onClick(() => this.vm.openLists(this.book))
      MenuItem({content:'作品详情'}).onClick(() => this.vm.detail(this.book))
      if (!this.vm.incognito && this.vm.shelf.settings.history && this.vm.record(this.book).page) {
        MenuItem({content:this.vm.record(this.book).continueState === -1 ? '恢复到继续阅读' : '从继续阅读隐藏'})
          .onClick(() => this.vm.setContinue(this.book,this.vm.record(this.book).continueState === -1 ? 0 : -1))
        MenuItem({content:this.vm.record(this.book).continueState === 1 ? '取消固定' : '固定到最前'})
          .onClick(() => this.vm.setContinue(this.book,this.vm.record(this.book).continueState === 1 ? 0 : 1))
      }
      MenuItem({content:'无痕阅读'}).onClick(() => this.vm.read(this.book,0,false,true))
    }
  }

  @Builder
  fav() {
    IconButton({ icon: this.vm.record(this.book).favorite ? $r('sys.symbol.heart_fill') : $r('sys.symbol.heart'),
      label: this.vm.record(this.book).favorite ? '取消收藏' : '收藏', glyphSize: this.row ? 19 : 17, diameter: this.row ? 44 : 36,
      bg: this.row ? SOFT : Color.Transparent, color: this.vm.record(this.book).favorite ?
        this.vm.accent : this.row ? MUTED : Color.White, action: () => this.vm.toggleFavorite(this.book) })
  }

  @Builder
  poster() {
    Stack({alignContent: Alignment.TopStart}) {
      Picture({vm: this.vm, book: this.book})
      if (!this.row && !this.compact && this.vm.shelf.settings.showHeart !== false) {
        Row().width('100%').height('100%').hitTestBehavior(HitTestMode.None)
          .radialGradient({center:['100%','0%'],radius:68,colors:[['#73000000',0],['#00000000',1]]})
      }
      if (!this.vm.incognito && this.vm.shelf.settings.showProgress !== false && this.vm.record(this.book).page > 0 && !this.row) {
        Column() {
          Blank()
          Progress({value: this.vm.record(this.book).page, total: Math.max(1, this.book.count)})
            .style({strokeWidth: 4}).color(this.vm.accent).backgroundColor('#18FFFFFF')
        }.width('100%').height('100%').padding(6).hitTestBehavior(HitTestMode.None)
      }
      if (this.rank > 0 || (this.vm.shelf.settings.showLanguages && language(this.book))) {
        Text(this.rank ? String(this.rank) : language(this.book))
          .fontColor(Color.White).fontSize(10).fontWeight(FontWeight.Bold).maxLines(1)
          .padding({left: 6, right: 6, top: 3, bottom: 3})
          .backgroundColor(this.rank > 0 && this.rank <= 3 ? this.vm.accent : '#9C131317')
          .borderRadius(6).margin({top: 7, left: 7})
      }
    }.width('100%').aspectRatio(0.72).borderRadius(10).clip(true)
      .priorityGesture(LongPressGesture({duration:520}).onAction(() => { this.options = true }))
      .bindMenu(this.options,this.bookMenu,{onDisappear:() => { this.options = false }})
      .accessibilityGroup(true).accessibilityText((this.vm.shelf.settings.coverOpensReader ? '开始阅读，' : '作品详情，') + this.book.title)
      .onClick(() => {
        if (this.vm.shelf.settings.coverOpensReader) this.vm.read(this.book)
        else this.vm.detail(this.book)
      })
  }

  @Builder
  label() {
    Column({space: 4}) {
      Text(this.book.title).fontColor(INK).fontWeight(this.row ? FontWeight.Medium : FontWeight.Normal).fontSize(this.row ? 16 : 14)
        .lineHeight(this.row ? 22 : 18).maxLines(this.compact || !this.row && !this.vm.shelf.settings.twoLineTitles ? 1 : 2).textOverflow({overflow: TextOverflow.Ellipsis})
      if (this.vm.shelf.settings.showMetadata !== false) {
        Text(details(this.book)).fontColor(MUTED).fontSize(this.row ? 13 : 12).maxLines(1).textOverflow({overflow: TextOverflow.Ellipsis})
      }
      if (this.row && !this.vm.incognito && this.vm.shelf.settings.showProgress !== false && this.vm.record(this.book).page) {
        Text(this.vm.record(this.book).completedRun ? '已读完' : '读到第 ' + this.vm.record(this.book).page + ' 页')
          .fontColor(this.vm.accent).fontSize(12)
      }
    }.width('100%').alignItems(HorizontalAlign.Start).onClick(() => this.vm.detail(this.book))
  }

  build() {
    if (this.row) {
      Row({space: 14}) {
        Column() { this.poster() }.width(72)
        Column() { this.label() }.layoutWeight(1)
        if (this.vm.shelf.settings.showHeart !== false) { this.fav() }
      }.width('100%').padding(10).borderRadius(17).backgroundColor(CARD)
    } else {
      Column({space: 8}) {
        Stack({alignContent: Alignment.TopEnd}) {
          this.poster()
          if (!this.compact && this.vm.shelf.settings.showHeart !== false) {
            Row() { this.fav() }.margin({top:4,right:4})
          }
        }.width('100%')
        this.label()
      }.width('100%').alignItems(HorizontalAlign.Start)
    }
  }
}

@ComponentV2
export struct BookGrid {
  @Require @Param vm: LibraryModel
  @Require @Param items: Book[]
  @Param list: boolean = false
  @Param ranking: boolean = false
  @Param density: number = 1
  @Param marker: string = ''
  @BuilderParam header: () => void = this.none
  @BuilderParam footer: () => void = this.none
  @Param browse:boolean = false
  @Local cacheRows:number = 2
  private previous:number = 0
  @Event more: () => void = () => {}
  @Local span: number = 3
  private rows: Rows = new Rows()
  private scroller: Scroller = new Scroller()
  private measured: number = 0

  @Builder
  none() {}

  @Monitor('marker')
  restartList(): void {
    if (this.rows.totalCount() > 0) this.scroller.scrollToIndex(0, false)
  }

  @Monitor('items', 'list', 'density')
  sourceChanged(): void {
    this.layout(this.measured || this.vm.width)
  }

  aboutToAppear(): void {
    this.layout(this.vm.width)
  }

  private layout(width: number): void {
    this.measured = width
    const desired = (this.vm.topTabs ? [214, 166, 124] : [176, 140, 108])[this.density] ?? 140
    const narrow = width < 560 && width >= 320
    this.span = this.list ? 1 : narrow ? [2,3,4][this.density] ?? 3 :
      columns(width - (this.vm.wide ? 52 : 36), desired, 2, 9)
    this.rows.set(Math.ceil(this.items.length / this.span))
  }

  build() {
    List({ scroller: this.scroller, space: 16.5 }) {
      ListItem() { this.header() }
      LazyForEach(this.rows, (n: number) => {
        ListItem() {
          Row({space: 14}) {
            ForEach(cells(this.span), (i: number) => {
              if (this.items[n * this.span + i]) {
                Column() {
                  BookTile({vm: this.vm, book: this.items[n * this.span + i], row: this.list,
                    rank: this.ranking ? (this.items[n * this.span + i].rank || n * this.span + i + 1) : 0})
                }.layoutWeight(1)
              } else {
                Blank().layoutWeight(1)
              }
            }, (i: number) => String(i))
          }.width('100%').alignItems(VerticalAlign.Top)
        }
      }, (n: number) => this.rows.generation + '-' + n)
      ListItem() { this.footer() }
      ListItem() { Row().height(this.vm.wide ? 24 : 88) }
    }.width('100%').height('100%').cachedCount(this.cacheRows).scrollBar(BarState.Off)
    .padding({left: this.vm.wide ? 26 : 18, right: this.vm.wide ? 26 : 18})
    .onAreaChange((_, area) => {
      const w = Number(area.width)
      if (w > 0 && Math.abs(w - this.measured) > 1) this.layout(w)
    })
    .onScrollIndex((start:number,end:number) => {
      if (!this.browse || this.vm.incognito || this.vm.shelf.settings.autoPage === false || !this.items.length) return
      const first=Math.max(0,start-1)*this.span
      const last=Math.min(end*this.span,this.items.length)-1
      if (first>last) return
      const reverse=first<this.previous
      this.previous=first
      const plan=ahead(first,last,this.items.length,reverse)
      this.cacheRows=Math.max(2,Math.ceil(plan.indices.length/this.span))
      if (!reverse && first>0 && plan.more) this.more()
    })
    .onReachEnd(() => this.more())
  }
}
