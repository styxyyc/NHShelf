import { languages } from '../net/Codec'
import { Feed } from '../net/Catalog'
import { Book, Tag, details, TAG_TYPES, TAG_TITLES, isLocal, readableOffline, formatBytes, editRecord } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'
import { Picture, IconButton, Chip, SectionTitle, INK, CARD, MUTED, SOFT, BASE, LINE, glass } from '../ui/Elements'
import { BookTile } from '../ui/BookViews'
import { Rows, columns, cells } from '../ui/Rows'

@ComponentV2
export struct DetailPage {
  @Require @Param vm: LibraryModel
  @Local picking: boolean = false
  private pickerRows: Rows = new Rows()
  @Local allPages: boolean = false
  @Local allTags: boolean = false
  @Local span: number = 4
  @Local related: Book[] = []
  private data: Rows = new Rows()
  private scroller: Scroller = new Scroller()
  private shownId: string = ''
  @Local authors: Tag[] = []
  @Local languageTags: Tag[] = []
  @Local otherTags: Tag[] = []

  aboutToAppear(): void {
    this.loadBook()
  }

  @Monitor('vm.selected')
  loadBook(): void {
    const id = this.vm.selected.id
    const changed = id !== this.shownId
    const switching = changed && this.shownId.length > 0
    this.shownId = id
    if (changed) {
      this.allPages = false
      this.allTags = this.vm.shelf.settings.tagsExpanded
    }
    this.authors = this.vm.selected.tags.filter(t => t.type === 'artist' || t.type === 'group')
    this.languageTags = this.vm.selected.tags.filter(t => t.type === 'language' && !['translated','translation'].includes(t.name))
    this.otherTags = this.vm.selected.tags.filter(t => !['artist','group','language'].includes(t.type))
    this.span = columns(this.vm.width - 36, 98, 3, 12)
    this.setRows()
    const tags = new Set<number>(this.vm.selected.tagIds)
    this.related = Object.values(this.vm.shelf.titles).filter((book: Book) => book.id !== id && !book.missing &&
      book.tagIds.some((value: number) => tags.has(value))).slice(0, 12)
    // 收起预览时懒加载行数为零，但封面始终是第一项。只在换书时回到顶部。
    if (switching) {
      try { this.scroller.scrollToIndex(0, false) } catch (_) {}
    }
  }

  @Monitor('vm.selectedPages', 'allPages', 'span')
  setRows(): void {
    const count = Math.ceil(this.vm.selectedPages.length / this.span)
    this.data.set(this.allPages ? count : 0)
    this.pickerRows.set(count)
  }

  private titleFor(book: Book): string {
    const record = this.vm.record(book)
    if (book.cloud) return '从云端读取'
    if (this.vm.incognito || !this.vm.shelf.settings.history) return '无痕阅读'
    if (record.completedRun) return '重新阅读'
    return record.page ? '继续阅读' : '阅读'
  }

  private findTag(tag: Tag): void {
    if (tag.id > 0) {
      this.vm.web.openFeed(new Feed('tagged','',tag.id,0,tag.name))
      return
    }
    this.vm.tab(2)
    this.vm.chooseSection(3)
    this.vm.filter = tag.name
    this.vm.update()
  }

