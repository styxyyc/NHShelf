import { life, Step } from '../state/Lifecycle'
import { StartupPanel } from '../ui/StartupPanel'

@Entry
@ComponentV2
struct Launch {
  aboutToAppear(): void {
    if (!life().report) life().mark(Step.Launch)
  }

  build() {
    Stack() {
      StartupPanel({ initial: life().report })
    }.width('100%').height('100%')
  }
}
