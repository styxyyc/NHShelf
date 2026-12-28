import { KeyCode } from '@kit.InputKit'
import { picker } from '@kit.CoreFileKit'
import { systemShare } from '@kit.ShareKit'
import { FileSource } from '../storage/Files'
import { editRecord, ReaderOptions, boundPage } from '../core/Models'
import { ReadingSession } from '../core/Reading'
import { LibraryModel } from '../state/LibraryModel'
import { life } from '../state/Lifecycle'
import { ReadingController } from './ReadingController'
import { ReaderSettings } from './ReaderSettings'
import { PageText, stateText } from '../vision/Workflow'
import { TextPanel } from '../vision/TextPanel'
import { TranslationOptions } from '../vision/TranslationOptions'
import { LetteringView } from '../vision/LetteringView'
import { Picture, IconButton, INK, CARD, MUTED, BASE, SOFT, LINE, glass } from '../ui/Elements'
import { creditLine } from '../core/ReadBeacon'
import { roundProgress } from '../live/Ring'
import { durationText } from '../live/Presentation'
import { exportArchive } from '../storage/BookWorker'

@ComponentV2
export struct ReaderPage {
  @Require @Param vm: LibraryModel
  @Require @Param session: ReadingSession
  @Local controller: ReadingController | undefined = undefined

  aboutToAppear(): void {
    this.controller = new ReadingController(this.vm, this.session)
    this.vm.onReaderVisibility = (active: boolean) => this.controller?.visibility(active)
    this.vm.onTranslationModelChanged = () => {
      const c = this.controller
      if (c && this.vm.onScreen) c.vision.refresh(c.options)
    }
    life().memoryWarning = () => this.controller?.vision.lowMemory()
    this.vm.onReaderBack = () => this.controller?.back() ?? false
  }

  aboutToDisappear(): void {
    life().memoryWarning = undefined
    this.vm.onReaderVisibility = undefined
    this.vm.onTranslationModelChanged = undefined
    this.vm.onReaderBack = undefined
    this.controller?.finish()
  }

  build() {
    Stack() {
      if (this.controller) {
        ReaderContent({vm:this.vm, c:this.controller})
      }
    }.width('100%').height('100%').backgroundColor(Color.Black)
  }
}

@ComponentV2
struct ReaderContent {
  @Require @Param vm: LibraryModel
  @Require @Param c: ReadingController
  @Local jumpText: string = ''

  @Computed
  get status(): PageText | undefined {
    return this.c.vision.summary(this.c.current)
  }

  private compare(): void {
    const p = this.status
    if (p) this.c.openText(p.page,p.phase === 'text')
  }

  private handleKey(e: KeyEvent): boolean {
    if (e.type !== KeyType.Down || this.c.panel) return false
    if (e.keyCode === KeyCode.KEYCODE_DPAD_LEFT) this.c.step(this.c.plan.rtl ? 1 : -1)
    else if (e.keyCode === KeyCode.KEYCODE_DPAD_RIGHT) this.c.step(this.c.plan.rtl ? -1 : 1)
    else if ([KeyCode.KEYCODE_SPACE,KeyCode.KEYCODE_PAGE_DOWN,KeyCode.KEYCODE_DPAD_DOWN].includes(e.keyCode)) this.c.step(1)
    else if ([KeyCode.KEYCODE_PAGE_UP,KeyCode.KEYCODE_DPAD_UP].includes(e.keyCode)) this.c.step(-1)
    else if (e.keyCode === KeyCode.KEYCODE_MOVE_HOME) this.c.jump(1)
    else if (e.keyCode === KeyCode.KEYCODE_MOVE_END) this.c.jump(this.c.session.book.count)
    else if (e.keyCode === KeyCode.KEYCODE_B) this.vm.mark(this.c.session.book, this.c.current)
    else if (e.keyCode === KeyCode.KEYCODE_ESCAPE) this.c.back()
    else if (e.keyCode === KeyCode.KEYCODE_W && e.getModifierKeyState?.(['Ctrl'])) this.vm.closeReader()
    else return false
    return true
  }

  private tone(): string {
    return ['#08080A','#F8F8F5','#D6CDBD'][this.c.options.tone] ?? '#08080A'
  }