  @Builder
  menu() {
    Menu() {
      MenuItem({ content: '从这本开始探索' })
        .onClick(() => this.vm.explore.select(2,this.vm.selected,this.vm.web.related))
      MenuItem({ content: '加入或移出书单' }).onClick(() => this.vm.openLists(this.vm.selected))
      MenuItem({ content: '从第一页开始' }).onClick(() => this.vm.read(this.vm.selected, 1))
      MenuItem({ content: '无痕阅读' }).onClick(() => this.vm.read(this.vm.selected, 0, false, true))
      MenuItem({ content: this.vm.record(this.vm.selected).laterAt ? '移出待读' : '加入待读' })
        .onClick(() => this.vm.toggleLater(this.vm.selected))
      MenuItem({ content: this.vm.record(this.vm.selected).finishedAt ? '撤销完读' : '标为读完' })
        .onClick(() => this.vm.markRead(this.vm.selected))
      if (this.vm.record(this.vm.selected).coverPage > 0) {
        MenuItem({ content: '还原封面' }).onClick(() => {
          editRecord(this.vm.shelf, this.vm.selected).coverPage = 0
          this.vm.memoryGeneration++
          this.vm.persist()
        })
      }
      if (this.vm.selected.mount) {
        MenuItem({content:'管理挂载位置'}).onClick(() => this.vm.navigate('volumes'))
      }
      if (readableOffline(this.vm.selected)) {
        MenuItem({ content: '导出 CBZ' }).onClick(() => { this.vm.exportBook(this.vm.selected) })
        MenuItem({ content: '移除本机副本' }).contentFontColor('#E52D4D')
          .onClick(() => { this.vm.removeCopy(this.vm.selected).catch(() => {}) })
      }
    }
  }

  @Builder
  topBar() {
    Row() {
      IconButton({icon: $r('sys.symbol.chevron_left'), label: '返回', bg: CARD, glassy: true,
        action: () => { this.vm.back() }})
      Blank()
      if (this.vm.selected.mount || this.vm.selected.bytes) {
        Text(this.vm.selected.cloud ? '云端 · 按需读取' : this.vm.selected.mount ? '只读挂载' : formatBytes(this.vm.selected.bytes))
          .fontColor(MUTED).fontSize(12).margin({right: 14})
      }
      Button({type: ButtonType.Circle}) {
        Row({space:3}) {
          Circle().width(4).height(4).fill(INK)
          Circle().width(4).height(4).fill(INK)
          Circle().width(4).height(4).fill(INK)
        }
      }.width(44).height(44).backgroundColor(CARD).border({width:0.6,color:LINE}).systemMaterial(glass(false, true))
        .accessibilityText('更多操作').bindMenu(this.menu)
    }.width('100%').height(60).padding({left: 16, right: 16})
  }

  private posterWidth(): number {
    if (!this.vm.wide) return Math.min(this.vm.width * 0.48, 212)
    return Math.min(248, this.vm.width * 0.29, Math.max(130, (this.vm.height - 120) * 0.72))
  }

  // 直接观察 selected，换书或异步补全后，封面、标签和按钮始终指向同一作品。
  @Builder
  poster() {
    Stack() {
      Picture({vm:this.vm, book:this.vm.selected})
    }.width(this.posterWidth()).aspectRatio(0.72).borderRadius(12).clip(true)
      .shadow({radius:14, color:'#30000000', offsetY:7})
      .accessibilityText('预览封面，' + this.vm.selected.title).onClick(() => this.vm.read(this.vm.selected, 1, true))
  }

