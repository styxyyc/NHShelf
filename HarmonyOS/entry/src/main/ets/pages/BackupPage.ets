import { picker } from '@kit.CoreFileKit'
import { LibraryModel, issue } from '../state/LibraryModel'
import { ACCENTS, formatBytes } from '../core/Models'
import { BackupTarget, Audit, Restored } from '../backup/BackupFiles'
import { recoveryCode } from '../backup/Envelope'
import { BackupWorker, commitRestore } from '../backup/BackupWorker'
import { BarTitle, SectionTitle, Chip, INK, MUTED, CARD, SOFT, BASE } from '../ui/Elements'

@ComponentV2
export struct BackupPage {
  @Require @Param vm:LibraryModel
  @Local exporting:boolean = true
  @Local folder:boolean = false
  @Local offline:boolean = false
  @Local settings:boolean = false
  @Local recovery:string = ''
  @Local reveal:boolean = false
  @Local recorded:boolean = false
  @Local message:string = ''
  @Local choosing:boolean = false
  @Local report?:Audit
  @Local selected?:BackupTarget
  private worker:BackupWorker = new BackupWorker()

  @Monitor('vm.onScreen')
  privacy():void {
    if (!this.vm.onScreen) this.clearKey()
  }

  aboutToDisappear():void { this.clearKey() }

  private clearKey():void {
    this.recovery = ''
    this.recorded = false
    this.reveal = false
    this.report = undefined
  }

  private reset():void {
    this.clearKey()
    this.selected = undefined
    this.offline = false
    this.message = ''
    this.settings = false
  }

  private generate():void {
    this.clearKey()
    this.message = ''
    try {
      this.recovery = recoveryCode()
      this.reveal = true
    } catch (_) {
      this.message = '系统未能生成恢复码，请重试'
    }
  }

  private async choose():Promise<void> {
    if (!this.vm.context || this.vm.busy || this.choosing) return
    const vm = this.vm
    const shelf = vm.shelf
    const code = this.recovery
    const saving = this.exporting
    if (saving && (!code || !this.recorded)) return
    const target = new BackupTarget()
    target.owner = shelf.owner
    target.root = vm.store.root
    target.offline = this.offline
    target.folder = this.folder
    this.choosing = true
    this.selected = undefined
    this.message = ''
    this.clearKey()
    try {
      const dialog = new picker.DocumentViewPicker(this.vm.context)
      const paths = this.folder ? await dialog.select({maxSelectNumber:1,selectMode:picker.DocumentSelectMode.FOLDER}) :
        saving ? await dialog.save({newFileNames:['用户数据.nhbackup']}) :
        await dialog.select({maxSelectNumber:1,fileSuffixFilters:['书库索引|.nhbackup']})
      if (!paths.length || shelf !== vm.shelf || vm.screen !== 'backup' || vm.busy) return
      target.uri = paths[0].replace(/\/$/,'')
      if (saving) await this.process('save',target,code)
      else this.selected = target
    } catch (_) {
      this.message = '未能选择位置，请检查系统授权'
    } finally {
      this.choosing = false
    }
  }

