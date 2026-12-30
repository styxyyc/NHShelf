import { picker } from '@kit.CoreFileKit'
import { util } from '@kit.ArkTS'
import { FileSource, encoded, writeFile } from '../storage/Files'
import { ruleDocument, previewRules } from '../core/RuleExchange'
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
    if (old.some((s:SavedRule) => s.name.trim().toLowerCase() === name.toLowerCase())) {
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

  private async exchangeRules(exporting:boolean):Promise<void> {
    const vm = this.vm
    if (!vm.ui || !vm.context || vm.incognito) return
    const shelf = vm.shelf
    const token = vm.routeToken
    const active = ():boolean => vm.shelf === shelf && vm.routeToken === token && !vm.incognito && vm.screen === 'smart'
    const limit = 4 * 1024 * 1024
    try {
      const data = ruleDocument(exporting ? shelf.smartRules ?? [] : [])
      const count = data.rules.length
      if (exporting && count === 0) {
        vm.toast('没有符合交换格式的规则')
        return
      }
      const dialog = new picker.DocumentViewPicker(vm.context)
      const paths = exporting ? await dialog.save({newFileNames:['NHShelf-rules.json']}) :
        await dialog.select({maxSelectNumber:1,fileSuffixFilters:['筛选规则|.json']})
      if (!paths.length || !active()) return
      const old = shelf.smartRules ?? []
      if (exporting) {
        const bytes = encoded(JSON.stringify(data))
        if (bytes.byteLength > limit) throw new Error('规则文件过大')
        writeFile(paths[0],bytes)
        vm.toast('已导出 ' + count + ' 条，跳过 ' + (old.length - count) + ' 条')
        return
      }
      const input = new FileSource(paths[0])
      let text = ''
      try {
        if (input.length > limit) throw new Error('规则文件过大')
        text = util.TextDecoder.create('utf-8',{fatal:true}).decodeToString(input.read(0,input.length))
      } finally { input.close() }
      const plan = previewRules(text,old)
      const summary = '新增 ' + plan.additions.length + ' 条，同名跳过 ' + plan.conflicts + ' 条，不支持 ' + plan.unsupported + ' 条'
      if (!plan.additions.length) {
        vm.toast(summary)
        return
      }
      const lines = plan.additions.map((item:SavedRule) => {
        const r = item.rule
        const state = ['全部','未读','在读','已读'][states.indexOf(r.state)]
        return item.name + ' · ' + [state,r.query,r.language,r.minPages ? '至少 ' + r.minPages + ' 页' : '']
          .filter((part:string) => part.length > 0).join(' · ')
      })
      const choice = await vm.ui.getPromptAction().showDialog({
        title:'导入筛选规则', message:summary + '\n\n' + lines.join('\n'),
        buttons:[{text:'取消',color:MUTED},{text:'确认导入',color:vm.accent}]
      })
      if (choice.index !== 1 || !active()) return
      const current = shelf.smartRules ?? []
      const names = new Set<string>(current.map((item:SavedRule) => item.name.trim().toLowerCase()))
      shelf.smartRules = current.concat(plan.additions.filter((item:SavedRule) => !names.has(item.name.trim().toLowerCase())))
      if (!vm.persist(false)) shelf.smartRules = current
    } catch (_) {
      if (active()) vm.toast(exporting ? '导出失败，请检查文件权限和大小' : '规则文件无效、版本不支持或超过 4 MiB')
    }
  }

  @Builder
  savedMenu() {
    Menu() {
      MenuItem({content:'导入规则…'}).onClick(() => { this.exchangeRules(false) })
      MenuItem({content:'导出规则…'}).enabled((this.vm.shelf.smartRules?.length ?? 0) > 0)
        .onClick(() => { this.exchangeRules(true) })
      ForEach(this.vm.shelf.smartRules ?? [], (s:SavedRule) => {
        MenuItem({content:s.name}).onClick(() => this.applyRule(s.rule))
      },(s:SavedRule) => s.name)
      if ((this.vm.shelf.smartRules?.length ?? 0) > 0) {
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
          Button('更多').fontSize(13).fontColor(INK).backgroundColor(SOFT)
            .bindMenu(this.savedMenu)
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