  @Builder
  actions() {
    Column({space: 7}) {
      Text(this.vm.selected.title).fontSize(21).lineHeight(27).fontColor(INK).fontWeight(FontWeight.Bold)
        .width('100%').maxLines(3).textOverflow({overflow:TextOverflow.Ellipsis})
        .textAlign(this.vm.wide ? TextAlign.Start : TextAlign.Center).copyOption(CopyOptions.LocalDevice)
      Text(details(this.vm.selected)).fontColor(MUTED).fontSize(15).maxLines(2).textOverflow({overflow:TextOverflow.Ellipsis})
      Row({space: 10}) {
        Button({type: ButtonType.Capsule}) {
          Row({space: 7}) {
            SymbolGlyph($r('sys.symbol.book_open_fill')).fontColor([Color.White]).fontSize(19)
            Text(this.titleFor(this.vm.selected)).fontSize(16).maxLines(1).minFontSize(13).maxFontSize(16).fontColor(Color.White).fontWeight(FontWeight.Bold)
          }
        }.height(54).layoutWeight(1).padding({left:6,right:6}).backgroundColor(this.vm.primaryFill).id('detail-read').onClick(() => this.vm.read(this.vm.selected))
        IconButton({icon: this.vm.record(this.vm.selected).favorite ? $r('sys.symbol.heart_fill') : $r('sys.symbol.heart'),
          color: this.vm.record(this.vm.selected).favorite ? this.vm.accent : INK, bg: CARD, glassy:true, diameter: 50,
          label: this.vm.record(this.vm.selected).favorite ? '取消收藏' : '收藏', action: () => this.vm.toggleFavorite(this.vm.selected)})
        if (!isLocal(this.vm.selected) && !this.vm.selected.downloaded) {
          IconButton({icon: this.vm.downloads.queued(this.vm.selected.id) ? $r('sys.symbol.arrow_down_circle') :
            $r('sys.symbol.arrow_down_to_line'),label:'下载漫画',bg:CARD,glassy:true,diameter:50,
            action: () => this.vm.downloads.queue(this.vm.selected)})
        } else if (readableOffline(this.vm.selected)) {
          IconButton({icon: $r('sys.symbol.share'), label: '导出副本', bg: CARD, glassy:true, diameter: 50,
            action: () => { this.vm.exportBook(this.vm.selected) }})
        }
      }.width('100%').margin({top:this.vm.wide ? 13 : 1})
      if (!this.vm.incognito && this.vm.shelf.settings.history && this.vm.record(this.vm.selected).page > 0) {
        Text('上次读到第 ' + this.vm.record(this.vm.selected).page + ' 页' + (this.vm.record(this.vm.selected).finishedAt ? '   ·   已读完' : ''))
          .fontColor(MUTED).fontSize(13)
      }
    }.width('100%').alignItems(this.vm.wide ? HorizontalAlign.Start : HorizontalAlign.Center)
  }

  @Builder
  cover() {
    if (this.vm.wide) {
      Row({space:34}) {
        this.poster()
        Column({space:18}) {
          this.actions()
          if (this.vm.height >= 510) { this.metadata() }
        }.layoutWeight(1).constraintSize({maxWidth:490})
      }.width('100%').constraintSize({maxWidth:780}).justifyContent(FlexAlign.Center)
        .padding({top:14,bottom:24})
    } else {
      Column({space:16}) {
        this.poster()
        this.actions()
      }.width('100%').constraintSize({maxWidth:460}).padding({top:8,bottom:18})
    }
  }

  private tagText(tag: Tag): string {
    if (tag.type !== 'language') return tag.name
    const b = new Book()
    b.tags = [tag]
    return languages(b)[0] ?? tag.name
  }

  private groupTags(kind: string): Tag[] {
    if (kind === 'author') return this.authors
    if (kind === 'reading-language') return this.languageTags
    return this.otherTags.filter(t => t.type === kind)
  }

  @Builder
  tagLine(label: string, kind: string) {
    if (this.groupTags(kind).length) {
      Row({space:12}) {
        Text(label).fontSize(14).fontColor(MUTED).width(58).margin({top:7})
        Flex({wrap:FlexWrap.Wrap}) {
          ForEach(this.groupTags(kind).slice(0,160),(tag:Tag) => {
            Button(this.tagText(tag)).fontSize(14).fontColor(INK).fontWeight(FontWeight.Medium)
              .constraintSize({maxWidth:'100%'}).padding({left:12,right:12}).height(33)
              .backgroundColor(SOFT).margin({right:7,bottom:7}).onClick(() => this.findTag(tag))
          }, (t:Tag) => t.type + '-' + t.id + '-' + t.name)
        }.layoutWeight(1)
      }.alignItems(VerticalAlign.Top).width('100%')
    }
  }