  @Builder
  single(n: number, strip: boolean) {
    if (this.vm.pages[n - 1]) {
      Stack() {
        Picture({vm:this.vm,book:this.c.session.book,page:this.vm.pages[n - 1],thumb:false,full:true,mode:ImageFit.Contain,
          night:this.c.vision.original ? 0 : this.c.options.nightPage ?? 0,
          crop:!strip && !!this.c.options.cropEdges && !this.c.vision.original && !this.c.vision.item(n)?.replies.size})
        if (this.c.options.showLettering !== false && !this.c.vision.original && this.c.vision.item(n)?.replies.size) {
          LetteringView({page:this.c.vision.item(n)!})
        }
      }.width('100%').height('100%')
        .accessibilityText('第 ' + n + ' 页')
    }
  }

  @Builder
  spread() {
    Stack() {
      Row() {
        ForEach(this.c.visiblePages, (n: number) => {
          Column() { this.single(n, false) }.layoutWeight(1).height('100%')
        }, (n: number) => String(n))
      }.width('100%').height(this.c.contentH)
        .scale({x:this.c.transform.scale,y:this.c.transform.scale})
        .translate({x:this.c.transform.x + this.c.animation,y:this.c.transform.y})
    }.width('100%').height('100%').clip(true)
    .gesture(GestureGroup(GestureMode.Exclusive,
      PinchGesture({fingers:2,distance:3})
        .onActionStart(() => this.c.beginGesture(true))
        .onActionUpdate((e: GestureEvent) => this.c.pinch(e)),
      PanGesture({fingers:1,direction:PanDirection.All,distance:10})
        .onActionStart(() => this.c.beginGesture(false))
        .onActionUpdate((e:GestureEvent) => this.c.drag(e))
        .onActionEnd((e:GestureEvent) => this.c.release(e))
        .onActionCancel(() => { this.c.animation = 0 }),
      LongPressGesture({repeat:false,duration:540}).onAction((e:GestureEvent) => this.c.press(e)),
      TapGesture({count:2}).onAction((e:GestureEvent) => this.c.tap(e,true)),
      TapGesture({count:1}).onAction((e:GestureEvent) => this.c.tap(e,false))
    ))
  }

  @Builder
  continuous() {
    List({scroller:this.c.scroller, initialIndex:this.c.current - 1, space:0}) {
      LazyForEach(this.c.rows, (i: number) => {
        ListItem() {
          Stack() { this.single(i + 1, true) }.width('100%').height(this.c.strip.height(i + 1,this.c.viewW))
        }
      }, (i:number) => String(i))
    }.width('100%').height('100%').cachedCount(1).scrollBar(BarState.Off)
      .edgeEffect(EdgeEffect.None).enableScrollInteraction(this.c.transform.scale <= 1.01)
      .scale({x:this.c.transform.scale,y:this.c.transform.scale})
      .translate({x:this.c.transform.x,y:this.c.transform.y})
      .onScrollIndex(() => this.c.onStrip(false))
      .onScrollStop(() => this.c.onStrip(true))
      .onReachEnd(() => this.c.onStrip(true,true))
      .onAppear(() => this.c.restoreStrip())
      .parallelGesture(GestureGroup(GestureMode.Exclusive,
        PinchGesture({fingers:2,distance:3})
          .onActionStart(() => this.c.beginGesture(true))
          .onActionUpdate((e:GestureEvent) => this.c.pinch(e)),
        PanGesture({fingers:1,direction:PanDirection.All,distance:10})
          .onActionStart(() => this.c.beginGesture(false))
          .onActionUpdate((e:GestureEvent) => this.c.drag(e)),
        LongPressGesture({duration:540}).onAction((e:GestureEvent) => this.c.press(e)),
        TapGesture({count:2}).onAction((e:GestureEvent) => this.c.tap(e,true)),
        TapGesture({count:1}).onAction((e:GestureEvent) => this.c.tap(e,false))
      ))
  }

