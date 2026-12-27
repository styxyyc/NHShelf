import { LibraryModel } from '../state/LibraryModel'
import { Book, Tag, QueueItem, clamp, details, isLocal, inSection } from '../core/Models'
import { MODE_NAMES, label } from '../explore/Traits'
import { canVoteOn } from '../explore/Flow'
import { languages } from '../net/Codec'
import { BarTitle, Note, Picture, Chip, IconButton, BASE, SOFT, INK, MUTED, CARD, glass } from '../ui/Elements'

@ComponentV2
export struct ExplorePage {
  @Require @Param vm: LibraryModel
  @Local drag:number = 0
  @Local turning:boolean = false
  @Local less:boolean = false
  @Local selected:number[] = []
  @Local expected:string = ''
  private scroll:Scroller = new Scroller()

  private showLess(b:Book):void {
    this.selected = []
    this.expected = b.id
    this.less = true
  }

  private skip(scope:string):void {
    if (scope === 'tags' && !this.selected.length) return
    this.less = false
    this.vm.explore.vote(this.expected,'skip',scope,this.selected)
  }

  private tagChoices():Tag[] {
    return this.vm.shelf.titles[this.expected]?.tags.filter(canVoteOn) ?? []
  }

  private next(step:number):void {
    this.vm.explore.move(step)
    this.scroll.scrollEdge(Edge.Top)
  }

  @Builder
  feedback() {
    Scroll() {
      Column({space:14}) {
        Text('少看哪些内容？').fontSize(22).fontWeight(FontWeight.Bold).fontColor(INK)
        Text(this.vm.shelf.titles[this.expected]?.title ?? '').fontSize(14).fontColor(MUTED)
          .maxLines(2).textOverflow({overflow:TextOverflow.Ellipsis})
        Button('只减少这本').fontColor(INK).backgroundColor(SOFT).width('100%').height(46)
          .onClick(() => this.skip('only'))
        Button('减少相似作品').fontColor(INK).backgroundColor(SOFT).width('100%').height(46)
          .onClick(() => this.skip('similar'))
        if (this.tagChoices().length) {
          Text('或选择要少看的标签').fontSize(15).fontColor(MUTED)
          Flex({wrap:FlexWrap.Wrap}) {
            ForEach(this.tagChoices(),(t:Tag) => {
              Column() {
                Chip({text:t.name,active:this.selected.includes(t.id),color:this.vm.accent,action:() => {
                  this.selected = this.selected.includes(t.id) ? this.selected.filter((n:number) => n !== t.id) :
                    this.selected.concat([t.id])
                }})
              }.constraintSize({maxWidth:'100%'}).margin({right:6,bottom:8})
            },(t:Tag) => t.type + t.id + t.name)
          }.width('100%')
          Button(this.selected.length ? '少看这 ' + this.selected.length + ' 个标签' : '选择标签')
            .fontColor(Color.White).backgroundColor(this.vm.accent).enabled(this.selected.length > 0)
            .width('100%').height(46).onClick(() => this.skip('tags'))
        }
        Button('屏蔽这本作品').backgroundColor(Color.Transparent).fontColor('#EB3856').width('100%')
          .onClick(() => {
            this.less = false
            this.vm.explore.vote(this.expected,'block')
          })
      }.alignItems(HorizontalAlign.Start).width('100%').constraintSize({maxWidth:650})
        .padding({top:30,left:22,right:22,bottom:32})
    }.width('100%').height('100%').align(Alignment.Top)
  }

  private select(i:number):void {
    if (i === 2 && !this.vm.explore.seed) this.vm.navigate('explore-seed')
    else if (i !== this.vm.explore.mode) this.vm.explore.select(i)
  }

