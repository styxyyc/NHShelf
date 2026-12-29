import { UIAbility } from '@kit.AbilityKit'
import { window } from '@kit.ArkUI'

export default class EntryAbility extends UIAbility {
  onWindowStageCreate(stage: window.WindowStage): void {
    try {
      stage.loadContent('pages/Probe', (error) => {
        if (error.code) console.error('Probe load failed: ' + error.code)
      })
    } catch (error) {
      console.error(String(error))
    }
  }
}