  @Builder
  metadata() {
    Column({space: 7}) {
      if (this.vm.selected.original && this.vm.selected.original !== this.vm.selected.title) {
        Text(this.vm.selected.original).fontSize(13).fontColor(MUTED).copyOption(CopyOptions.LocalDevice)
      }
      if (!isLocal(this.vm.selected)) {
        Text('#' + this.vm.selected.id + (this.vm.selected.hasFavoriteCount ? '   ·   ' + this.vm.selected.favorites + ' 人收藏' : '') +
          (this.vm.selected.upload ? '   ·   ' + new Date(this.vm.selected.upload).toLocaleDateString() : ''))
          .fontSize(13).fontColor(MUTED).copyOption(CopyOptions.LocalDevice)
        if (this.vm.selected.scanlator) { Text('汉化 / 翻译  ' + this.vm.selected.scanlator).fontSize(13).fontColor(MUTED) }
      }
      this.tagLine('作者','author')
      this.tagLine('语言','reading-language')
      if (this.otherTags.length) {
        Button({type:ButtonType.Normal}) {
          Row({space:8}) {
            Text('其他标签').fontColor(MUTED).fontSize(14).fontWeight(FontWeight.Medium)
            Text(String(this.otherTags.length)).fontColor(MUTED).fontSize(14)
            Blank()
            SymbolGlyph(this.allTags ? $r('sys.symbol.chevron_down') : $r('sys.symbol.chevron_right'))
              .fontColor([INK]).fontSize(14)
          }.width('100%')
        }.width('100%').height(36).padding(0).backgroundColor(Color.Transparent)
          .accessibilityText(this.allTags ? '收起其他标签' : '展开其他标签').onClick(() => { this.allTags = !this.allTags })
        if (this.allTags) {
          ForEach(TAG_TYPES,(type:string,n:number) => {
            this.tagLine(TAG_TITLES[n],type)
          }, (type:string) => type)
        }
      }
      if (!this.vm.incognito && this.vm.record(this.vm.selected).marks.length > 0) {
        SectionTitle({text: '书签'})
        Scroll() {
          Row({space: 8}) {
            ForEach(this.vm.record(this.vm.selected).marks, (n: number) => {
              Chip({ text: '第 ' + n + ' 页', symbol: $r('sys.symbol.bookmark_fill'),
                action: () => { this.vm.read(this.vm.selected, n, true) }})
            }, (n:number) => n.toString())
          }
        }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%').align(Alignment.Start)
      }
    }.width('100%').alignItems(HorizontalAlign.Start)
  }

  @Builder
  info() {
    Column({space: 7}) {
      if (!this.vm.wide || this.vm.height < 510) { this.metadata() }
      if (this.vm.web.detailLoading) {
        Row({space: 10}) {
          LoadingProgress().height(20).width(20).color(this.vm.accent)
          Text('载入详情').fontColor(MUTED).fontSize(14)
        }.height(40)
      } else if (this.vm.web.detailError) {
        Row({space: 12}) {
          Text(this.vm.web.detailError).fontSize(14).fontColor(MUTED).layoutWeight(1)
          Chip({text:'重试',action: () => { this.vm.web.detailsFor(this.vm.selected,true) }})
        }.width('100%')
      }
      if (this.vm.selectedPages.length) {
        SectionTitle({text: '预览', tint: this.vm.accent, openTitle: () => { this.picking = true },
          more:this.vm.selectedPages.length > 1 ? (this.allPages ? '收起' : '展开全部') : '',
          action: () => { this.allPages = !this.allPages }})
        if (!this.allPages) {
          List({space:10}) {
            ForEach(cells(Math.min(12, this.vm.selectedPages.length)), (i:number) => {
              ListItem() { this.single(i) }.width(92)
            }, (i:number) => this.vm.selected.id + '-' + i)
          }.width('100%').height(129).listDirection(Axis.Horizontal).scrollBar(BarState.Off)
        }
      }
    }.width('100%').alignItems(HorizontalAlign.Start)
  }

