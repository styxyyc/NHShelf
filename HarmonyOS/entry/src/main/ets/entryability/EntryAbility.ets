import { UIAbility, Want, AbilityConstant } from '@kit.AbilityKit'
import { window } from '@kit.ArkUI'
import { life, Step, diagnostic } from '../state/Lifecycle'

export default class EntryAbility extends UIAbility {
  private windowGeneration: number = 0

  onCreate(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    life().create(launchParam?.lastExitReason ?? 0)
    this.accept(want)
  }

  onNewWant(want: Want, launchParam: AbilityConstant.LaunchParam): void {
    this.accept(want)
  }

  private accept(want: Want): void {
    try {
      const resume = want?.parameters?.['nhshelf.resume']
      if (typeof resume === 'string' && resume.length <= 64) life().resumeToken = resume
      if (want?.parameters?.['nhshelf.view'] === 'downloads') {
        life().downloadsRequested = true
        life().onDownload?.()
      }
    } catch (e) { diagnostic(Step.Resume, e as Error) }
  }

  onWindowStageCreate(stage: window.WindowStage): void {
    let cache = ''
    try {
      life().host = this.context
      cache = this.context.cacheDir
    } catch (e) { diagnostic(Step.Context, e as Error) }
    life().begin(cache)
    this.present(stage, ++this.windowGeneration)
  }

  private async present(stage: window.WindowStage, generation: number): Promise<void> {
    try {
      await stage.loadContent('pages/Launch')
    } catch (e) {
      if (generation !== this.windowGeneration) return
      life().report = diagnostic(Step.Window, e as Error)
      try {
        await stage.loadContent('pages/Recovery')
      } catch (nested) {
        if (generation !== this.windowGeneration) return
        const code = diagnostic(Step.Launch, nested as Error)
        try {
          stage.getMainWindowSync().getUIContext().getPromptAction()
            .showToast({ message: 'NHshelf 启动失败  ' + code, duration: 4000 })
        } catch (_) {}
      }
    }
  }

  onWindowStageDestroy(): void {
    ++this.windowGeneration
    life().detached()
  }

  onMemoryLevel(level: AbilityConstant.MemoryLevel): void {
    try { life().memoryWarning?.() } catch (_) {}
  }

  onBackground(): void { life().visible(false) }
  onForeground(): void { life().visible(true) }
}
