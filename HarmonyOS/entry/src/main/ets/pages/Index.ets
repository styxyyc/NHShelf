import { ReaderPage } from '../reader/ReaderPage'
import { Discovery, DirectoryPage } from './Discovery'
import { AccountsPage } from './AccountsPage'
import { DownloadsPage } from './DownloadsPage'
import { SettingsPage } from './SettingsPage'
import { ExplorePage, SeedPage } from './ExplorePage'
import { Note, INK, BASE, CARD, SOFT, MUTED, LINE, glass } from '../ui/Elements'
import { DetailPage } from './DetailPage'
import { ListsPage } from './ListsPage'
import { SmartPage } from './SmartPage'
import { BatchPage, ShelfPage } from './ShelfPage'
import { LibraryModel } from '../state/LibraryModel'
import { life, Life, Step, diagnostic } from '../state/Lifecycle'

const TITLES: string[] = ['发现','探索','书架','下载','我的']
const ICONS: Resource[] = [$r('app.media.nav_discover'),$r('app.media.nav_explore'),$r('app.media.nav_shelf'),
  $r('sys.symbol.arrow_down_circle'),$r('sys.symbol.person_crop_circle_fill')]

@Entry
@ComponentV2
struct Index {
  @Local model: LibraryModel | undefined = undefined
  @Local failure: string = ''

  aboutToAppear(): void { this.createModel() }

  private createModel(): void {
    try {
      life().mark(Step.Model)
      this.model = new LibraryModel()
      this.failure = ''
    } catch (e) {
      this.failure = diagnostic(Step.Model, e as Error)
      life().clear()
    }
  }

  onBackPress(): boolean {
    return this.model?.booted ? this.model.back() : false
  }

