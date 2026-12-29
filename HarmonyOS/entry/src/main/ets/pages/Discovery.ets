import { LibraryModel } from '../state/LibraryModel'
import { FeedState, TagState } from '../state/FeedState'
import { Follow, Book, Tag, CHART_LABELS, TAG_TITLES, TAG_TYPES } from '../core/Models'
import { Feed } from '../net/Catalog'
import { Picture, IconButton, Chip, SectionTitle, BarTitle, Note, INK, CARD, MUTED, SOFT, BASE, LINE, glass } from '../ui/Elements'
import { BookGrid, ContinueStrip } from '../ui/BookViews'

const FILTERS: string[] = ['不限','中文','日文','英文','无字']
const IDS: number[] = [0,29963,6346,12227,165194]
const DIRECTORY: number[] = [6,0,1,2,3,4,5]

@ComponentV2
export struct Discovery {
  @Require @Param vm: LibraryModel
  @Require @Param stream: FeedState
  @Param home: boolean = true
  @Local query: string = ''
  @Local pulling: boolean = false
  @Local hints: string[] = []

  private suggest(text:string): void {
    this.query = text
    const q = text.trim().toLowerCase()
    const matches = new Set<string>()
    if (q && !this.vm.incognito) {
      const shelf = this.vm.shelf
      if (shelf.settings.rememberSearch) {
        for (const term of shelf.searches) {
          if (term.toLowerCase().includes(q) && term !== text) matches.add(term)
        }
      }
      if (/^[1-9][0-9]{0,10}$/.test(q)) matches.add('#'+q)
      for (const b of this.vm.web.latest.items.slice(0,100)) {
        if (matches.size >= 6) break
        if (b.title.toLowerCase().includes(q) && b.title.length <= 512) matches.add(b.title)
        for (const tag of b.tags) {
          if (tag.name.toLowerCase().includes(q)) matches.add(tag.type + ':"' + tag.name + '"')
        }
      }
    }
    this.hints = Array.from(matches).slice(0,6)
  }

  private submit(text:string): void {
    this.hints = []
    this.query = text
    this.vm.web.search(text)
  }

  private hasNew(f:Follow): boolean {
    return f.tag > 0 && this.stream.items.some(b => b.upload > f.seen && b.tagIds.includes(f.tag))
  }

  private visit(f:Follow): void {
    if (f.tag) this.vm.web.openFeed(new Feed('tagged','',f.tag,0,f.name))
    else this.vm.web.openFeed(new Feed('search',f.name))
  }

  aboutToAppear(): void {
    this.query = this.stream.feed.query
  }

  @Monitor('stream.items')
  markSeen(): void {
    if (this.home || this.vm.incognito || !this.stream.items.length || this.stream.feed.kind !== 'tagged') return
    const f = this.vm.shelf.follows?.find(item => item.tag === this.stream.feed.tag)
    if (f) {
      const latest = this.stream.items.reduce((t:number,b:Book) => Math.max(t,b.upload),f.seen)
      if (latest > f.seen) { f.seen = latest; this.vm.persist(false) }
    }
  }

  @Monitor('stream.feed')
  resetPhrase(): void {
    this.query = this.stream.feed.query
  }

  private title(): string {
    if (this.home) return '发现'
    if (this.stream.feed.kind === 'chart') return '排行榜'
    if (this.stream.feed.kind === 'search') return '搜索'
    return this.stream.feed.name || '作品'
  }

  private async pull(): Promise<void> {
    try {
      await this.stream.fetch(true)
    } finally {
      this.pulling = false
    }
  }

  private openSearch(): void {
    this.vm.web.openFeed(new Feed('search'))
  }

  @Builder
  filterMenu() {
    Menu() {
      ForEach(FILTERS,(v:string,n:number) => {
        MenuItem({content: n === 0 ? '全部语言' : v})
          .selected(n === 0 ? !this.stream.filter : this.stream.filter === v)
          .onClick(() => this.stream.applyFilter(n === 0 ? '' : v))
      },(s:string) => s)
      MenuItem({content: '屏蔽与偏好'}).onClick(() => this.vm.navigate('filters'))
    }
  }