  private async reasons():Promise<void> {
    const b = this.vm.explore.book
    const item = this.vm.explore.item
    if (!b || !item || !this.vm.ui) return
    try {
      await this.vm.ui.getPromptAction().showDialog({title:'为什么推荐',message:b.title + '\n\n' +
        item.reason.split('  /  ').join('\n') + '\n\n' + (isLocal(b) ? '来自本机书库' :
          '基于当前来源、作品信息和你的探索偏好，在设备上排序。'),
        buttons:[{text:'好',color:this.vm.accent}]})
    } catch (_) {}
  }

  private side():boolean {
    return this.vm.width >= 680 && this.vm.width > this.vm.height
  }

  private coverWidth():number {
    const w = this.vm.width - (this.vm.wide && !this.vm.topTabs ? (this.vm.width >= 960 && this.vm.height >= 510 ?
      Math.min(228,this.vm.width*0.194)+20 : 92) : 0)
    const h = this.vm.height-(this.vm.wide ? 76 : 64+90)
    if (this.side()) return Math.max(126,Math.min(426,(w-408)*0.86,(h-38)*0.72))
    return Math.max(134,Math.min(496,w*0.71,(h-256)*0.72))
  }

  private at(amount:number):Book | undefined {
    const deck = this.vm.explore.deck
    return this.vm.shelf.titles[deck.cards[deck.index+amount]?.id ?? '']
  }

  private turn(direction:number):void {
    if (this.turning || this.vm.explore.busy) return
    const present = this.vm.explore.item?.id
    if (!present || !this.at(direction) || !this.vm.shelf.settings.reader.turnAnimation) {
      this.drag = 0
      this.next(direction)
      return
    }
    this.turning = true
    this.getUIContext().animateTo({duration:160,curve:Curve.EaseOut,onFinish:() => {
      this.turning = false
      this.drag = 0
      if (present === this.vm.explore.item?.id) this.next(direction)
    }},() => { this.drag = -direction * (this.coverWidth()+18) })
  }

  @Builder
  sourceMenu() {
    Menu() {
      ForEach(MODE_NAMES,(s:string,i:number) => {
        MenuItem({content:s}).selected(this.vm.explore.mode === i).onClick(() => this.select(i))
      },(s:string) => s)
      MenuItem({content:'选择作品找相似'}).onClick(() => this.vm.navigate('explore-seed'))
    }
  }

  @Builder
  moreMenu() {
    Menu() {
      if (this.vm.explore.state.previous.cards.length) {
        MenuItem({content:this.vm.explore.review ? '返回当前批' : '回看上一批'}).onClick(() => this.vm.explore.swap())
      }
      if (this.vm.explore.book) {
        MenuItem({content:'以这本书探索'}).onClick(() => this.vm.explore.select(2,this.vm.explore.book!))
        MenuItem({content:'为什么推荐'}).onClick(() => { this.reasons() })
        MenuItem({content:'查看详情'}).onClick(() => this.vm.detail(this.vm.explore.book!))
        if (!isLocal(this.vm.explore.book!) && !this.vm.explore.book!.downloaded) {
          MenuItem({content:'下载作品'}).onClick(() => this.vm.downloads.queue(this.vm.explore.book!))
        }
      }
      MenuItem({content:'探索偏好'}).onClick(() => this.vm.navigate('explore-options'))
    }
  }

