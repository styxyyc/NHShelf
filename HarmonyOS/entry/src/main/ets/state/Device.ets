import { diagnostic, Step } from './Lifecycle'
import { bundleManager } from '@kit.AbilityKit'
import { vibrator } from '@kit.SensorServiceKit'
import { Preferences, clamp } from '../core/Models'

export const ICONS: string[] = ['','spine','turn','stack','bound']
export const ICON_LABELS: string[] = ['经典','书脊','翻页','叠书','精装']
export const ICON_ART: Resource[] = [$r('app.media.mark_classic'),$r('app.media.mark_spine'),$r('app.media.mark_turn'),
  $r('app.media.mark_stack'),$r('app.media.mark_bound')]

@ObservedV2
export class Device {
  @Trace current: number = -1
  @Trace changing: boolean = false
  @Trace haptic: boolean = true
  private effect: string = ''
  private lastPulse: number = 0

  private initialized: boolean = false

  initialize(): void {
    if (this.initialized) return
    this.initialized = true
    try {
      this.haptic = vibrator.getVibratorInfoSync().length > 0
      const soft = vibrator.HapticFeedback.EFFECT_SOFT
      if (this.haptic && vibrator.isSupportEffectSync(soft)) this.effect = soft
    } catch (e) {
      diagnostic(Step.Device, e as Error)
      this.haptic = false
    }
  }

  async readIcon(): Promise<void> {
    try {
      const items = await bundleManager.getAlternateIcons()
      const active = items.find((item:bundleManager.AlternateIconInfo) => item.enabled)
      this.current = active ? ICONS.indexOf(active.iconName) : 0
    } catch (_) {
      this.current = -1
    }
  }

  async changeIcon(index: number): Promise<boolean> {
    if (this.changing || index < 0 || index >= ICONS.length || this.current === index) return false
    this.changing = true
    try {
      await bundleManager.setAlternateIcon(ICONS[index])
      await this.readIcon()
      return this.current === index
    } catch (_) {
      return false
    } finally {
      this.changing = false
    }
  }

  pulse(options: Preferences, event: string): void {
    if (!this.initialized && options.feedback) this.initialize()
    if (!this.haptic || !options.feedback || options.intensity <= 0 || options.muted.includes(event) ||
      Date.now() - this.lastPulse < 75) return
    this.lastPulse = Date.now()
    try {
      const intensity = Math.round(clamp(options.intensity,1,100))
      if (this.effect) {
        vibrator.startVibration({type:'preset',effectId:this.effect,count:1,intensity:intensity},
          {usage:'touch'}).catch(() => {})
      } else {
        vibrator.startVibration({type:'time',duration:Math.floor(8 + intensity * 0.10)},
          {usage:'touch'}).catch(() => {})
      }
    } catch (_) {}
  }
}