  @LocalBuilder
  controls() {
    if (this.stream.feed.kind !== 'search') {
      IconButton({icon:$r('sys.symbol.magnifyingglass'),label:'搜索',glyphSize:20,bg:SOFT,glassy:true,
        action: () => this.openSearch()})
    }
    if (this.stream.feed.kind !== 'chart') {
      Button({type:ButtonType.Circle}) {
        Image($r('app.media.filter_lines')).width(22).height(22)
          .fillColor(this.stream.filter ? this.vm.accent : INK).draggable(false)
      }.backgroundColor(SOFT).width(44).height(44).systemMaterial(glass(false,true))
        .accessibilityText('筛选语言').bindMenu(this.filterMenu)
    }
  }

  @Builder
  homeBar() {
    Stack() {
      if (!this.vm.topTabs) {
        Text('发现').fontSize(16).fontWeight(FontWeight.Bold).fontColor(INK)
      }
      Row({space:10}) {
        Row({space:3}) {
          IconButton({icon:$r('sys.symbol.label'),label:'分类标签',glyphSize:22,
            action: () => this.vm.web.directory()})
          IconButton({icon:$r('sys.symbol.star_trophy_fill'),label:'排行榜',glyphSize:21,color:this.vm.accent,
            action: () => this.vm.web.openFeed(new Feed('chart'))})
        }.height(44).borderRadius(22).backgroundColor(CARD).border({width:0.6,color:LINE}).systemMaterial(glass())
        Blank()
        Row({space:3}) {
          Button({type:ButtonType.Circle}) {
            Image($r('app.media.filter_lines')).width(21).height(21)
              .fillColor(this.stream.filter ? this.vm.accent : INK).draggable(false)
          }.backgroundColor(Color.Transparent).width(44).height(44)
            .accessibilityText('筛选语言').bindMenu(this.filterMenu)
          IconButton({icon:$r('sys.symbol.magnifyingglass'),label:'搜索',glyphSize:20,
            action: () => this.openSearch()})
        }.height(44).borderRadius(22).backgroundColor(CARD).border({width:0.6,color:LINE}).systemMaterial(glass())
      }.width('100%')
    }.padding({left:this.vm.wide ? 26 : 18,right:this.vm.wide ? 26 : 18})
      .width('100%').height(this.vm.wide ? 76 : 64)
  }

  private selectFeed(kind: string): void {
    if (!this.vm.web.ready) {
      this.vm.web.connectService()
      if (!this.vm.web.ready) return
    }
    const source = this.vm.web.latest
    if (source.feed.kind === kind && !source.failed) return
    source.reset(new Feed(kind))
    source.fetch()
  }

  @Builder
  segment(kind:string, label:string) {
    Button({type:ButtonType.Capsule}) {
      Text(label).fontSize(14).fontColor(INK).fontWeight(this.stream.feed.kind === kind ? FontWeight.Bold : FontWeight.Medium)
    }.padding(0).height(32).layoutWeight(1)
      .backgroundColor(this.stream.feed.kind === kind ? CARD : Color.Transparent)
      .accessibilityText(label).accessibilitySelected(this.stream.feed.kind === kind)
      .onClick(() => this.selectFeed(kind))
  }