  build() {
    Stack() {
      if (this.model) {
        MainShell({vm:this.model})
      } else if (this.failure) {
        Note({text:'无法初始化阅读器',hint:this.failure,button:'重试',action:() => this.createModel()})
      }
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}

@ComponentV2
struct MainShell {
  @Require @Param vm: LibraryModel
  private system: Life = life()

  aboutToAppear(): void {
    this.system.visibility = (visible:boolean) => {
      if (visible) {
        if (this.vm.booted) {
          this.vm.foreground()
          this.system.resumeToken = ''
        }
      } else this.vm.background()
    }
    this.system.onDownload = () => this.openRequested()
    this.begin()
  }

  private openRequested(): void {
    if (!this.vm.booted || !this.system.downloadsRequested) return
    this.system.downloadsRequested = false
    if (this.vm.reader || this.vm.busy) {
      this.vm.toast('结束当前操作后，可在下载栏查看进度')
      return
    }
    this.vm.tab(3)
  }

  private begin(): void {
    if (this.vm.booted) return
    try {
      if (this.vm.failed) this.system.attempt(this.system.localStart)
      this.vm.start(this.getUIContext(),this.system.resumeToken,this.system.localStart)
    } catch (e) {
      this.vm.failed = '暂时无法取得窗口信息  ·  ' + diagnostic(Step.Context, e as Error)
      this.system.clear()
    }
    if (!this.vm.booted) return
    this.vm.onScreen = this.system.foreground
    this.system.resumeToken = ''
    this.openRequested()
  }

  aboutToDisappear(): void {
    this.system.visibility = undefined
    this.system.onDownload = undefined
    if (this.vm.booted) this.vm.release()
  }

  @Builder
  processing() {
    Stack() {
      Row().width('100%').height('100%').backgroundColor('#65000000').hitTestBehavior(HitTestMode.Block)
      Column({space:16}) {
        Text(this.vm.busy).fontColor(INK).fontSize(17).fontWeight(FontWeight.Bold)
        if (this.vm.percent > 0) {
          Progress({value:this.vm.percent,total:100}).color(this.vm.accent).width('100%')
        } else {
          LoadingProgress().color(this.vm.accent).width(40).height(40)
        }
        if (this.vm.backupActive) {
          Button('停止').backgroundColor(SOFT).fontColor(INK).onClick(() => this.vm.cancelBackup?.())
        }
        if (this.vm.volumes.working) {
          Button('停止').backgroundColor(SOFT).fontColor(INK).onClick(() => this.vm.volumes.cancel())
        }
        if (this.vm.importing) {
          Button('取消导入').backgroundColor(SOFT).fontColor(INK).onClick(() => this.vm.cancelImport())
        }
      }.padding(24).backgroundColor(CARD).width('80%').constraintSize({maxWidth:350}).borderRadius(26)
    }.width('100%').height('100%')
  }

  @Builder
  panel() {
    if (this.vm.activeTab === 0) {
      Discovery({vm:this.vm,stream:this.vm.web.latest})
    } else if (this.vm.activeTab === 1) {
      ExplorePage({vm:this.vm})
    } else if (this.vm.activeTab === 2) {
      ShelfPage({vm:this.vm})
    } else if (this.vm.activeTab === 3) {
      DownloadsPage({vm:this.vm})
    } else {
      SettingsPage({vm:this.vm})
    }
  }

  private expanded():boolean {
    return this.vm.wide && this.vm.width >= 960 && this.vm.height >= 510
  }

  @Builder
  mark(i:number,small:boolean) {
    Stack({alignContent:Alignment.Center}) {
      if (i <= 2) {
        Image(ICONS[i]).width(small ? 21 : i === 2 ? 28 : 26).height(small ? 21 : 26)
          .fillColor(this.expanded() || this.vm.activeTab === i ? this.vm.accent : INK)
          .objectFit(ImageFit.Contain).draggable(false)
      } else {
        SymbolGlyph(ICONS[i]).fontSize(small ? 18 : 23)
          .fontColor([this.expanded() || this.vm.activeTab === i ? this.vm.accent : INK])
          .fontWeight(FontWeight.Medium)
      }
      if (i === 3 && this.vm.shelf.settings.showDownloadBadge !== false && this.vm.downloads.active) {
        Circle().width(7).height(7).fill(this.vm.accent).translate({x:10,y:-9})
      }
    }.width(small ? 23 : 28).height(small ? 23 : 26)
  }

  @Builder
  destination(i: number) {
    Button({type:ButtonType.Normal}) {
      if (this.expanded()) {
        Row({space:15}) {
          this.mark(i,true)
          Text(TITLES[i]).fontColor(INK).fontSize(16).fontWeight(FontWeight.Medium)
        }.width('100%').height(46).padding({left:15})
      } else {
        Column({space:3}) {
          this.mark(i,false)
          Text(TITLES[i]).fontSize(11).lineHeight(14).maxLines(1)
            .fontColor(this.vm.activeTab === i ? this.vm.accent : INK).fontWeight(FontWeight.Bold)
        }.justifyContent(FlexAlign.Center).height('100%').width('100%')
      }
    }.padding(0).height(this.expanded() ? 46 : this.vm.wide ? Math.min(65,Math.max(44,(this.vm.height-44)/5)) : 52)
      .borderRadius(this.vm.wide ? 20 : 27).width('100%')
      .backgroundColor(this.vm.activeTab === i ? $r('app.color.selection') : Color.Transparent)
      .accessibilityText(TITLES[i]).accessibilitySelected(this.vm.activeTab === i)
      .id('tab-' + i).onClick(() => this.vm.tab(i))
  }

  @Builder
  dock() {
    Row() {
      ForEach(TITLES,(_:string,i:number) => {
        Column() { this.destination(i) }.layoutWeight(1)
      },(s:string) => s)
    }.width('100%').constraintSize({maxWidth:480}).padding(5).backgroundColor($r('app.color.dock'))
      .border({width:0.6,color:LINE}).borderRadius(33).backgroundBlurStyle(BlurStyle.COMPONENT_THICK)
      .shadow({radius:24,color:'#20000000',offsetY:6})
      .systemMaterial(glass()).margin({bottom:18})
  }

  @Builder
  switchRail() {
    Button({type:ButtonType.Circle}) {
      Row() {
        Row().height('100%').width(6).border({width:{right:1.5},color:INK})
      }.width(20).height(16).border({width:1.5,color:INK,radius:4})
    }.width(40).height(40).backgroundColor(Color.Transparent).padding(0)
      .accessibilityText(this.vm.topTabs ? '展开侧边栏' : '收起侧边栏')
      .onClick(() => { this.vm.sidebar = !this.vm.sidebar })
  }

  @Builder
  topBar() {
    Row({space:2}) {
      this.switchRail()
      ForEach(TITLES,(label:string,i:number) => {
        Button({type:ButtonType.Capsule}) {
          Row({space:4}) {
            Text(label).fontSize(16).fontWeight(this.vm.activeTab === i ? FontWeight.Bold : FontWeight.Medium)
              .fontColor(this.vm.activeTab === i ? this.vm.accent : INK)
            if (i === 3 && this.vm.shelf.settings.showDownloadBadge !== false && this.vm.downloads.active) {
              Circle().width(6).height(6).fill(this.vm.accent)
            }
          }
        }.width(this.vm.width >= 960 ? 72 : 62).height(40).padding(0)
          .backgroundColor(this.vm.activeTab === i ? $r('app.color.selection') : Color.Transparent)
          .accessibilityText(label).accessibilitySelected(this.vm.activeTab === i)
          .id('tab-' + i).onClick(() => this.vm.tab(i))
      },(s:string) => s)
    }.padding(4).border({width:0.6,color:LINE}).borderRadius(26).backgroundColor($r('app.color.dock'))
      .shadow({radius:12,color:'#0D000000',offsetY:3}).systemMaterial(glass()).margin({top:14})
  }

  @Builder
  rail() {
    Column({space:5}) {
      if (this.vm.sidebar && !this.vm.shelf.settings.barOnRight) {
        this.switchRail()
      } else if (this.expanded()) {
        Row({space:11}) {
          Stack() {
            Image($r('app.media.nav_shelf')).width(22).height(22).fillColor(Color.White).draggable(false)
          }.width(32).height(32).borderRadius(9).backgroundColor(this.vm.accent)
          Text('NHshelf').fontSize(21).fontWeight(FontWeight.Bold).fontColor(INK)
        }.width('100%').height(62).padding({left:9}).margin({bottom:5})
      }
      ForEach(TITLES,(_:string,i:number) => {
        this.destination(i)
      },(s:string) => s)
    }.width(this.expanded() ? Math.min(228,this.vm.width*0.194) : 72).height('100%')
      .padding(this.expanded() ? 16 : 5).backgroundColor($r('app.color.side')).borderRadius(25)
      .justifyContent(this.expanded() ? FlexAlign.Start : FlexAlign.Center)
  }

  @Builder
  shell() {
    Stack({alignContent:this.vm.topTabs ? Alignment.Top : Alignment.Bottom}) {
      Row() {
        if (this.vm.wide && !this.vm.topTabs && !this.vm.shelf.settings.barOnRight) { Column() { this.rail() }.padding(10).height('100%') }
        Column() { this.panel() }.height('100%').layoutWeight(1)
        if (this.vm.wide && this.vm.shelf.settings.barOnRight) { Column() { this.rail() }.padding(10).height('100%') }
      }.width('100%').height('100%')
      if (this.vm.topTabs) { this.topBar() }
      if (!this.vm.wide) { Row() { this.dock() }.width('100%').justifyContent(FlexAlign.Center).padding({left:18,right:18}) }
    }.width('100%').height('100%').onAppear(() => this.vm.mounted())
      .accessibilityLevel(this.vm.reader || this.vm.screen !== 'home' || this.vm.busy ? 'no-hide-descendants' : 'auto')
  }

  build() {
    Stack() {
      if (!this.vm.booted) {
        Note({text:this.vm.failed || '正在打开书库',button:this.vm.failed ? '重试' : '',
          action: () => this.begin()})
      } else {
        this.shell()
        if (this.vm.screen === 'detail') {
          DetailPage({vm:this.vm}).transition(TransitionEffect.OPACITY.combine(
            TransitionEffect.translate({y:12})).animation({duration:175,curve:Curve.EaseOut}))
        } else if (this.vm.screen === 'browse') {
          Discovery({vm:this.vm,stream:this.vm.web.browse,home:false})
        } else if (this.vm.screen === 'tags') {
          DirectoryPage({vm:this.vm,directory:this.vm.web.tags})
        } else if (this.vm.screen === 'explore-seed') {
          SeedPage({vm:this.vm})
        } else if (this.vm.screen === 'smart') {
          SmartPage({vm:this.vm})
        } else if (this.vm.screen === 'batch') {
          BatchPage({vm:this.vm})
        } else if (this.vm.screen === 'book-lists') {
          ListsPage({vm:this.vm})
        } else if (this.vm.screen === 'accounts') {
          AccountsPage({vm:this.vm})
        } else if (this.vm.screen !== 'home') {
          SettingsPage({vm:this.vm,section:this.vm.screen})
        }
        if (this.vm.reader) {
          ReaderPage({vm: this.vm, session: this.vm.reader})
        }
        if (this.vm.busy) {
          this.processing()
        }
      }
    }.width('100%').height('100%').backgroundColor(BASE).onAreaChange((_,area) => {
      this.vm.width = Number(area.width)
      this.vm.height = Number(area.height)
      this.vm.wide = this.vm.width >= 720
    })
  }
}