  @Builder
  exploreBar() {
    Stack() {
      Row() {
        Button(this.vm.explore.mode === 2 ? '换书' : '选书').fontSize(14).fontWeight(FontWeight.Medium)
          .height(44).fontColor(INK).backgroundColor(SOFT).systemMaterial(glass(false,true)).padding({left:16,right:16})
          .onClick(() => this.vm.navigate('explore-seed'))
        Blank()
        Row({space:2}) {
          if (this.vm.explore.busy) {
            LoadingProgress().width(22).height(22).color(this.vm.accent).margin({left:11,right:11})
          } else {
            IconButton({icon:this.vm.explore.review ? $r('sys.symbol.arrow_clockwise') : $r('sys.symbol.shuffle'),
              label:this.vm.explore.review ? '返回当前批' : '换一批',action:() => { this.vm.explore.request() }})
          }
          Button({type:ButtonType.Circle}) {
            Row({space:3}) {
              Circle().width(4).height(4).fill(INK)
              Circle().width(4).height(4).fill(INK)
              Circle().width(4).height(4).fill(INK)
            }
          }.width(44).height(44).backgroundColor(Color.Transparent).bindMenu(this.moreMenu).accessibilityText('探索菜单')
        }.backgroundColor(SOFT).borderRadius(22).systemMaterial(glass())
      }.width('100%')
      Button({type:ButtonType.Normal}) {
        Row({space:6}) {
          Text(MODE_NAMES[this.vm.explore.mode]).fontSize(14).fontColor(INK).fontWeight(FontWeight.Bold)
          SymbolGlyph($r('sys.symbol.chevron_down')).fontColor([MUTED]).fontSize(11)
        }
      }.padding(0).width(92).height(44).backgroundColor(Color.Transparent).borderRadius(20)
        .translate({x:this.vm.topTabs ? 154 - this.vm.width/2 : 0})
        .bindMenu(this.sourceMenu).accessibilityText('切换探索模式')
    }.height(this.vm.wide ? 76 : 64).width('100%').padding({left:this.vm.wide ? 26 : 18,right:this.vm.wide ? 26 : 18})
  }

  @Builder
  empty() {
    if (this.vm.explore.busy || this.vm.web.syncing && this.vm.explore.mode === 1) {
      LoadingProgress().color(this.vm.accent).width(42).height(42).margin({top:76,bottom:12})
      Text(this.vm.web.syncing ? '正在同步收藏' : '正在为你挑选').fontSize(15).fontColor(MUTED)
    } else if (this.vm.explore.mode === 1 && !inSection(this.vm.shelf,1).length) {
      Note({text:'先收藏几本感兴趣的作品',hint:'这里会根据收藏挑选新作品，也可以收藏本机漫画来探索书库。',
        tint:this.vm.accent,icon:$r('sys.symbol.heart'),button:this.vm.web.api?.signed ? '同步收藏' : '去发现',
        action:() => {
          if (this.vm.web.api?.signed) this.vm.web.sync()
          else this.vm.tab(0)
        }})
    } else if (this.vm.explore.mode === 2 && !this.vm.explore.seed) {
      Note({text:'选一本作品作为起点',tint:this.vm.accent,button:'选择作品',
        action:() => this.vm.navigate('explore-seed')})
    } else {
      Note({text:'暂时没有新推荐',hint:this.vm.explore.message,icon:$r('sys.symbol.wand_and_stars'),
        tint:this.vm.accent,button:'重新获取',action:() => { this.vm.explore.request() }})
    }
  }

  private distance(i:number):number {
    return Math.min(1,Math.abs(i+this.drag/(this.coverWidth()+18)))
  }