  private async process(action:string,target:BackupTarget,code:string):Promise<void> {
    const vm = this.vm
    if (vm.busy || !code.trim() || vm.screen !== 'backup') return
    const old = vm.shelf
    if (old.owner !== target.owner || vm.store.root !== target.root) return
    if (action !== 'save' && (!vm.web.canRestore() || vm.downloads.active ||
      old.transfers.some(t => t.state === 'queued' || t.state === 'running' || t.state === 'checking'))) {
      this.message = '请先暂停下载并等同步完成，再恢复书库'
      return
    }
    const check = this.report
    if (action === 'restore' && !check) return
    this.message = ''
    vm.percent = 0
    vm.busy = action === 'save' ? '正在备份书库' : action === 'check' ? '核对恢复码和文件' : '正在校验并恢复漫画'
    vm.backupActive = true
    vm.cancelBackup = () => this.worker.cancel()
    try {
      const output = await this.worker.run(action,target,old,code,(done:number,total:number) => {
        vm.percent = Math.min(99,Math.floor(done*100/Math.max(1,total)))
      },check,this.settings)
      if (action === 'save') {
        const saved = JSON.parse(output) as Audit
        this.message = '已备份 ' + saved.count + ' 个书目，' + saved.copies + ' 个漫画文件，共 ' + formatBytes(saved.bytes) +
          (saved.name ? '。新文件夹 ' + saved.name : '')
        this.clearKey()
      } else if (action === 'check') {
        if (this.recovery && vm.onScreen) this.report = JSON.parse(output) as Audit
      } else if (check) {
        const restored = JSON.parse(output) as Restored
        commitRestore(vm.store,old,check,restored)
        this.reset()
        this.message = '已合并 ' + restored.count + ' 个书目，新增 ' + restored.fresh.length + ' 个漫画文件。' +
          (restored.missing ? restored.missing + ' 本缺少原件，已保留记录。' : '')
        vm.explore.bind()
        vm.web.latest.ignored = vm.shelf.settings.ignore
        vm.downloads.refresh()
        vm.section = vm.shelf.section
        vm.sort = vm.shelf.settings.shelfSort ?? 0
        vm.accent = ACCENTS[vm.shelf.settings.accent] ?? ACCENTS[0]
        vm.applyTheme()
        vm.update()
      }
    } catch (error) {
      this.report = undefined
      this.message = issue(error as Error,'操作未完成。请检查授权、空间、恢复码与文件完整性。')
      if (action === 'save' && target.folder) this.message += ' 新目录可能有部分未加密的漫画副本。'
    } finally {
      vm.cancelBackup = undefined
      vm.backupActive = false
      vm.busy = ''
      vm.percent = 0
    }
  }

  @Builder
  note(text:string) {
    Text(text).fontColor(MUTED).fontSize(13).lineHeight(20).width('100%')
  }

  @Builder
  option(label:string,value:boolean,change:(v:boolean) => void) {
    Row({space:12}) {
      Text(label).fontSize(15).fontColor(INK).layoutWeight(1)
      Toggle({type:ToggleType.Switch,isOn:value}).selectedColor(this.vm.accent)
        .accessibilityText(label).onChange((v:boolean) => change(v))
    }.width('100%')
  }

  @Builder
  save() {
    Column({space:13}) {
      if (!this.recovery) {
        Text('恢复码').fontSize(17).fontWeight(FontWeight.Medium).fontColor(INK)
        this.note('每次备份都会使用新恢复码。请单独保管，退出或切换到后台后应用不再显示。丢失后无法找回。')
        Button('生成恢复码').width('100%').backgroundColor(this.vm.accent).fontColor(Color.White)
          .onClick(() => this.generate())
      } else {
        Row() {
          Text('本次恢复码').fontSize(17).fontColor(INK).layoutWeight(1)
          Button(this.reveal ? '隐藏' : '显示').fontColor(this.vm.accent).backgroundColor(SOFT).fontSize(14)
            .onClick(() => { this.reveal = !this.reveal })
        }.width('100%')
        if (this.reveal) {
          Text(this.recovery).fontSize(16).fontColor(INK).fontFamily('monospace').wordBreak(WordBreak.BREAK_ALL)
            .padding(12).width('100%').backgroundColor(SOFT).borderRadius(12).copyOption(CopyOptions.LocalDevice)
            .privacySensitive(true)
        }
        this.note('长按可复制到本机剪贴板。请单独保存，避免与备份一起转发。')
        this.option('已单独保存恢复码',this.recorded,(v:boolean) => { this.recorded = v })
        Button(this.folder ? '选择目标文件夹并备份' : '保存加密索引').width('100%').enabled(this.recorded)
          .backgroundColor(this.recorded ? this.vm.accent : SOFT).fontColor(this.recorded ? Color.White : MUTED)
          .onClick(() => { this.choose() })
      }
    }.alignItems(HorizontalAlign.Start).width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
  }

