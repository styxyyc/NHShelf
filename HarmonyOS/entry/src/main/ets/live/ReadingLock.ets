import { LiveViewLockScreenExtensionAbility } from '@kit.LiveViewKit'
import { UIExtensionContentSession, Want } from '@kit.AbilityKit'
import { values } from './Presentation'

export default class ReadingLock extends LiveViewLockScreenExtensionAbility {
  onSessionCreate(want: Want, session: UIExtensionContentSession): void {
    const data = want.parameters
    const storage = values(String(data?.['page'] ?? 1),String(data?.['count'] ?? 1),String(data?.['seconds'] ?? 0))
    storage.setOrCreate('book',String(data?.['book'] ?? '').slice(0,84))
    storage.setOrCreate('credit',String(data?.['credit'] ?? '').slice(0,60))
    session.loadContent('pages/ProgressLock',storage)
  }
}
