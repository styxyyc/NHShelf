import { LiveViewCardExtensionAbility, CardInfo } from '@kit.LiveViewKit'
import { values } from './Presentation'

export default class ReadingCard extends LiveViewCardExtensionAbility {
  onRender(args:Record<string,string>): CardInfo {
    const storage = values(args['page'],args['count'],args['seconds'])
    storage.setOrCreate('dark',args['ohos.extra.param.key.colorMode'] === 'dark')
    const ink = args['ohos.extra.param.key.fontColor']
    if (/^#[0-9a-fA-F]{8}$/.test(ink)) storage.setOrCreate('ink',ink)
    return {pagePath:'pages/ProgressCard',storage:storage}
  }
}
