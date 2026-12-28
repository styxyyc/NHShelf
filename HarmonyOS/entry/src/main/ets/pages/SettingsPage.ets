import { BackupPage } from './BackupPage'
import { TARGETS, normal } from '../explore/Traits'
import { setLearning, clearFeedback } from '../explore/Flow'
import { Mount, Vote, ReaderOptions, formatBytes, normalize, ACCENTS } from '../core/Models'
import { LibraryModel } from '../state/LibraryModel'
import { ICON_LABELS, ICON_ART } from '../state/Device'
import { ReaderSettings, copyOptions } from '../reader/ReaderSettings'
import { IconButton, Chip, BarTitle, SectionTitle, Note, INK, CARD, BASE, SOFT, LINE, MUTED } from '../ui/Elements'

const LIMITS: number[] = [128,256,384,512,1024]
const ACCENT_LABELS: string[] = ['珊瑚红','海蓝','松绿','鸢紫','琥珀']
const EVENTS: string[] = ['tab','heart','later','mark','page','explore']
const EVENT_LABELS: string[] = ['栏目切换','收藏','待读','书签','翻页','探索反馈']

@ComponentV2
export struct SettingsPage {
  @Require @Param vm: LibraryModel
  @Param section: string = 'me'
  @Local input: string = ''
  @Local voteLimit:number = 30
  @Local bytes: number = -1
  @Local clearing: boolean = false
  @Local reader: ReaderOptions = new ReaderOptions()

  aboutToAppear(): void {
    if (this.section === 'me' || this.section === 'appearance') this.vm.device.readIcon()
    if (this.section === 'me' || this.section === 'haptics') this.vm.device.initialize()
    this.reader = copyOptions(this.vm.shelf.settings.reader)
    if (this.section === 'me' || this.section === 'storage') this.usage()
  }

  private async usage(): Promise<void> {
    try { this.bytes = await this.vm.media.trim(-1) } catch (_) { this.bytes = -1 }
  }

  private async clearFiles(): Promise<void> {
    if (this.clearing || !this.vm.ui) return
    try {
      const answer = await this.vm.ui.getPromptAction().showDialog({
        title:'清理图片缓存？',message:'保留导入与下载的漫画、书签和阅读进度。在线图片下次需要重新加载。',
        buttons:[{text:'取消',color:'#87868B'},{text:'清理',color:this.vm.accent}]
      })
      if (answer.index !== 1) return
      this.clearing = true
      this.vm.web.api?.clear()
      this.vm.explore.clearCache()
      this.bytes = await this.vm.media.trim(0,true)
      this.vm.memoryGeneration++
      this.vm.toast('已清理可释放的图片缓存')
    } catch (_) {
      this.vm.toast('未能清理缓存')
    } finally {
      this.clearing = false
    }
  }

  private async icon(index: number): Promise<void> {
    if (index === this.vm.device.current || this.vm.device.changing) return
    const ok = await this.vm.device.changeIcon(index)
    this.vm.toast(ok ? '已切换为' + ICON_LABELS[index] : '系统未确认图标切换，请检查桌面设置')
  }

  private keyword(): void {
    const term = normalize(this.input)
    if (!term) return
    const list = this.vm.shelf.settings.ignore
    if (!list.includes(term)) {
      this.vm.shelf.settings.ignore = [term].concat(list).slice(0,200)
      this.updateFilter()
    }
    this.input = ''
  }

  private updateFilter(): void {
    this.vm.explore.changed(true)
    for (const feed of [this.vm.web.latest,this.vm.web.browse]) {
      feed.ignored = this.vm.shelf.settings.ignore
      feed.applyFilter(feed.filter)
    }
    this.vm.persist(false)
  }

  @Builder
  line(icon: Resource, text: string, note: string, run: () => void) {
    Row({space:14}) {
      SymbolGlyph(icon).fontColor([this.vm.accent]).fontSize(21)
      Text(text).fontColor(INK).fontSize(16).layoutWeight(1).maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
      if (note) { Text(note).fontColor(MUTED).fontSize(13).maxLines(1).constraintSize({maxWidth:'45%'}) }
      SymbolGlyph($r('sys.symbol.chevron_right')).fontColor([MUTED]).fontSize(13)
    }.width('100%').height(56).padding({left:17,right:16}).backgroundColor(CARD)
      .accessibilityGroup(true).onClick(() => run())
  }