  @Builder
  topTools() {
    Row({space: 6}) {
      IconButton({icon:$r('sys.symbol.chevron_left'),label:'退出阅读',bg:'#2CFFFFFF',color:Color.White,
        action: () => this.vm.closeReader()})
      Column({space: 4}) {
        Text(this.c.session.book.title).fontSize(16).fontWeight(FontWeight.Bold).fontColor(Color.White)
          .maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
        if (this.status) {
          Row({space:5}) {
            if (this.c.session.privateMode || this.c.preview) {
              Text(this.c.session.privateMode ? '无痕' : '预览').fontSize(12).fontColor(Color.White)
            }
            if (this.status.busy()) {
              LoadingProgress().width(13).height(13).color(Color.White)
            } else {
              SymbolGlyph($r('sys.symbol.translate')).fontSize(13).fontColor(['#F4FFFFFF'])
            }
            Text((this.c.vision.shown().length > 1 ? this.status.page + ' 页 · ' : '') + stateText(this.status))
              .fontSize(12).fontColor('#E6FFFFFF').maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
              .flexShrink(1)
            SymbolGlyph($r('sys.symbol.chevron_right')).fontSize(10).fontColor(['#D0FFFFFF'])
          }.width('100%')
        } else if (this.c.session.privateMode || this.c.preview) {
          Text(this.c.session.privateMode ? '无痕阅读' : '临时预览 · 不记录进度')
            .fontSize(12).fontColor('#E6FFFFFF')
        }
      }.margin({left:4}).alignItems(HorizontalAlign.Start).justifyContent(FlexAlign.Center)
        .constraintSize({minHeight:44}).layoutWeight(1).id('mt-compare').onClick(() => this.compare())
      if (this.c.options.showLettering !== false && this.c.vision.shown().some((x: PageText) => x.replies.size > 0)) {
        Button(this.c.vision.original ? '显示嵌字' : '看原图').fontSize(13).height(36).fontColor(Color.White)
          .padding({left:12,right:12}).backgroundColor('#34FFFFFF').id('mt-original')
          .onClick(() => { this.c.vision.original = !this.c.vision.original })
      }
      if (this.c.session.writable()) {
        IconButton({icon: this.vm.record(this.c.session.book).marks.includes(this.c.current) ?
          $r('sys.symbol.bookmark_fill') : $r('sys.symbol.bookmark'),label:'切换当前页书签',
          color: this.vm.record(this.c.session.book).marks.includes(this.c.current) ? this.vm.accent : Color.White,
          action: () => this.vm.mark(this.c.session.book,this.c.current)})
      }
      IconButton({icon:$r('sys.symbol.more_fill'),label:'本页操作',bg:'#2CFFFFFF',color:Color.White,
        action: () => { this.c.actionPage = this.c.current; this.c.panel = 'actions' }})
    }.width('100%').padding({left:14,right:14,top:10,bottom:22})
    .linearGradient({angle:180,colors:[['#ED08080B',0],['#AC09090B',0.74],['#0009090B',1]]})
  }

  @Builder
  filmstrip() {
    Row({space:4}) {
      ForEach(this.c.rails, (n:number) => {
        if (this.vm.pages[n-1]) {
          Stack() {
            Picture({vm:this.vm,book:this.c.session.book,page:this.vm.pages[n-1],dim:!this.c.visiblePages.includes(n)})
          }.width(Math.min(this.status ? 30 : 45,(this.c.viewW - 72) / Math.max(1,this.c.rails.length))).aspectRatio(0.7)
          .borderRadius(5).clip(true).border({color:this.vm.accent,width:this.c.visiblePages.includes(n) ? 2 : 0})
          .accessibilityText('跳到第 ' + n + ' 页，长按打开本页操作').onClick(() => this.c.jump(n))
          .priorityGesture(LongPressGesture({duration:540}).onAction(() => {
            this.c.actionPage = n
            this.c.panel = 'actions'
          }))
        }
      }, (n:number) => String(n))
    }.justifyContent(FlexAlign.Center).width('100%').padding({top: 6,bottom: 6})
  }

