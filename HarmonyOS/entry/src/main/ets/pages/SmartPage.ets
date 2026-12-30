import { LibraryModel } from '../state/LibraryModel'
import { Book, SavedRule, SmartRule } from '../core/Models'
import { smartBooks } from '../core/SmartShelf'
import { calculate } from '../core/DiscoveryCore'
import { BarTitle, CARD, INK, MUTED, SOFT } from '../ui/Elements'
import { BookGrid } from '../ui/BookViews'

const states:string[] = ['all','unread','reading','finished']

@ComponentV2
export struct SmartPage {
  @Require @Param vm: LibraryModel
  @Local rule: SmartRule = new SmartRule()
  @Local results: Book[] = []
  @Local error: boolean = false
  @Local saving: boolean = false
  @Local name: string = ''
  @Local pending: boolean = false
  private timer: number = -1

  aboutToAppear():void { this.applyRule(this.vm.smartRule) }
  aboutToDisappear():void { clearTimeout(this.timer) }

  private applyRule(rule:SmartRule):void {
    clearTimeout(this.timer)
    this.rule = rule
    this.vm.smartRule = rule
    this.pending = true
    this.timer = setTimeout(() => {
      try {
        this.results = smartBooks(this.vm.shelf, rule, calculate)
        this.error = false
      } catch (_) {
        this.results = []
        this.error = true
      }
      this.pending = false
    },180)
  }

  private change(state:string, query:string, language:string, pages:number):void {
    const rule:SmartRule = {state:state,query:query,language:language,minPages:pages}
    this.applyRule(rule)
  }

  private save():void {
    const name = this.name.trim()
    const old = this.vm.shelf.smartRules ?? []
    if (!name || this.vm.incognito) return
    if (old.some((s:SavedRule) => s.name === name)) {
      this.vm.toast('规则名称已存在')
      return
    }
    const entry:SavedRule = {name:name,rule:this.rule}
    this.vm.shelf.smartRules = old.concat([entry])
    if (!this.vm.persist(false)) {
      this.vm.shelf.smartRules = old
      return
    }
    this.saving = false
    this.name = ''
    this.vm.toast('筛选规则已保存')
  }

  @Builder
  savedMenu() {
    Menu() {
      ForEach(this.vm.shelf.smartRules ?? [], (s:SavedRule) => {
        MenuItem({content:s.name}).onClick(() => this.applyRule(s.rule))
      },(s:SavedRule) => s.name)
      MenuItem({content:'移除规则'}) {
        Menu() {
          ForEach(this.vm.shelf.smartRules ?? [], (s:SavedRule) => {
            MenuItem({content:s.name}).onClick(() => {
              const old = this.vm.shelf.smartRules ?? []
              this.vm.shelf.smartRules = old.filter((item:SavedRule) => item.name !== s.name)
              if (!this.vm.persist(false)) this.vm.shelf.smartRules = old
            })
          },(s:SavedRule) => s.name)
        }
      }
    }
  }

  build() {
    Column({space:8}) {
      BarTitle({vm:this.vm,title:'智能筛选',back:true})
      Row({space:4}) {
        ForEach(['全部','未读','在读','已读'],(label:string,i:number) => {
          Button(label).layoutWeight(1).height(34).fontSize(14)
            .backgroundColor(this.rule.state === states[i] ? this.vm.accent : CARD)
            .fontColor(this.rule.state === states[i] ? Color.White : INK)
            .onClick(() => this.change(states[i],this.rule.query,this.rule.language,this.rule.minPages))
        },(label:string) => label)
      }.width('100%')
      Search({value:this.rule.query,placeholder:'标题或作者'}).maxLength(256).backgroundColor(CARD)
        .onChange((s:string) => this.change(this.rule.state,s,this.rule.language,this.rule.minPages))
      Row({space:8}) {
        TextInput({text:this.rule.language,placeholder:'语言（精确匹配）'}).layoutWeight(1).maxLength(48)
          .onChange((s:string) => this.change(this.rule.state,this.rule.query,s,this.rule.minPages))
        TextInput({text:this.rule.minPages ? String(this.rule.minPages) : '',placeholder:'最少页数'})
          .type(InputType.Number).maxLength(6).layoutWeight(1)
          .onChange((s:string) => this.change(this.rule.state,this.rule.query,this.rule.language,Number(s)))
      }.width('100%')
      Row() {
        Text(this.pending ? '筛选中…' : this.error ? '筛选不可用' : this.results.length + ' 本')
          .fontColor(MUTED).fontSize(13).layoutWeight(1)
        if (!this.vm.incognito) {
          Button('已保存').fontSize(13).fontColor(INK).backgroundColor(SOFT)
            .enabled((this.vm.shelf.smartRules?.length ?? 0) > 0).bindMenu(this.savedMenu)
          Button(this.saving ? '取消' : '保存').fontSize(13).fontColor(this.vm.accent).backgroundColor(SOFT)
            .onClick(() => { this.saving = !this.saving })
        }
        Button('重置').fontSize(13).backgroundColor(SOFT).fontColor(INK)
          .onClick(() => this.applyRule(new SmartRule()))
      }.width('100%')
      if (this.saving && !this.vm.incognito) {
        Row({space:8}) {
          TextInput({text:this.name,placeholder:'规则名称'}).maxLength(48).layoutWeight(1)
            .onChange((s:string) => { this.name = s })
          Button('确定').backgroundColor(this.vm.accent).enabled(this.name.trim().length > 0)
            .onClick(() => this.save())
        }
      }
      if (!this.pending && this.results.length > 0) {
        BookGrid({vm:this.vm,items:this.results,list:this.vm.shelf.settings.list,
          density:this.vm.shelf.settings.density,marker:JSON.stringify(this.rule)}).layoutWeight(1)
      } else if (!this.pending) {
        Text(this.error ? '请检查内核版本' : '没有匹配的作品').fontColor(MUTED).margin({top:24})
      }
    }.width('100%').height('100%').padding({left:16,right:16})
  }
}