  @Builder
  cover(b:Book) {
    Stack() {
      ForEach([-1,0,1],(i:number) => {
        if (this.at(i) && (i === 0 || this.drag || this.vm.shelf.settings.preloadExplore !== false)) {
          Stack({alignContent:Alignment.TopStart}) {
            Picture({vm:this.vm,book:this.at(i)!})
            if (this.vm.shelf.settings.showLanguages && languages(this.at(i)!).length) {
              Text(languages(this.at(i)!)[0]).fontSize(11).fontColor(Color.White).fontWeight(FontWeight.Bold)
                .padding({left:7,right:7,top:4,bottom:4}).backgroundColor('#A6000000').borderRadius(7).margin(10)
            }
          }.width(this.coverWidth()).height(this.coverWidth()/0.72).borderRadius(16).clip(true)
            .shadow({radius:18,offsetY:9,color:'#33000000'})
            .translate({x:i*(this.coverWidth()+18)+this.drag})
            .scale({x:1-this.distance(i)*0.06,y:1-this.distance(i)*0.06})
            .opacity(Math.min(1,(1-this.distance(i))*2.8)).hitTestBehavior(HitTestMode.None)
        }
      },(i:number) => String(i))
    }.width(this.coverWidth()).height(this.coverWidth()/0.72).accessibilityGroup(true)
      .accessibilityText('作品详情，'+b.title).id('explore-cover').onClick(() => this.vm.detail(b))
      .gesture(PanGesture({direction:PanDirection.Horizontal,distance:9,fingers:1})
        .onActionUpdate((e:GestureEvent) => {
          if (this.turning || this.vm.explore.busy) return
          const span = this.coverWidth()+18
          const move = this.at(e.offsetX > 0 ? -1 : 1) ? 1 : 0.18
          this.drag = clamp(e.offsetX*move,-span,span)
        }).onActionEnd((e:GestureEvent) => {
          if (Math.abs(e.offsetX) > Math.min(58,this.coverWidth()*0.22) || Math.abs(e.velocityX) > 450) {
            this.turn(e.offsetX < 0 ? 1 : -1)
          } else this.getUIContext().animateTo({duration:135},() => { this.drag = 0 })
        }).onActionCancel(() => { this.drag = 0 }))
  }

