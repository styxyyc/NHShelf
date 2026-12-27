import { LibraryModel } from '../state/LibraryModel'
import { Account } from '../core/Snapshot'
import { BarTitle, IconButton, SectionTitle, Chip, INK, MUTED, CARD, BASE, SOFT } from '../ui/Elements'

@ComponentV2
export struct AccountsPage {
  @Require @Param vm: LibraryModel
  @Local secret: string = ''

  @Monitor('vm.onScreen')
  clearOnHide():void {
    if (!this.vm.onScreen) this.secret = ''
  }

  aboutToDisappear(): void {
    this.secret = ''
  }

  private login(): void {
    if (this.vm.web.connecting || !this.secret.trim()) return
    const input = this.secret
    this.secret = ''
    this.vm.web.connect(input)
  }

  private users(): Account[] {
    return this.vm.revision >= 0 ? this.vm.store.accounts.users : []
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'书库与账号',back:true})
      Scroll() {
        Column({space:10}) {
          ForEach(this.users(), (user: Account) => {
            Row({space: 8}) {
              Row({space:14}) {
                if (this.vm.web.active.id === user.id && this.vm.web.avatar) {
                  Image(this.vm.web.avatar).width(44).height(44).borderRadius(22)
                } else {
                  Stack() { SymbolGlyph($r('sys.symbol.person')).fontColor([this.vm.accent]).fontSize(21) }
                    .backgroundColor(SOFT).width(44).height(44).borderRadius(22)
                }
                Column({space:4}) {
                  Text(user.name).fontSize(16).fontColor(INK).fontWeight(FontWeight.Medium).maxLines(1)
                  Text(user.id === 'guest' ? '本机访客书库' : '独立书架、下载和挂载').fontSize(12).fontColor(MUTED)
                }.layoutWeight(1).alignItems(HorizontalAlign.Start)
                if (this.vm.web.active.id === user.id) {
                  SymbolGlyph($r('sys.symbol.checkmark_circle')).fontSize(20).fontColor([this.vm.accent])
                } else {
                  Text('切换').fontColor(this.vm.accent).fontSize(14)
                }
              }.layoutWeight(1).onClick(() => {
                if (this.vm.web.active.id !== user.id && !this.vm.web.connecting) this.vm.web.switchTo(user)
              })
              if (user.id !== 'guest') {
                IconButton({icon:$r('sys.symbol.minus'),label:'移除登录',color:MUTED,glyphSize:17,
                  action: () => { this.vm.web.signOut(user) }})
              }
            }.width('100%').padding(13).backgroundColor(CARD).borderRadius(18)
          },(user:Account) => user.id + '-' + user.name)
          if (this.vm.web.active.id !== 'guest') {
            SectionTitle({text:'收藏与头像'})
            Column({space: 12}) {
              Row() {
                Text('自动同步收藏').fontColor(INK).fontSize(16).layoutWeight(1)
                Toggle({type:ToggleType.Switch,isOn:this.vm.shelf.settings.autoSync})
                  .selectedColor(this.vm.accent).onChange((v:boolean) => {
                    this.vm.shelf.settings.autoSync = v
                    this.vm.persist(false)
                    if (v) this.vm.web.sync(false)
                  })
              }.width('100%')
              Row({space:10}) {
                Chip({text:this.vm.web.syncing ? '同步中' : '同步收藏',symbol:$r('sys.symbol.arrow_2_circlepath'),
                  action: () => { this.vm.web.sync() }})
                Chip({text:'更新头像',symbol:$r('sys.symbol.person'),action: () => { this.vm.web.refreshAvatar() }})
              }
              Text(this.vm.web.syncHint || (this.vm.shelf.lastSync ?
                '上次同步  ' + new Date(this.vm.shelf.lastSync).toLocaleString() : '尚未同步'))
                .fontColor(MUTED).fontSize(13)
            }.alignItems(HorizontalAlign.Start).width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
          }
          SectionTitle({text:'添加或更新账号'})
          Column({space:14}) {
            Text('在 nhentai.net 的账号设置中创建 API Key，复制后返回这里验证。')
              .fontColor(INK).fontSize(15).lineHeight(22)
            Button('在官网登录并获取 API Key').backgroundColor(SOFT).fontColor(this.vm.accent).width('100%')
              .onClick(() => { this.vm.web.openOfficial() })
            TextInput({text:this.secret,placeholder:'输入 API Key'}).type(InputType.Password).showPasswordIcon(true)
              .enableAutoFill(false).copyOption(CopyOptions.None).maxLength(544).showCounter(false)
              .onChange((s:string) => { this.secret = s }).onSubmit(() => this.login())
            if (this.vm.web.loginIssue) {
              Text(this.vm.web.loginIssue).fontSize(14).fontColor(this.vm.accent)
            }
            Button(this.vm.web.connecting ? '正在验证' : '验证并连接').fontColor(Color.White)
              .backgroundColor(this.vm.accent).width('100%').height(46)
              .enabled(!this.vm.web.connecting && !!this.secret.trim()).onClick(() => this.login())
          }.padding(18).width('100%').backgroundColor(CARD).borderRadius(18)
          Text('密码只在官网输入。密钥仅用于原站 API，并由本机安全存储保管。移除登录信息后仍会保留本机书库。')
            .fontColor(MUTED).fontSize(13).lineHeight(21).margin({left:6,right:6,bottom:28})
        }.width('100%').constraintSize({maxWidth:680}).padding({left:16,right:16}).alignItems(HorizontalAlign.Start)
      }.width('100%').layoutWeight(1).scrollBar(BarState.Off)
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