  @Builder
  charts() {
    Row({space: 6}) {
      ForEach(CHART_LABELS,(label:string,i:number) => {
        Button(label).layoutWeight(1).height(38).fontWeight(this.stream.feed.sort === i ? FontWeight.Bold : FontWeight.Normal)
          .backgroundColor(this.stream.feed.sort === i ? CARD : Color.Transparent)
          .fontColor(this.stream.feed.sort === i ? this.vm.accent : MUTED).fontSize(15)
          .onClick(() => this.vm.web.resetFeed(new Feed('chart','',this.stream.feed.tag,i)))
      },(s:string) => s)
    }.padding(4).borderRadius(26).backgroundColor(SOFT).width('100%').margin({bottom:10})
    Scroll() {
      Row({space: 8}) {
        ForEach(FILTERS,(label:string,i:number) => {
          Chip({text:label,active:this.stream.feed.tag === IDS[i],color:this.vm.accent,
            action: () => this.vm.web.resetFeed(new Feed('chart','',IDS[i],this.stream.feed.sort))})
        },(s:string) => s)
      }
    }.width('100%').scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).align(Alignment.Start)
  }

  @Builder
  history() {
    if (this.vm.shelf.searches.length && !this.vm.incognito && this.vm.shelf.settings.rememberSearch) {
      SectionTitle({text:'最近搜索',more:'清除',action: () => {
        this.vm.shelf.searches = []
        this.vm.persist(false)
      }})
      Flex({wrap:FlexWrap.Wrap}) {
        ForEach(this.vm.shelf.searches,(s:string) => {
          Column() {
            Chip({ text:s, action: () => { this.query = s; this.vm.web.search(s) } })
          }.constraintSize({maxWidth:240}).margin({right:8,bottom:10})
        },(s:string) => s)
      }.width('100%')
    }
    Row({space:8}) {
      Chip({text:'分类标签',symbol:$r('sys.symbol.label'),action: () => this.vm.web.directory()})
      Chip({text:'排行榜',symbol:$r('sys.symbol.star_trophy'),action: () => this.vm.web.openFeed(new Feed('chart'))})
    }.width('100%').margin({top:8})
    Text('支持原站搜索语法，也可以输入 # 加作品编号直接打开。')
      .fontSize(13).fontColor(MUTED).lineHeight(20).margin({top:16})
  }

  @Builder
  layoutButton() {
    Button({type:ButtonType.Normal}) {
      if (this.vm.shelf.settings.list) {
        SymbolGlyph($r('sys.symbol.list_bullet')).fontSize(18).fontColor([MUTED])
      } else {
        Image($r('app.media.tile_density')).width(19).height(19).fillColor(MUTED).draggable(false)
      }
    }.width(40).height(40).padding(0).backgroundColor(Color.Transparent).borderRadius(12)
      .accessibilityText(this.vm.shelf.settings.list ? '切换为网格' : '切换为列表').onClick(() => {
        this.vm.shelf.settings.list = !this.vm.shelf.settings.list
        this.vm.persist(false)
      })
  }

  @LocalBuilder
  intro() {
    Column() {
      if (this.home) {
        ContinueStrip({vm:this.vm})
        if (!this.vm.incognito && this.vm.shelf.follows?.length) {
          Scroll() {
            Row({space:8}) {
              Text('关注').fontSize(14).fontWeight(FontWeight.Bold).fontColor(MUTED)
              ForEach(this.vm.shelf.follows ?? [],(f:Follow) => {
                Chip({text:(this.hasNew(f) ? '新 · ' : '') + f.name.slice(0,26),active:this.hasNew(f),
                  color:this.vm.accent, action:() => this.visit(f)})
              },(f:Follow) => f.tag + '-' + f.name + '-' + this.stream.version + '-' + f.seen)
            }
          }.width('100%').align(Alignment.Start).scrollable(ScrollDirection.Horizontal)
            .scrollBar(BarState.Off).margin({bottom:10})
        }
        Row({space:12}) {
          Row({space:2}) {
            this.segment('latest','最新上架')
            this.segment('popular','今日热门')
          }.padding(3).borderRadius(21).backgroundColor(SOFT).width(Math.min(350,this.vm.width - 90))
          Blank()
          this.layoutButton()
        }.width('100%').height(44).margin({bottom:-4})
      } else if (this.stream.feed.kind === 'search' && !this.stream.feed.query) {
        this.history()
      } else if (this.stream.feed.kind === 'chart') {
        this.charts()
      } else {
        Row() {
          Text(this.stream.total ? this.stream.total + ' 部作品' : '作品').fontSize(17).fontColor(INK)
            .fontWeight(FontWeight.Medium).layoutWeight(1)
          this.layoutButton()
        }.width('100%')
      }
      if (this.stream.filter) {
        Chip({text:this.stream.filter + '  ×',active:true,color:this.vm.accent,
          action: () => this.stream.applyFilter('')})
      }
    }.width('100%').alignItems(HorizontalAlign.Start)
  }

  @LocalBuilder
  tail() {
    if (this.stream.loading) {
      Row({space:10}) {
        LoadingProgress().color(this.vm.accent).width(25).height(25)
        Text(this.vm.web.remaining > 0 ? '等待 ' + this.vm.web.remaining + ' 秒' : '正在加载')
          .fontColor(MUTED).fontSize(14)
      }.width('100%').height(80).justifyContent(FlexAlign.Center)
    } else if (this.stream.failed) {
      Column() {
        Note({text:'暂时未能加载',hint:this.stream.failed,icon:$r('sys.symbol.cloud'),
          button:this.home && !this.vm.web.ready ? '连接网站' : '重试',tint:this.vm.accent,action: () => {
            if (this.home && !this.vm.web.ready) this.vm.web.connectService()
            else this.stream.fetch(this.stream.page === 0)
          }})
        if (this.home) {
          Chip({text:'打开本机书架',symbol:$r('sys.symbol.bookshelf'),action: () => {
            this.vm.tab(2)
            this.vm.chooseSection(3)
          }})
        }
      }.width('100%')
    } else if (this.stream.page < this.stream.pages) {
      Button('加载下一页').fontColor(this.vm.accent).backgroundColor(SOFT).width('100%')
        .onClick(() => { this.stream.fetch() })
    } else if (!this.stream.items.length && this.stream.page > 0) {
      Note({text:'没有符合条件的作品',icon:$r('sys.symbol.magnifyingglass'),tint:this.vm.accent})
    } else if (this.stream.items.length) {
      Text('已显示 ' + this.stream.items.length + ' 部作品').fontSize(13).fontColor(MUTED)
        .width('100%').textAlign(TextAlign.Center).height(44)
    }
  }

  build() {
    Column() {
      if (this.home) {
        this.homeBar()
      } else {
        BarTitle({vm:this.vm,title:this.title(),back:true,controls:this.controls})
      }
      if (!this.home && this.stream.feed.kind === 'search') {
        Row({space: 6}) {
          Search({value:this.query,placeholder:'作品、标签或 #编号'}).layoutWeight(1).backgroundColor(SOFT).height(44)
            .maxLength(512).onChange((text:string) => this.suggest(text))
            .onSubmit((text:string) => this.submit(text))
          Button('搜索').fontSize(15).backgroundColor(this.vm.accent).fontColor(Color.White).height(42)
            .onClick(() => this.submit(this.query))
        }.width('100%').padding({left:16,right:16,bottom:12})
      }
      if (this.hints.length && !this.vm.incognito && this.stream.feed.kind === 'search') {
        Scroll() {
          Row({space:8}) {
            ForEach(this.hints,(s:string) => {
              Chip({text:s.slice(0,36),action:() => this.submit(s)})
            },(s:string) => s)
          }.padding({left:16,right:16})
        }.width('100%').align(Alignment.Start).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).margin({bottom:10})
      }
      if (!this.vm.incognito && (this.stream.feed.kind === 'tagged' ||
        (this.stream.feed.kind === 'search' && this.stream.feed.query.length > 0))) {
        Row() {
          Text(this.stream.feed.kind === 'tagged' ? '作者与标签' : '搜索组合').fontSize(13).fontColor(MUTED)
          Blank()
          Button(this.vm.followed(this.stream.feed.tag,this.stream.feed.name || this.stream.feed.query) ? '取消关注' : '＋ 关注')
            .height(34).fontSize(14).backgroundColor(SOFT).fontColor(this.vm.accent)
            .onClick(() => this.vm.toggleFollow(this.stream.feed.tag,this.stream.feed.name || this.stream.feed.query))
        }.width('100%').padding({left:18,right:16,bottom:8})
      }
      Refresh({refreshing:!!this.pulling}) {
        BookGrid({vm:this.vm,items:this.stream.items,list:this.vm.shelf.settings.list,
          marker:String(this.stream.version) + this.stream.filter,density:this.vm.shelf.settings.density,
          ranking:this.stream.feed.kind === 'chart',header:this.intro,footer:this.tail,
          browse:true, more: () => {
            if (this.vm.shelf.settings.autoPage !== false && this.stream.page && !this.stream.failed && this.stream.items.length) this.stream.fetch()
          }})
      }.layoutWeight(1).width('100%').onRefreshing(() => {
        this.pulling = true
        this.pull()
      })
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}