  @Builder
  info(b:Book) {
    Column({space:7}) {
      Row({space:10}) {
        Text((this.vm.explore.deck.index+1) + ' / ' + this.vm.explore.deck.cards.length)
          .fontColor(MUTED).fontSize(12)
        if (this.vm.explore.message) {
          Text(this.vm.explore.message).fontColor(this.vm.accent).fontSize(12).maxLines(2)
            .textOverflow({overflow:TextOverflow.Ellipsis}).flexShrink(1).onClick(() => { this.vm.explore.request() })
        } else if (this.vm.explore.mode === 2 && this.vm.explore.seed) {
          Text('根据《' + this.vm.explore.seed!.title + '》').fontSize(13).fontColor(MUTED)
            .maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis}).flexShrink(1)
            .onClick(() => this.vm.navigate('explore-seed'))
        } else if (this.vm.explore.privateMode || this.vm.explore.review) {
          Text(this.vm.explore.privateMode ? '无痕' : '上一批').fontColor(MUTED).fontSize(12)
        }
      }
      Row({space:5}) {
        Text(b.title).fontColor(INK).fontSize(this.side() ? 25 : 21).fontWeight(FontWeight.Bold)
          .maxLines(2).textOverflow({overflow:TextOverflow.Ellipsis}).flexShrink(1)
          .textAlign(this.side() ? TextAlign.Start : TextAlign.Center)
        SymbolGlyph($r('sys.symbol.chevron_right')).fontSize(14).fontColor([MUTED])
      }.onClick(() => this.vm.detail(b))
      Text([details(b),b.hasFavoriteCount ? b.favorites + ' 人收藏' : ''].filter((s:string) => !!s).join('  ·  '))
        .fontSize(13).fontColor(MUTED).maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
      if (this.side() && this.vm.height >= 510) {
        Flex({wrap:FlexWrap.Wrap}) {
          ForEach(b.tags.filter((t:Tag) => t.type !== 'artist' && canVoteOn(t)).slice(0,5),(t:Tag) => {
            Text(t.name).fontColor(MUTED).fontSize(12).padding({left:10,right:10,top:5,bottom:5})
              .backgroundColor(SOFT).borderRadius(12).maxLines(1).textOverflow({overflow:TextOverflow.Ellipsis})
              .margin({right:7,bottom:7})
          },(t:Tag) => t.id + t.type + t.name)
        }.margin({top:5})
      }
    }.width('100%').alignItems(this.side() ? HorizontalAlign.Start : HorizontalAlign.Center)
      .constraintSize({minHeight:this.side() && this.vm.height > 490 ? 164 : 99}).justifyContent(FlexAlign.Center)
  }

  @Builder
  reaction(icon:Resource,caption:string,on:boolean,action:() => void) {
    Button({type:ButtonType.Normal}) {
      Row({space:5}) {
        SymbolGlyph(icon).fontSize(18).fontColor([on ? this.vm.accent : MUTED])
        Text(caption).fontSize(14).fontColor(on ? this.vm.accent : MUTED).fontWeight(FontWeight.Medium)
      }
    }.height(44).layoutWeight(1).borderRadius(14).padding(0).backgroundColor(Color.Transparent)
      .accessibilityText(caption).onClick(() => action())
  }

  @Builder
  actions(b:Book) {
    Column({space:8}) {
      Row({space:6}) {
        if (!this.vm.explore.privateMode) {
          this.reaction(this.vm.explore.reaction(b.id) === 'skip' ? $r('sys.symbol.hand_thumbsdown_fill') :
            $r('sys.symbol.hand_thumbsdown'),'少看',this.vm.explore.reaction(b.id) === 'skip',() => this.showLess(b))
        }
        this.reaction(this.vm.record(b).laterAt ? $r('sys.symbol.clock_fill') : $r('sys.symbol.clock'),
          this.vm.record(b).laterAt ? '已加入' : '待读',!!this.vm.record(b).laterAt,() => this.vm.toggleLater(b))
        if (!this.vm.explore.privateMode) {
          this.reaction(this.vm.explore.reaction(b.id) === 'like' ? $r('sys.symbol.hand_thumbsup_fill') :
            $r('sys.symbol.hand_thumbsup'),'多看',this.vm.explore.reaction(b.id) === 'like',() => this.vm.explore.vote(b.id,'like'))
        }
      }.width('100%').constraintSize({maxWidth:390})
      Row({space:9}) {
        IconButton({icon:$r('sys.symbol.chevron_left'),label:'上一本',bg:SOFT,glyphSize:18,
          action:() => this.turn(-1)}).opacity(this.vm.explore.deck.index ||
            (!this.vm.explore.review && this.vm.explore.state.previous.cards.length) ? 1 : 0.4)
          .enabled(!!this.vm.explore.deck.index || (!this.vm.explore.review && !!this.vm.explore.state.previous.cards.length))
        Button({type:ButtonType.Capsule}) {
          Row({space:7}) {
            SymbolGlyph($r('sys.symbol.book_open_fill')).fontSize(19).fontColor([Color.White])
            Text(this.vm.record(b).page ? '继续阅读' : '阅读').fontColor(Color.White).fontSize(16)
              .fontWeight(FontWeight.Bold).maxLines(1)
          }
        }.height(48).layoutWeight(1).padding(0).backgroundColor(this.vm.accent)
          .onClick(() => this.vm.read(b))
        IconButton({icon:this.vm.record(b).favorite ? $r('sys.symbol.heart_fill') : $r('sys.symbol.heart'),
          label:this.vm.record(b).favorite ? '取消收藏' : '收藏',glyphSize:19,bg:SOFT,
          color:this.vm.record(b).favorite ? this.vm.accent : INK,action:() => this.vm.toggleFavorite(b)})
        IconButton({icon:$r('sys.symbol.chevron_right'),label:'下一本',bg:SOFT,glyphSize:18,
          action:() => this.turn(1)})
      }.width('100%')
    }.width('100%').constraintSize({maxWidth:440})
  }

  @Builder
  stage(b:Book) {
    if (this.side()) {
      Row({space:32}) {
        this.cover(b)
        Column({space:this.vm.height > 500 ? 32 : 8}) {
          this.info(b)
          this.actions(b)
        }.layoutWeight(1).constraintSize({maxWidth:410})
      }.width('100%').justifyContent(FlexAlign.Center).padding({left:20,right:20,top:12,bottom:18})
    } else {
      Column({space:17}) {
        this.cover(b)
        this.info(b)
        this.actions(b)
      }.width('100%').constraintSize({maxWidth:600}).padding({left:19,right:19,top:14,bottom:18})
    }
  }

  build() {
    Column() {
      this.exploreBar()
      Scroll(this.scroll) {
        Column() {
          if (this.vm.explore.book && this.vm.explore.item) {
            ForEach([this.vm.explore.item!.id],(id:string) => {
              Column() { this.stage(this.vm.shelf.titles[id]) }
                .width('100%').onVisibleAreaChange([0,0.25],(up:boolean,ratio:number) => {
                  this.vm.explore.display(id,ratio >= 0.25)
                })
            },(id:string) => id)
          } else {
            this.empty()
          }
        }.width('100%')
      }.layoutWeight(1).width('100%').align(Alignment.Center).scrollBar(BarState.Off)
        .margin({bottom:this.vm.wide ? 0 : 88})
    }.width('100%').height('100%').backgroundColor(BASE)
      .bindSheet($$this.less,this.feedback(),{height:SheetSize.LARGE,dragBar:true,showClose:true,backgroundColor:BASE})
  }
}