  @Builder
  load() {
    Column({space:12}) {
      this.note(this.folder ? '请选择直接包含“用户数据.nhbackup”和“导入作品”的目录。' :
        '支持原版 .nhbackup。只有索引时，未找到原文件的本机漫画会保留记录并暂时隐藏。')
      Button(this.selected ? '重新选择' : this.folder ? '选择备份文件夹' : '选择 .nhbackup 文件')
        .backgroundColor(this.selected ? SOFT : this.vm.accent).fontColor(this.selected ? this.vm.accent : Color.White)
        .width('100%').onClick(() => { this.choose() })
      if (this.selected) {
        TextInput({text:this.recovery,placeholder:'输入 44 位恢复码'}).type(InputType.Password).enableAutoFill(false)
          .showPasswordIcon(true).maxLength(80).showCounter(false).copyOption(CopyOptions.None)
          .onChange((s:string) => { this.recovery = s; this.report = undefined })
        if (this.report) {
          Text('将合并 ' + this.report.count + ' 个书目').fontColor(INK).fontSize(18).fontWeight(FontWeight.Bold)
          this.note('将新增 ' + this.report.copies + ' 个文件，约 ' + formatBytes(this.report.bytes) + '。' +
            (this.report.missing ? this.report.missing + ' 本缺少原件，保留记录并隐藏。' : '') +
            (this.report.skipped ? '忽略 ' + this.report.skipped + ' 个挂载或示例条目。' : '') +
            '保留本机文件，使用较新的阅读位置，合并收藏与书签。')
          this.option('同时恢复外观与阅读等设置',this.settings,(v:boolean) => { this.settings = v })
          Button('确认合并到当前书库').width('100%').backgroundColor(this.vm.accent).fontColor(Color.White)
            .onClick(() => { this.process('restore',this.selected!,this.recovery) })
        } else {
          Button('检查备份').width('100%').backgroundColor(SOFT).fontColor(this.vm.accent)
            .enabled(this.recovery.trim().length > 0).onClick(() => { this.process('check',this.selected!,this.recovery) })
        }
      }
    }.alignItems(HorizontalAlign.Start).width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
  }

  build() {
    Column() {
      BarTitle({vm:this.vm,title:'备份与恢复',back:true})
      Scroll() {
        Column({space:15}) {
          Row({space:8}) {
            Chip({text:'备份',active:this.exporting,color:this.vm.accent,action:() => { this.reset(); this.exporting = true }})
            Chip({text:'恢复',active:!this.exporting,color:this.vm.accent,action:() => { this.reset(); this.exporting = false }})
          }.width('100%')
          SectionTitle({text:this.vm.web.active.id === 'guest' ? '访客书库' : this.vm.web.active.name})
          Column({space:10}) {
            Text('加密书库索引').fontColor(INK).fontWeight(FontWeight.Medium).fontSize(17)
            this.note('包括阅读记录、收藏、书签、偏好与探索数据。只允许同一书库恢复。不会带入账号凭据、挂载权限或下载任务。')
            if (this.vm.volumes.folderSupported()) {
              this.option('使用文件夹并包含导入作品',this.folder,(v:boolean) => { this.reset(); this.folder = v })
              if (this.folder) {
                this.option('同时包含已下载的漫画',this.offline,(v:boolean) => { this.reset(); this.offline = v })
                this.note('文件夹中的漫画是未加密的 CBZ。请选择可信位置。每次备份都会创建新目录。')
              }
            }
          }.alignItems(HorizontalAlign.Start).width('100%').padding(16).backgroundColor(CARD).borderRadius(18)
          if (this.exporting) { this.save() } else { this.load() }
          if (this.message) { this.note(this.message) }
        }.width('100%').constraintSize({maxWidth:680}).alignItems(HorizontalAlign.Start).padding(16).enabled(!this.choosing)
      }.layoutWeight(1).width('100%').align(Alignment.Top)
    }.width('100%').height('100%').backgroundColor(BASE)
  }
}
