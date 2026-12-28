import { life } from '../state/Lifecycle'
import { StartupPanel } from '../ui/StartupPanel'

@Entry
@ComponentV2
struct Recovery {
  build() {
    Stack() {
      StartupPanel({ initial: life().report || 'B10-01' })
    }.width('100%').height('100%')
  }
}