@ComponentV2
export struct SeedPage {
  @Require @Param vm:LibraryModel
  @Local filter:string = ''
  @Local group:number = 0
  @Local matches:Book[] = []
  @Local limit:number = 24

  aboutToAppear():void {
    this.refresh()
    if (!this.matches.length) {
      this.group = inSection(this.vm.shelf,1).length ? 1 : 2
      this.refresh()
    }
  }

  private refresh():void {
    this.limit = 24
    this.matches = inSection(this.vm.shelf,[5,1,3,2][this.group],this.filter)
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'选择探索起点',back:true})
      TextInput({text:this.filter,placeholder:'搜索标题、作者或编号'}).width('91%').height(44)
        .onChange((s:string) => { this.filter = s; this.refresh() })
      Row({space:5}) {
        ForEach(['历史','收藏','本机','待读'],(s:string,i:number) => {
          Chip({text:s,active:i === this.group,color:this.vm.accent,action:() => {
            this.group = i
            this.refresh()
          }})
        },(s:string) => s)
      }.margin({top:12,bottom:10})
      if (this.vm.explore.privateMode) {
        Note({text:'无痕期间不保存起点',hint:'关闭无痕并启用历史后，可选择要参考的作品。',tint:this.vm.accent})
      } else if (!this.matches.length) {
        Note({text:'这里没有匹配作品',hint:'也可在任意作品详情的更多菜单中选择“从这本开始探索”。',
          button:'去发现',action:() => this.vm.tab(0),tint:this.vm.accent})
      } else {
        List({space:8}) {
          ForEach(this.matches.slice(0,this.limit),(b:Book) => {
            ListItem() {
              Row({space:13}) {
                Picture({vm:this.vm,book:b}).width(48).height(69).borderRadius(8).clip(true)
                Column({space:5}) {
                  Text(b.title).fontColor(INK).fontWeight(FontWeight.Medium).fontSize(16).maxLines(2)
                    .textOverflow({overflow:TextOverflow.Ellipsis})
                  Text(details(b)).fontSize(13).fontColor(MUTED).maxLines(1)
                }.alignItems(HorizontalAlign.Start).layoutWeight(1)
                SymbolGlyph($r('sys.symbol.wand_and_stars')).fontColor([this.vm.accent]).fontSize(19)
              }.width('100%').padding(12).backgroundColor(CARD).borderRadius(16)
                .onClick(() => this.vm.explore.select(2,b))
            }
          },(b:Book) => b.id)
          if (this.matches.length > this.limit) {
            ListItem() {
              Button('显示更多').width('100%').backgroundColor(SOFT).fontColor(INK)
                .onClick(() => { this.limit += 30 })
            }
          }
        }.width('93%').constraintSize({maxWidth:650}).layoutWeight(1).padding({bottom:15})
      }
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