  @Builder
  toggle(label: string, flag: boolean, run: (v:boolean) => void) {
    Row({space:12}) {
      Text(label).fontSize(16).fontColor(INK).layoutWeight(1)
      Toggle({type:ToggleType.Switch,isOn:flag}).selectedColor(this.vm.accent)
        .accessibilityText(label).onChange((v:boolean) => {
          run(v)
          this.vm.persist(false)
        })
    }.height(55).padding({left:17,right:15}).width('100%').backgroundColor(CARD)
  }

  @Builder
  pickerRow(title: string, values: string[], chosen: number, run: (i:number) => void) {
    Column({space:12}) {
      Text(title).fontColor(INK).fontSize(16).fontWeight(FontWeight.Medium)
      Scroll() {
        Row({space:7}) {
          ForEach(values,(v:string,i:number) => {
            Chip({text:v,active:chosen === i,color:this.vm.accent,action: () => {
              run(i)
              this.vm.persist(false)
            }})
          },(s:string) => s)
        }
      }.width('100%').scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).align(Alignment.Start)
    }.alignItems(HorizontalAlign.Start).width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
  }

  @Builder
  account() {
    Row({space: 14}) {
      if (this.vm.web.avatar) {
        Image(this.vm.web.avatar).width(62).height(62).borderRadius(31)
      } else {
        Stack() {
          SymbolGlyph($r('sys.symbol.person')).fontSize(29).fontColor([this.vm.accent])
        }.width(62).height(62).borderRadius(31).backgroundColor(SOFT)
      }
      Column({space:5}) {
        Text(this.vm.web.active.name).fontSize(20).fontColor(INK).fontWeight(FontWeight.Bold).maxLines(1)
        Text(this.vm.web.active.id === 'guest' ? '连接 nhentai.net 账号' : '书库与账号管理').fontSize(13)
          .fontColor(MUTED).maxLines(1)
      }.layoutWeight(1).alignItems(HorizontalAlign.Start)
      SymbolGlyph($r('sys.symbol.chevron_right')).fontColor([MUTED]).fontSize(16)
    }.width('100%').backgroundColor(CARD).padding(18).borderRadius(22)
      .onClick(() => this.vm.navigate('accounts'))
  }

  @Builder
  me() {
    this.account()
    Column() {
      this.toggle('无痕阅读',this.vm.incognito || !this.vm.shelf.settings.history,(v:boolean) => {
        this.vm.incognito = v
        if (v) {
          this.vm.live.dismiss()
          this.vm.live.release(false)
        }
        if (!v) this.vm.shelf.settings.history = true
      })
      this.line($r('sys.symbol.wand_and_stars'),'探索偏好',this.vm.shelf.settings.batch + ' 本 / 批',
        () => this.vm.navigate('explore-options'))
      this.line($r('sys.symbol.book_pages'),'阅读设置','',() => this.vm.navigate('reader-settings'))
      this.line($r('sys.symbol.paintpalette'),'图标与外观',ACCENT_LABELS[this.vm.shelf.settings.accent],
        () => this.vm.navigate('appearance'))
      this.line($r('sys.symbol.waveform'),'触感反馈',this.vm.shelf.settings.feedback ? '开' : '关',
        () => this.vm.navigate('haptics'))
    }.width('100%').borderRadius(20).clip(true)
    Column() {
      this.line($r('sys.symbol.funnel'),'偏好与隐私','',() => this.vm.navigate('filters'))
      this.line($r('sys.symbol.folder'),'文件与存储',this.bytes >= 0 ? formatBytes(this.bytes) : '',
        () => this.vm.navigate('storage'))
      this.line($r('sys.symbol.arrow_2_circlepath'),'备份与恢复','',() => this.vm.navigate('backup'))
    }.width('100%').borderRadius(20).clip(true)
    Row({space:10}) {
      Stack() {
        Image($r('app.media.coral_base')).width(36).height(36)
        Image(ICON_ART[Math.max(0,this.vm.device.current)]).width(36).height(36)
      }.width(36).height(36).borderRadius(11).clip(true)
      Column({space: 3}) {
        Text('NHshelf').fontWeight(FontWeight.Medium).fontColor(INK).fontSize(15)
        Text('HarmonyOS   ·   1.4.0 (10)').fontColor(MUTED).fontSize(12)
      }.alignItems(HorizontalAlign.Start)
    }.width('100%').justifyContent(FlexAlign.Center).margin({top:10,bottom:6})
  }

  @Builder
  appearance() {
    this.pickerRow('外观',['跟随系统','浅色','深色'],this.vm.shelf.settings.theme,(i:number) => {
      this.vm.shelf.settings.theme = i
      this.vm.applyTheme()
    })
    this.pickerRow('主题色',ACCENT_LABELS,this.vm.shelf.settings.accent,(i:number) => {
      this.vm.shelf.settings.accent = i
      this.vm.accent = ACCENTS[i]
    })
    this.pickerRow('启动栏目',['上次','发现','探索','书架','下载','我的'],(this.vm.shelf.settings.startup ?? -1)+1,
      (i:number) => { this.vm.shelf.settings.startup = i-1 })
    this.pickerRow('封面大小',['大','标准','小'],this.vm.shelf.settings.density,
      (v:number) => { this.vm.shelf.settings.density = v })
    Column() {
      this.toggle('显示继续阅读',this.vm.shelf.settings.showContinue,
        (v:boolean) => { this.vm.shelf.settings.showContinue = v })
      this.toggle('封面语言角标',this.vm.shelf.settings.showLanguages,
        (v:boolean) => { this.vm.shelf.settings.showLanguages = v })
      this.toggle('显示作者与页数',this.vm.shelf.settings.showMetadata !== false,
        (v:boolean) => { this.vm.shelf.settings.showMetadata = v })
      this.toggle('标题最多两行',this.vm.shelf.settings.twoLineTitles === true,
        (v:boolean) => { this.vm.shelf.settings.twoLineTitles = v })
      this.toggle('封面收藏按钮',this.vm.shelf.settings.showHeart !== false,
        (v:boolean) => { this.vm.shelf.settings.showHeart = v })
      this.toggle('封面阅读进度',this.vm.shelf.settings.showProgress !== false,
        (v:boolean) => { this.vm.shelf.settings.showProgress = v })
      this.toggle('轻点普通封面直接阅读',this.vm.shelf.settings.coverOpensReader === true,
        (v:boolean) => { this.vm.shelf.settings.coverOpensReader = v })
      this.toggle('展开全部标签',this.vm.shelf.settings.tagsExpanded,
        (v:boolean) => { this.vm.shelf.settings.tagsExpanded = v })
      this.toggle('列表自动加载下一页',this.vm.shelf.settings.autoPage !== false,
        (v:boolean) => { this.vm.shelf.settings.autoPage = v })
      this.toggle('显示下载中标记',this.vm.shelf.settings.showDownloadBadge !== false,
        (v:boolean) => { this.vm.shelf.settings.showDownloadBadge = v })
      this.toggle('宽屏导航栏在右侧',this.vm.shelf.settings.barOnRight,
        (v:boolean) => { this.vm.shelf.settings.barOnRight = v })
    }.width('100%').borderRadius(18).clip(true)
    SectionTitle({text:'应用图标'})
    Flex({wrap:FlexWrap.Wrap}) {
      ForEach(ICON_LABELS,(v:string,i:number) => {
        Column({space:8}) {
          Stack() {
            Image($r('app.media.coral_base')).width(64).height(64)
            Image(ICON_ART[i]).width(64).height(64)
          }.width(64).height(64).clip(true).borderRadius(21)
            .shadow({color:'#22000000',radius:8,offsetY:3})
          Row({space:3}) {
            if (this.vm.device.current === i) {
              SymbolGlyph($r('sys.symbol.checkmark_circle')).fontSize(13).fontColor([this.vm.accent])
            }
            Text(v).fontSize(13).fontColor(this.vm.device.current === i ? this.vm.accent : MUTED)
          }
        }.width(86).height(108).onClick(() => { this.icon(i) })
      },(s:string) => s)
    }.width('100%').padding({top:18,bottom:8,left:8}).backgroundColor(CARD).borderRadius(18)
    if (this.vm.device.current < 0) {
      Text('暂时无法读取桌面图标状态。').fontSize(13).fontColor(MUTED)
    }
  }

  @Builder
  filters() {
    Column() {
      this.toggle('保留历史和进度',this.vm.shelf.settings.history,(v:boolean) => {
        this.vm.shelf.settings.history = v
        this.vm.incognito = !v
        if (!v) {
          this.vm.live.dismiss()
          this.vm.live.release(false)
        }
      })
      this.toggle('记录搜索词',this.vm.shelf.settings.rememberSearch,
        (v:boolean) => { this.vm.shelf.settings.rememberSearch = v })
      this.toggle('从阅读行为学习兴趣',this.vm.shelf.settings.learn,(v:boolean) => { this.learning(v) })
    }.width('100%').borderRadius(18).clip(true)
    Text('关闭历史后，阅读不会再产生新记录、进度或学习数据。已有进度会保留。')
      .fontColor(MUTED).fontSize(13).lineHeight(20)
    SectionTitle({text:'屏蔽标题关键词'})
    Row({space:8}) {
      TextInput({text:this.input,placeholder:'输入要隐藏的字词'}).layoutWeight(1)
        .maxLength(100).showCounter(false).onChange((value:string) => {this.input = value})
        .onSubmit(() => this.keyword())
      Button('添加').fontColor(Color.White).backgroundColor(this.vm.accent).enabled(!!this.input.trim())
        .onClick(() => this.keyword())
    }.width('100%')
    Flex({wrap:FlexWrap.Wrap}) {
      ForEach(this.vm.shelf.settings.ignore,(word:string) => {
        Column() {
          Chip({text:word + '  ×',action: () => {
            this.vm.shelf.settings.ignore = this.vm.shelf.settings.ignore.filter((v:string) => v !== word)
            this.updateFilter()
          }})
        }.constraintSize({maxWidth:320}).margin({right:7,bottom:8})
      },(word:string) => word)
    }.width('100%')
  }

  @Builder
  haptics() {
    if (!this.vm.device.haptic) {
      Note({text:'未检测到可用振动器',icon:$r('sys.symbol.waveform'),
        hint:'平板或系统设置可能不支持触感反馈。',tint:this.vm.accent})
    } else {
      Column() {
        this.toggle('触感反馈',this.vm.shelf.settings.feedback,(v:boolean) => {this.vm.shelf.settings.feedback = v})
        Row({space:12}) {
          Text('强度').fontColor(INK).fontSize(15)
          Slider({value:this.vm.shelf.settings.intensity,min:10,max:100,step:5})
            .layoutWeight(1).selectedColor(this.vm.accent).onChange((v:number,m:SliderChangeMode) => {
              this.vm.shelf.settings.intensity = v
              if (m === SliderChangeMode.End || m === SliderChangeMode.Click) {
                this.vm.tap('sample')
                this.vm.persist(false)
              }
            })
          Text(String(this.vm.shelf.settings.intensity) + '%').fontColor(MUTED).fontSize(13)
        }.width('100%').padding({left:17,right:17})
        ForEach(EVENTS,(key:string,i:number) => {
          this.toggle(EVENT_LABELS[i],!this.vm.shelf.settings.muted.includes(key),(value:boolean) => {
            this.vm.shelf.settings.muted = this.vm.shelf.settings.muted.filter((muted:string) => muted !== key)
            if (!value) this.vm.shelf.settings.muted.push(key)
            else this.vm.tap(key)
          })
        },(s:string) => s)
      }.backgroundColor(CARD).borderRadius(18).width('100%').clip(true)
      Text('实际强度取决于设备支持和系统触感设置。').fontColor(MUTED).fontSize(13)
    }
  }


  @Builder
  storage() {
    Column() {
      this.line($r('sys.symbol.folder_badge_plus'),'导入漫画','CBZ / ZIP',() => { this.vm.pick() })
      this.line($r('sys.symbol.folder'),'只读挂载与云端文件',String(this.vm.volumes.active().length) + ' 个位置',
        () => this.vm.navigate('volumes'))
      this.line($r('sys.symbol.arrow_down_circle'),'管理下载',String(this.vm.downloads.completed.length) + ' 本',
        () => this.vm.tab(3))
    }.width('100%').borderRadius(18).clip(true)
    SectionTitle({text:'文件传输'})
    Column() {
      this.toggle('在系统实况窗显示进度',this.vm.shelf.settings.liveTransfers !== false,(v:boolean) => {
        this.vm.shelf.settings.liveTransfers = v
        if (!v) this.vm.live.dismiss()
      })
      this.toggle('允许下载时在后台传输',this.vm.shelf.settings.backgroundDownloads !== false,(v:boolean) => {
        this.vm.shelf.settings.backgroundDownloads = v
        if (!v) this.vm.live.release(false)
      })
    }.width('100%').borderRadius(18).clip(true)
    Text(this.vm.live.result || '仅显示主动下载、导入和导出的文件进度。无痕时不展示。实况窗需要系统授权与签名权益。')
      .fontSize(13).fontColor(MUTED).lineHeight(20)
    if (this.vm.live.background) {
      Text(this.vm.live.background).fontSize(13).fontColor(MUTED)
    }
    SectionTitle({text:'图片缓存'})
    this.pickerRow('空间上限',['128 MB','256 MB','384 MB','512 MB','1 GB'],
      LIMITS.indexOf(this.vm.shelf.settings.cacheMiB),(i:number) => {
        this.vm.shelf.settings.cacheMiB = LIMITS[i]
        this.vm.media.trim().then((n:number) => { this.bytes = n }).catch(() => this.vm.toast('暂时无法回收缓存'))
      })
    Column() {
      this.line($r('sys.symbol.trash'),'清理缓存',this.clearing ? '正在清理' : this.bytes >= 0 ?
        formatBytes(this.bytes) : '未能读取',() => { this.clearFiles() })
    }.width('100%').borderRadius(18).clip(true)
    Text('超出上限时，优先清理最近较少使用的图片。导入或下载的原文件和阅读记录单独保存。')
      .fontColor(MUTED).fontSize(13).lineHeight(20)
  }

  private learning(enabled:boolean):void {
    setLearning(this.vm.shelf,enabled)
    this.vm.explore.changed(true)
  }

  private exclude(word:string,remove:boolean = false):void {
    const term = normal(word)
    if (!term) return
    const settings = this.vm.shelf.settings
    const list = (settings.excluded ?? []).filter((v:string) => v !== term)
    if (!remove && list.length >= 200) {
      this.vm.toast('最多排除 200 个标签')
      return
    }
    settings.excluded = remove ? list : [term].concat(list)
    this.input = ''
    this.vm.persist(false)
    this.vm.explore.changed(true)
  }

  private async resetVotes():Promise<void> {
    if (!this.vm.ui) return
    try {
      const choice = await this.vm.ui.getPromptAction().showDialog({
        title:'清除探索反馈？',message:'移除本账号的多看、少看、屏蔽与近期展示记录。保留当前和上一批、收藏与阅读进度。',
        buttons:[{text:'取消',color:'#87868B'},{text:'清除',color:this.vm.accent}]
      })
      if (choice.index !== 1) return
      clearFeedback(this.vm.shelf)
      this.vm.persist(false)
      this.vm.explore.changed(true)
    } catch (_) {}
  }

  private voteInfo(v:Vote):string {
    if (v.action === 'like') return '多看'
    if (v.action === 'block') return '已屏蔽'
    if (v.scope === 'only') return '少看这本'
    if (v.scope === 'tags') return '少看 · ' + (this.vm.shelf.titles[v.id]?.tags.filter(t =>
      v.tagIds.includes(t.id)).map(t => t.name).join('、') ?? '已选标签')
    return '少看相似作品'
  }

  @Builder
  recommendations() {
    this.pickerRow('每批作品',['6 本','12 本','20 本'],[6,12,20].indexOf(this.vm.shelf.settings.batch),(i:number) => {
      this.vm.shelf.settings.batch = [6,12,20][i]
      this.vm.explore.changed(true)
    })
    this.pickerRow('作品语言',TARGETS,TARGETS.indexOf(this.vm.shelf.settings.languages[0] ?? '自动'),(i:number) => {
      this.vm.shelf.settings.languages = [TARGETS[i]]
      this.vm.explore.changed(true)
    })
    Column({space:8}) {
      Row() {
        Text('探索比例').fontSize(16).fontColor(INK).layoutWeight(1)
        Text(this.vm.shelf.settings.discovery + '%').fontSize(15).fontColor(this.vm.accent)
      }
      Slider({value:this.vm.shelf.settings.discovery,min:0,max:50,step:5})
        .selectedColor(this.vm.accent).blockColor(this.vm.accent).width('100%')
        .onChange((v:number,mode:SliderChangeMode) => {
          this.vm.shelf.settings.discovery = v
          this.vm.revision++
          if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) {
            this.vm.explore.changed()
            this.vm.persist(false)
          }
        })
      Text('比例越高，越容易遇到新作者和新题材。自动语言优先参考起点或收藏。本机作品作起点时只在本机书库查找。')
        .fontSize(13).fontColor(MUTED).lineHeight(20)
    }.width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
    Column() {
      this.toggle('过滤重复版本',this.vm.shelf.settings.filterEditions,(enabled:boolean) => {
        this.vm.shelf.settings.filterEditions = enabled
        this.vm.explore.changed(true)
      })
      this.toggle('预取下一批',this.vm.shelf.settings.preloadExplore !== false,(v:boolean) => {
        this.vm.shelf.settings.preloadExplore = v
        this.vm.explore.changed()
      })
      this.toggle('参考阅读进度',this.vm.shelf.settings.learn,(v:boolean) => this.learning(v))
    }.width('100%').borderRadius(18).clip(true)
    Text('连续阅读达到四分之一后才参与推荐。无痕和临时预览不参与。关闭此项会清除已学习的阅读偏好，保留进度。')
      .fontSize(13).fontColor(MUTED).lineHeight(20)
    SectionTitle({text:'排除标签'})
    Row({space:8}) {
      TextInput({text:this.input,placeholder:'完整名称或 artist:作者名'}).layoutWeight(1)
        .maxLength(140).showCounter(false).onChange((s:string) => { this.input = s })
        .onSubmit(() => this.exclude(this.input))
      Button('添加').backgroundColor(this.vm.accent).fontColor(Color.White).enabled(!!this.input.trim())
        .onClick(() => this.exclude(this.input))
    }.width('100%')
    Text('忽略大小写。有排除项时，下一批会略过标签不完整的作品。').fontColor(MUTED).fontSize(13)
    if (this.vm.shelf.settings.excluded?.length) {
      Flex({wrap:FlexWrap.Wrap}) {
        ForEach(this.vm.shelf.settings.excluded,(s:string) => {
          Column() {
            Chip({text:s + '  ×',action:() => this.exclude(s,true)})
          }.constraintSize({maxWidth:'100%'}).margin({right:6,bottom:8})
        },(s:string) => s)
      }.width('100%')
    }
    SectionTitle({text:'探索反馈',more:'清除记录',tint:this.vm.accent,action:() => { this.resetVotes() }})
    Text('已展示的作品尽量在 14 天内不再推荐。反馈只改变本机排序，不会修改站点收藏。')
      .fontSize(13).fontColor(MUTED).lineHeight(20)
    ForEach(this.vm.shelf.explore.feedback.slice(0,this.voteLimit),(v:Vote) => {
      Row({space:10}) {
        Column({space:5}) {
          Text(this.vm.shelf.titles[v.id]?.title ?? v.id).fontSize(15).fontColor(INK).maxLines(2)
            .textOverflow({overflow:TextOverflow.Ellipsis})
          Text(this.voteInfo(v)).fontSize(13).fontColor(MUTED).maxLines(2).textOverflow({overflow:TextOverflow.Ellipsis})
        }.layoutWeight(1).alignItems(HorizontalAlign.Start)
        Button('撤销').fontSize(14).fontColor(this.vm.accent).backgroundColor(SOFT)
          .onClick(() => this.vm.explore.unvote(v.id))
      }.padding(13).borderRadius(16).width('100%').backgroundColor(CARD)
    },(v:Vote) => v.id + v.time)
    if (this.vm.shelf.explore.feedback.length > this.voteLimit) {
      Button('显示更多反馈').width('100%').fontColor(INK).backgroundColor(SOFT)
        .onClick(() => { this.voteLimit += 30 })
    }
  }

  @Builder
  mounts() {
    Column() {
      if (this.vm.volumes.folderSupported()) {
        this.line($r('sys.symbol.folder_badge_plus'),'选择文件夹','含子文件夹',() => { this.vm.volumes.pick(false) })
      }
      this.line($r('sys.symbol.book'),'挂载单本漫画','CBZ / ZIP',() => { this.vm.volumes.pick(true) })
      this.line($r('sys.symbol.cloud'),'从文件管理或云盘导入','存为离线副本',() => { this.vm.pick() })
    }.borderRadius(18).width('100%').clip(true)
    Text('挂载只保存索引和封面。含图片的目录按一本漫画排列，支持 ComicInfo.xml。云端文件在点开时按需读取，实际可用性由文件提供方决定。')
      .fontSize(13).fontColor(MUTED).lineHeight(20)
    if (this.vm.volumes.hint) {
      Text(this.vm.volumes.hint).fontColor(this.vm.accent).fontSize(14).lineHeight(21)
    }
    if (this.vm.volumes.active().length) {
      SectionTitle({text:'挂载位置',more:'打开本机书架',action:() => { this.vm.tab(2); this.vm.chooseSection(3) }})
    }
    ForEach(this.vm.volumes.active(),(m:Mount) => {
      Column({space:9}) {
        Row({space:11}) {
          SymbolGlyph(m.single ? $r('sys.symbol.book') : $r('sys.symbol.folder')).fontSize(22).fontColor([this.vm.accent])
          Text(m.title).fontColor(INK).fontSize(16).fontWeight(FontWeight.Medium).maxLines(2)
            .textOverflow({overflow:TextOverflow.Ellipsis}).layoutWeight(1)
          Text(this.vm.volumes.count(m) + ' 本').fontSize(13).fontColor(MUTED)
        }.width('100%')
        Text((m.persistent ? '已保存只读授权' : '临时授权，重启可能需要重新选择') +
          (m.scanned ? '  ·  ' + new Date(m.scanned).toLocaleDateString() : '  ·  尚未完成扫描') +
          (m.skipped ? '  ·  跳过 ' + m.skipped + ' 项' : '')).fontSize(12).fontColor(MUTED).lineHeight(19)
        Row({space:7}) {
          Chip({text:'刷新',action:() => { this.vm.volumes.scan(m) }})
          Chip({text:'重新授权',action:() => { this.vm.volumes.pick(m.single,m) }})
          Blank()
          Button('断开').fontColor(this.vm.accent).fontSize(14).backgroundColor(Color.Transparent)
            .onClick(() => { this.vm.volumes.disconnect(m) })
        }.width('100%')
      }.alignItems(HorizontalAlign.Start).padding(15).borderRadius(18).backgroundColor(CARD).width('100%')
    },(m:Mount) => m.id + m.scanned + m.persistent + m.skipped)
  }

  private title(): string {
    if (this.section === 'volumes') return '只读挂载与云端文件'
    if (this.section === 'explore-options') return '探索偏好'
    if (this.section === 'appearance') return '图标与外观'
    if (this.section === 'storage') return '文件与存储'
    if (this.section === 'haptics') return '触感反馈'
    if (this.section === 'filters') return '偏好与隐私'
    return '我的'
  }

  build() {
    if (this.section === 'backup') {
      BackupPage({vm:this.vm})
    } else if (this.section === 'reader-settings') {
      ReaderSettings({vm:this.vm,options:this.reader,done: () => { this.vm.back() },
        change: (o:ReaderOptions) => {
          this.reader = o
          this.vm.shelf.settings.reader = o
          this.vm.persist(false)
        }})
    } else {
      Column() {
        BarTitle({vm:this.vm,title:this.title(),back:this.section !== 'me'})
        Scroll() {
          Column({space:14}) {
            if (this.section === 'volumes') {
              this.mounts()
            } else if (this.section === 'explore-options') {
              this.recommendations()
            } else if (this.section === 'appearance') {
              this.appearance()
            } else if (this.section === 'storage') {
              this.storage()
            } else if (this.section === 'filters') {
              this.filters()
            } else if (this.section === 'haptics') {
              this.haptics()
            } else {
              this.me()
            }
          }.alignItems(HorizontalAlign.Start).width('100%').constraintSize({maxWidth:740})
            .padding({left:16,right:16,top:5,bottom:!this.vm.wide && this.section === 'me' ? 110 : 28})
        }.layoutWeight(1).width('100%').align(Alignment.Top)
      }.width('100%').height('100%').backgroundColor(BASE)
    }
  }
}