  @Builder
  single(index: number) {
    Stack({alignContent: Alignment.BottomStart}) {
      Picture({vm: this.vm, book: this.vm.selected, page: this.vm.selectedPages[index]})
      Text(String(index + 1)).fontSize(11).fontWeight(FontWeight.Medium).fontColor(Color.White)
        .padding({left: 6, right: 6, top: 2, bottom: 2}).borderRadius(6).margin(5)
        .backgroundColor(!this.vm.incognito && this.vm.record(this.vm.selected).page === index + 1 ? this.vm.accent : '#92000000')
    }.width('100%').aspectRatio(0.72).borderRadius(9).clip(true)
    .accessibilityGroup(true).accessibilityText('临时预览第 ' + (index + 1) + ' 页')
      .id('preview-' + (index + 1)).onClick(() => {
        this.picking = false
        this.vm.read(this.vm.selected, index + 1, true)
      })
  }

  @Builder
  pagePicker() {
    Column({space:12}) {
      Text('选择试读页').fontSize(20).fontWeight(FontWeight.Bold).fontColor(INK)
      Text(this.vm.selected.title + ' · ' + this.vm.selectedPages.length + ' 页').maxLines(1).fontSize(14).fontColor(MUTED)
      List({space:10}) {
        LazyForEach(this.pickerRows, (n: number) => {
          ListItem() {
            Row({space: 10}) {
              ForEach(cells(this.span), (i: number) => {
                if (this.vm.selectedPages[n * this.span + i]) {
                  Column() { this.single(n * this.span + i) }.layoutWeight(1)
                } else {
                  Blank().layoutWeight(1)
                }
              }, (i: number) => String(i))
            }.width('100%')
          }
        }, (row:number) => this.pickerRows.generation + ':' + row)
      }.layoutWeight(1).width('100%')
    }.padding({top:26,left:16,right:16,bottom:16}).width('100%').height('100%')
  }

  @Builder
  contentList() {
    List({space: 10, scroller: this.scroller}) {
      ListItem() {
        Column() {
          this.cover()
          this.info()
        }.width('100%')
      }
      LazyForEach(this.data, (n: number) => {
        ListItem() {
          Row({space: 10}) {
            ForEach(cells(this.span), (i: number) => {
              if (this.vm.selectedPages[n * this.span + i]) {
                Column() { this.single(n * this.span + i) }.layoutWeight(1)
              } else {
                Blank().layoutWeight(1)
              }
            }, (i: number) => String(i))
          }.width('100%')
        }
      }, (row:number) => this.data.generation + ':' + row)
      if (this.vm.web.related.length || this.related.length) {
        ListItem() {
          Column() {
            SectionTitle({text:'相关作品'})
            Scroll() {
              Row({space: 12}) {
                ForEach(this.vm.web.related.length ? this.vm.web.related : this.related, (b: Book) => {
                  Column() { BookTile({vm:this.vm, book:b, compact:true}) }.width(124)
                }, (b: Book) => b.id)
              }.alignItems(VerticalAlign.Top)
            }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).width('100%').align(Alignment.Start)
          }.width('100%').margin({top: 8})
        }
      }
      ListItem() { Row().height(26) }
    }.width('100%').height('100%').padding({left: 18, right: 18}).cachedCount(1)
    .scrollBar(BarState.Off).onAreaChange((_, area) => {
      const width = Number(area.width)
      if (width > 30) this.span = columns(width - 36, 98, 3, 12)
    })
  }

  build() {
    Column() {
      this.topBar()
      Column() { this.contentList() }.width('100%').constraintSize({maxWidth:1240}).layoutWeight(1)
    }.width('100%').height('100%').backgroundColor(BASE)
      .bindSheet($$this.picking,this.pagePicker(),{height:SheetSize.LARGE,showClose:true,dragBar:true,backgroundColor:BASE})
  }
}