  @Builder
  bottomTools() {
    Column() {
      if (this.c.options.rail && this.c.viewH > 420) { this.filmstrip() }
      Row({space: 7}) {
        Button((this.c.slide || this.c.current) + ' / ' + this.c.session.book.count)
          .fontColor(Color.White).fontSize(13).fontWeight(FontWeight.Medium).padding({left:11,right:11})
          .backgroundColor('#24FFFFFF').height(36).accessibilityText('点按跳页，长按查看阅读进度')
          .onClick(() => {
            if (this.c.panel !== 'progress') { this.jumpText = ''; this.c.panel = 'jump' }
          })
          .priorityGesture(LongPressGesture({duration:420}).onAction(() => { this.c.panel = 'progress' }))
        if (this.c.options.progress && this.c.session.book.count > 1) {
          Slider({value:this.c.slide || this.c.current,min:1,max:this.c.session.book.count,step:1,reverse:this.c.plan.rtl})
            .trackColor('#5AFFFFFF').selectedColor(this.vm.accent).blockColor(Color.White)
            .blockSize({width:17,height:17}).layoutWeight(1).accessibilityText('阅读进度')
            .onChange((n:number, mode:SliderChangeMode) => {
              this.c.slide = Math.round(n)
              if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) this.c.jump(this.c.slide)
            })
        } else {
          Blank()
        }
        IconButton({icon:$r('sys.symbol.gearshape'),label:'阅读设置',color:Color.White,
          action: () => { this.c.panel = 'options' }})
      }.width('100%')
    }.width('100%').padding({left:14,right:14,top:16,bottom:8})
      .linearGradient({angle:180,colors:[['#0009090B',0],['#B409090B',0.24],['#ED08080B',1]]})
  }

  private copying: boolean = false

  private async copyImage(): Promise<void> {
    this.c.panel = ''
    if (this.copying) return
    this.copying = true
    const n = this.c.actionPage
    const session = this.c.session
    const active = (): boolean => this.vm.onScreen && this.vm.reader === session
    try {
      const uri = await this.vm.media.get(session.book,this.vm.pages[n - 1])
      if (!active()) return
      const local = await import('../vision/LocalCopy')
      await local.copyPicture(uri,active)
      if (active()) this.vm.toast('已将第 ' + n + ' 页原图复制到本机')
    } catch (e) {
      if (active()) this.vm.toast((e as Error).message === 'large' ? '图片过大，请保存原图到文件' : '未能复制图片，请尝试保存原图')
    } finally {
      this.copying = false
    }
  }

  private setPair(n: number): void {
    if (!this.c.session.writable()) return
    editRecord(this.vm.shelf,this.c.session.book).groupFrom = n
    this.vm.persist()
    this.c.panel = ''
    this.c.reflow()
  }

  private toggleCover(): void {
    if (!this.c.session.writable()) return
    const r = editRecord(this.vm.shelf,this.c.session.book)
    r.coverPage = r.coverPage === this.c.actionPage ? 0 : this.c.actionPage
    this.vm.prepareCover()
    this.vm.memoryGeneration++
    this.vm.persist()
    this.c.panel = ''
    this.vm.toast(r.coverPage ? '已设置封面' : '已恢复默认封面')
  }

  private async sendPage(share: boolean): Promise<void> {
    this.c.panel = ''
    if (!this.vm.context) return
    const n = this.c.actionPage
    const book = this.c.session.book
    try {
      const src = await this.vm.media.get(book,this.vm.pages[n-1])
      if (share) {
        const controller = new systemShare.ShareController(
          new systemShare.SharedData({utd: 'general.image', uri: src, title: book.title + ' · ' + n}))
        await controller.show(this.vm.context, {selectionMode:systemShare.SelectionMode.SINGLE})
        return
      }
      const probe = new FileSource(src)
      let suffix = 'jpg'
      try {
        const data = probe.read(0, Math.min(16,probe.length))
        if (data[0] === 137) suffix = 'png'
        else if (data[0] === 71) suffix = 'gif'
        else if (data[0] === 82) suffix = 'webp'
        else if (data[0] === 66) suffix = 'bmp'
        else if (data[4] === 102) suffix = data[8] === 97 ? 'avif' : 'heic'
        else if (data[0] === 77 || data[0] === 73) suffix = 'tiff'
      } finally {
        probe.close()
      }
      const dialog = new picker.DocumentViewPicker(this.vm.context)
      const result = await dialog.save({newFileNames:[book.title.replace(/[\\/:*?"<>|]/g,'_').slice(0,70) +
        '-' + n + '.' + suffix]})
      if (result.length) {
        await exportArchive(src,result[0])
        this.vm.toast('已保存原图')
      }
    } catch (_) {
      this.vm.toast(share ? '分享未完成' : '未能保存原图')
    }
  }

  @Builder
  action(icon: Resource, text: string, run: () => void, last: boolean = false) {
    Button({type:ButtonType.Normal}) {
      Row({space: 14}) {
        SymbolGlyph(icon).fontColor([INK]).fontSize(19).width(23)
        Text(text).fontColor(INK).fontSize(16).layoutWeight(1)
      }.width('100%').padding({left:16,right:16})
    }.width('100%').height(49).backgroundColor(Color.Transparent).onClick(() => run())
    if (!last) {
      Divider().color(LINE).strokeWidth(0.5).padding({left:53})
    }
  }

  @Builder
  textAction(icon: Resource, label: string, run: () => void) {
    Button({type:ButtonType.Normal}) {
      Row({space:8}) {
        SymbolGlyph(icon).fontColor([this.vm.accent]).fontSize(21)
        Text(label).fontColor(INK).fontWeight(FontWeight.Medium).fontSize(15)
          .maxLines(1).minFontSize(12).maxFontSize(15)
      }
    }.height(56).borderRadius(17).backgroundColor(CARD).layoutWeight(1)
      .accessibilityText(label).onClick(() => run())
  }

  @Builder
  actions() {
    Scroll() {
      Column({space: 9}) {
        Row() {
          Text('第 ' + this.c.actionPage + ' 页').fontSize(20).fontWeight(FontWeight.Bold).fontColor(INK).layoutWeight(1)
          IconButton({icon:$r('sys.symbol.xmark'),label:'关闭',action: () => { this.c.panel = '' }})
        }.width('100%')
        Row({space:10}) {
          this.textAction($r('sys.symbol.character_viewfinder'),'提取文字',() => this.c.openText(this.c.actionPage,true))
          this.textAction($r('sys.symbol.translate'),'翻译与嵌字',() => { this.c.panel = 'translation' })
        }.width('100%')
        Column() {
          this.action($r('sys.symbol.arrow_down_to_line'),'保存原图到文件',() => { this.sendPage(false) })
          this.action($r('sys.symbol.doc_text_on_doc_text'),'复制图片',() => { this.copyImage() })
          this.action($r('sys.symbol.share'),'分享原图',() => { this.sendPage(true) },true)
        }.width('100%').backgroundColor(CARD).borderRadius(18).clip(true)
        if (this.c.session.writable()) {
          Column() {
            this.action($r('sys.symbol.bookmark'),this.vm.record(this.c.session.book).marks.includes(this.c.actionPage) ?
              '移除书签' : '添加书签',() => {
              this.vm.mark(this.c.session.book,this.c.actionPage)
              this.c.panel = ''
            })
            this.action($r('sys.symbol.book'),this.vm.record(this.c.session.book).coverPage === this.c.actionPage ?
              '恢复默认封面' : '设为封面',() => this.toggleCover())
            if (this.c.options.layout !== 3) {
              this.action($r('sys.symbol.rectangle_split_2x1'),'从此页开始双页配对',() => this.setPair(this.c.actionPage))
              if (this.vm.record(this.c.session.book).groupFrom) {
                this.action($r('sys.symbol.arrow_counterclockwise'),'恢复自动配对',() => this.setPair(0))
              }
            }
            this.action($r('sys.symbol.checkmark_circle'),this.vm.record(this.c.session.book).finishedAt ?
              '撤销完读' : '标为读完',() => {
              this.vm.markRead(this.c.session.book)
              this.c.panel = ''
            },true)
          }.width('100%').backgroundColor(CARD).borderRadius(18).clip(true)
        }
        Column() {
          this.action($r('sys.symbol.gearshape'),'阅读设置',() => { this.c.panel = 'options' },true)
        }.width('100%').backgroundColor(CARD).borderRadius(18).clip(true)
      }.width('100%').padding({left:18,right:18,top:8,bottom:22})
    }.scrollBar(BarState.Off).constraintSize({maxHeight: this.c.viewH * 0.84})
  }

  private submitPage(): void {
    const n = Number(this.jumpText)
    if (!Number.isInteger(n) || n < 1 || n > this.c.session.book.count) {
      this.vm.toast('请输入 1 到 ' + this.c.session.book.count + ' 之间的页码')
      return
    }
    this.c.jump(n)
    this.c.panel = ''
  }

  @Builder
  jumpForm() {
    Column({space: 16}) {
      Text('跳至页码').fontSize(19).fontWeight(FontWeight.Bold).fontColor(INK)
      TextInput({text:this.jumpText,placeholder:'1 – ' + this.c.session.book.count})
        .type(InputType.Number).maxLength(5).showCounter(false)
        .onChange((s:string) => { this.jumpText = s }).onSubmit(() => this.submitPage())
      Row({space:12}) {
        Button('取消').fontColor(INK).backgroundColor(SOFT).layoutWeight(1).onClick(() => {this.c.panel = ''})
        Button('跳转').fontColor(Color.White).backgroundColor(this.vm.accent).layoutWeight(1)
          .onClick(() => this.submitPage())
      }.width('100%')
    }.width('100%').padding(22)
  }

  @Builder
  summaryPanel() {
    Scroll() {
      Column({space:17}) {
        Row() {
          Text(this.c.preview ? '预览位置' : this.c.session.privateMode ? '无痕阅读' : '阅读进度')
            .layoutWeight(1).fontSize(21).fontColor(INK).fontWeight(FontWeight.Bold)
          IconButton({icon:$r('sys.symbol.xmark'),label:'关闭进度',action: () => { this.c.panel = '' }})
        }.width('100%')
        Row({space:16}) {
          Stack() {
            Picture({vm:this.vm,book:this.c.session.book})
          }.width(88).height(124).borderRadius(12).clip(true).backgroundColor(SOFT)
          Column({space:8}) {
            Text(this.c.session.book.title).fontWeight(FontWeight.Medium).fontColor(INK).fontSize(17)
              .maxLines(3).textOverflow({overflow:TextOverflow.Ellipsis})
            if (creditLine(this.c.session.book)) {
              Text(creditLine(this.c.session.book)).fontColor(MUTED).fontSize(13).maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
            }
            Text('第 ' + this.c.current + ' / ' + this.c.session.book.count + ' 页').fontColor(MUTED).fontSize(14)
            Text('剩余 ' + (this.c.session.book.count - this.c.current) + ' 页').fontColor(MUTED).fontSize(14)
          }.alignItems(HorizontalAlign.Start).layoutWeight(1)
        }.width('100%')
        roundProgress(this.c.current,this.c.session.book.count,126,INK,SOFT,this.vm.accent)
        if (this.c.session.writable()) {
          Text('累计阅读 ' + durationText(this.vm.record(this.c.session.book).seconds)).fontColor(MUTED).fontSize(14)
        }
        Button('返回书页').fontColor(Color.White).backgroundColor(this.vm.accent).width('100%').height(46)
          .onClick(() => { this.c.panel = '' })
      }.width('100%').padding(22)
    }.width('100%').constraintSize({maxHeight:this.c.viewH * 0.9})
  }

  private textHeight(p: PageText | undefined): number {
    const count = p?.scan?.blocks.length ?? 0
    const extract = this.c.vision.extractOnly
    const required = count > 0 ? 201 + count * (extract ? 72 : 101) : 294
    const model = !extract && p?.needsModel === true
    return Math.min(this.c.viewH * 0.82,700,required + (model ? 250 : 0))
  }

  @Builder
  panelContent() {
    Stack({alignContent: this.vm.wide ? Alignment.Center : Alignment.Bottom}) {
      Row().width('100%').height('100%').backgroundColor('#70000000').onClick(() => {
        if ((this.c.panel === 'options' || this.c.panel === 'translation') && this.c.session.writable()) this.vm.persist(false)
        this.c.panel = ''
      })
      Column() {
        if (this.c.panel === 'text') {
          TextPanel({vm:this.vm,c:this.c,item:this.c.vision.item(this.c.actionPage)})
            .height(this.textHeight(this.c.vision.item(this.c.actionPage)))
        } else if (this.c.panel === 'translation') {
          TranslationOptions({vm:this.vm,options:this.c.options,current:true,temporary:!this.c.session.writable(),
            page:this.c.actionPage,
            change: (o: ReaderOptions) => { this.c.updateOptions(o) },
            modelChanged: () => this.c.vision.refresh(this.c.options),
            runPage: () => {
              if (this.c.session.writable()) this.vm.persist(false)
              this.c.openText(this.c.actionPage,false)
            },
            done: () => {
              if (this.c.session.writable()) this.vm.persist(false)
              this.c.panel = ''
            }}).height(Math.min(this.c.viewH * 0.87,760))
        } else if (this.c.panel === 'options') {
          ReaderSettings({vm:this.vm,options:this.c.options,current:this.c.session.book,
            modelChanged: () => this.c.vision.refresh(this.c.options),
            readonlySession:!this.c.session.writable(),
            change: (o: ReaderOptions) => this.c.updateOptions(o),
            done: () => {
              if (this.c.session.writable()) this.vm.persist(false)
              this.c.panel = ''
            }}).height(Math.min(this.c.viewH * 0.87,760))
        } else if (this.c.panel === 'progress') {
          this.summaryPanel()
        } else if (this.c.panel === 'jump') {
          this.jumpForm()
        } else {
          this.actions()
        }
      }.constraintSize({maxWidth:540,maxHeight:this.c.viewH * 0.91}).width('100%')
        .backgroundColor(BASE).borderRadius(25).clip(true).margin({bottom:this.vm.wide ? 0 : 8})
    }.width('100%').height('100%')
  }

  build() {
    Stack() {
      Stack() {
        if (this.c.options.layout === 3) {
          this.continuous()
        } else {
          this.spread()
        }
      }.width('100%').height('100%').onTouch((e:TouchEvent) => this.c.touch(e))
        .parallelGesture(TapGesture({fingers:2,count:1}).onAction(() => {
          if (this.c.options.twoFingerExit && !this.c.panel) this.c.back()
        }))
      if (this.c.options.dim > 0) {
        Row().width('100%').height('100%').backgroundColor(Color.Black).opacity(this.c.options.dim)
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.c.nextBook || this.c.tools || this.c.preview || this.c.lastJump || this.c.options.counter) {
        Column() {
          if (this.c.tools) {
            this.topTools()
          }
          Blank().hitTestBehavior(HitTestMode.None)
          if (this.c.nextBook && !this.c.lastJump && !this.c.preview) {
            Row({space:10}) {
              Text('下一本 · ' + this.c.nextBook.title).maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
                .layoutWeight(1).fontSize(15).fontColor(Color.White).height(44).onClick(() => this.c.openNext())
              IconButton({icon:$r('sys.symbol.xmark'),label:'收起下一本',color:Color.White,bg:Color.Transparent,
                diameter:36,action:() => { this.c.nextBook = undefined }})
            }.width('88%').constraintSize({maxWidth:420}).padding({left:18,right:6}).borderRadius(24)
              .backgroundColor('#DE242427').margin({bottom:16})
          }
          if (this.c.lastJump) {
            Row({space:8}) {
              Button('回到第 ' + this.c.lastJump + ' 页').fontSize(14).height(42)
                .backgroundColor('#CC29292E').fontColor(Color.White).onClick(() => this.c.jump(this.c.lastJump))
              Button('从此页继续').fontSize(14).height(42).fontWeight(FontWeight.Bold)
                .backgroundColor(this.vm.primaryFill).fontColor(Color.White).onClick(() => this.c.confirm())
            }.margin({bottom:10})
          } else if (this.c.preview) {
            Button(this.c.session.privateMode ? '从此页开始无痕阅读' : '从此页开始阅读')
              .height(46).padding({left:26,right:26}).fontSize(16).fontColor(Color.White)
              .fontWeight(FontWeight.Bold).backgroundColor(this.vm.primaryFill).id('preview-confirm')
              .margin({bottom:this.c.tools ? 0 : 18}).onClick(() => this.c.confirm())
          }
          if (this.c.tools) {
            this.bottomTools()
          } else if (this.c.options.counter) {
            Text(this.c.current + ' / ' + this.c.session.book.count).fontColor('#E0FFFFFF').fontSize(12)
              .padding({left:10,right:10,top:4,bottom:4}).borderRadius(14)
              .backgroundColor('#88000000').margin({bottom:10}).accessibilityText('长按查看阅读进度')
              .gesture(LongPressGesture({duration:420}).onAction(() => { this.c.panel = 'progress' }))
          }
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
      }
      if (this.c.panel) {
        this.panelContent()
      }
    }.width('100%').height('100%').backgroundColor(this.tone()).clip(true)
    .focusable(true).defaultFocus(true).onKeyEvent((e:KeyEvent) => this.handleKey(e))
    .onAreaChange((_,area) => this.c.changeSize(Number(area.width),Number(area.height)))
  }
}
