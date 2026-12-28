import { life, Step, diagnostic } from '../state/Lifecycle'

// 不导入书库、联网、实况窗或常规页面组件。首页尚未装载时也能独立显示。
@ComponentV2
export struct StartupPanel {
  @Param initial: string = ''
  @Local detail: string = ''
  @Local moving: boolean = false
  @Local fault: string = ''
  private attached: boolean = false
  private stopListening?: () => void
  private pending: number = -1
  private sequence: number = 0

  aboutToAppear(): void {
    this.attached = true
    this.detail = this.initial
    if (this.detail) this.checkFault()
  }

  private async checkFault(): Promise<void> {
    try {
      const module = await import('../state/CrashEvent')
      if (!this.attached || this.moving) return
      this.stopListening = module.listenFault((summary: string) => {
        if (this.attached) this.fault = summary
      })
    } catch (_) {}
  }

  aboutToDisappear(): void {
    this.attached = false
    this.stopListening?.()
    this.stopListening = undefined
    ++this.sequence
    this.cancel()
  }

  private cancel(): void {
    if (this.pending >= 0) clearTimeout(this.pending)
    this.pending = -1
  }

  private async open(local: boolean): Promise<void> {
    if (this.moving) return
    this.moving = true
    this.cancel()
    const turn = ++this.sequence
    life().attempt(local)
    this.pending = setTimeout(() => {
      if (turn !== this.sequence) return
      this.detail = 'B10-03-WAIT'
      this.moving = false
    }, 8000)
    try {
      await this.getUIContext().getRouter().replaceUrl({ url: 'pages/Index' })
    } catch (e) {
      if (turn !== this.sequence) return
      this.cancel()
      this.detail = diagnostic(Step.Page, e as Error)
      this.moving = false
    }
  }

  @Builder
  recovery() {
    Column({ space: 12 }) {
      Text('未能完成启动').fontSize(23).fontWeight(FontWeight.Bold).fontColor($r('app.color.ink'))
      Text('可以先打开本机书架，暂不连接网站。书库和阅读记录会保留。')
        .fontSize(15).lineHeight(23).fontColor($r('app.color.muted')).textAlign(TextAlign.Center)
      Button('打开本机书架').width('100%').height(48).fontSize(16).fontWeight(FontWeight.Medium)
        .backgroundColor('#E72950').fontColor(Color.White).margin({ top: 12 }).id('recovery-local')
        .enabled(!this.moving).onClick(() => { this.open(true) })
      Button('重新启动').width('100%').height(48).fontSize(16).fontWeight(FontWeight.Medium)
        .backgroundColor($r('app.color.soft')).fontColor($r('app.color.ink')).id('recovery-retry')
        .enabled(!this.moving).onClick(() => { this.open(false) })
      Text('诊断码  ' + this.detail).fontColor($r('app.color.muted')).fontSize(13)
        .margin({ top: 10 }).copyOption(CopyOptions.InApp).id('startup-code')
      if (this.fault) {
        Text('最近异常  ' + this.fault).fontColor($r('app.color.muted')).fontSize(13)
          .textAlign(TextAlign.Center)
      }
    }.width('100%').constraintSize({ maxWidth: 318 })
  }

  build() {
    Scroll() {
      Column({ space: 24 }) {
        Image($r('app.media.launch_logo')).width(76).height(76).objectFit(ImageFit.Contain)
          .draggable(false).accessibilityText('NHshelf')
        if (this.detail) {
          this.recovery()
        } else {
          Text('NHshelf').fontSize(23).fontWeight(FontWeight.Bold).fontColor($r('app.color.ink'))
        }
      }.constraintSize({ minHeight: '100%' }).width('100%').justifyContent(FlexAlign.Center)
        .padding({ left: 30, right: 30, top: 32, bottom: 32 })
    }.width('100%').height('100%').backgroundColor($r('app.color.launch_background'))
      .scrollBar(BarState.Off).onAppear(() => {
        if (!this.detail && !this.initial && this.pending < 0) {
          this.pending = setTimeout(() => { this.open(false) }, 32)
        }
      })
  }
}