@ComponentV2
export struct DirectoryPage {
  @Require @Param vm: LibraryModel
  @Require @Param directory: TagState

  private show(items: Tag[], query: string): Tag[] {
    const phrase = query.trim().toLowerCase()
    return phrase ? items.filter((t:Tag) => t.name.toLowerCase().includes(phrase)) : items
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'分类标签',back:true})
      Scroll() {
        Row({space:7}) {
          ForEach(DIRECTORY,(i:number) => {
            Chip({text:TAG_TITLES[i],color:this.vm.accent,active:this.directory.group === i,
              action: () => this.vm.web.directory(i)})
          },(i:number) => String(i))
        }.padding({left:16,right:16})
      }.width('100%').align(Alignment.Start).scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
      Row() {
        Search({value:this.directory.filter,placeholder:'筛选本页标签'}).backgroundColor(SOFT)
          .onChange((s:string) => { this.directory.filter = s }).height(42)
      }.width('100%').padding({left:16,top:12,right:16,bottom:12})
      if (this.directory.loading) {
        Column() {
          LoadingProgress().width(34).height(34).color(this.vm.accent)
        }.layoutWeight(1).justifyContent(FlexAlign.Center)
      } else if (this.directory.failed) {
        Column() {
          Note({text:'标签暂时不可用',hint:this.directory.failed,button:'重试',tint:this.vm.accent,
            action: () => this.vm.web.directory(this.directory.group,this.directory.page || 1)})
        }.layoutWeight(1)
      } else {
        List({space:8}) {
          ForEach(this.show(this.directory.items,this.directory.filter),(item:Tag) => {
            ListItem() {
              Row({space:10}) {
                SymbolGlyph($r('sys.symbol.label')).fontColor([this.vm.accent]).fontSize(17)
                Text(item.name).fontSize(15).fontColor(INK).layoutWeight(1).maxLines(2)
                if (item.count) { Text(String(item.count)).fontSize(12).fontColor(MUTED) }
                SymbolGlyph($r('sys.symbol.chevron_right')).fontColor([MUTED]).fontSize(13)
              }.width('100%').height(58).padding({left:16,right:16}).backgroundColor(CARD).borderRadius(16)
                .onClick(() => this.vm.web.openFeed(new Feed('tagged','',item.id,0,item.name)))
            }
          },(tag:Tag) => String(tag.id))
        }.lanes({minLength:280,maxLength:600},10).padding({left:16,right:16}).width('100%').layoutWeight(1)
      }
      Row({space:14}) {
        Button('上一页').enabled(this.directory.page > 1 && !this.directory.loading).fontColor(INK).backgroundColor(SOFT)
          .onClick(() => this.vm.web.directory(this.directory.group,this.directory.page - 1))
        Text(this.directory.page + ' / ' + this.directory.pages).fontColor(MUTED).fontSize(14)
        Button('下一页').enabled(this.directory.page < this.directory.pages && !this.directory.loading)
          .fontColor(INK).backgroundColor(SOFT).onClick(() => this.vm.web.directory(this.directory.group,this.directory.page + 1))
      }.height(66).width('100%').justifyContent(FlexAlign.Center)
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
