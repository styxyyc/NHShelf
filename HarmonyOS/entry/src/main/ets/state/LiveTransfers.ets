import { liveViewManager } from '@kit.LiveViewKit'
import { backgroundTaskManager } from '@kit.BackgroundTasksKit'
import { notificationManager } from '@kit.NotificationKit'
import { common, wantAgent, WantAgent } from '@kit.AbilityKit'
import type { Indicator } from '../core/Activity'
import { ActivityKind, ProgressLane, permittedActivity } from '../core/Activity'

const VERBS: string[] = ['下载','导入','导出']

async function foreground(kind: ActivityKind): Promise<WantAgent> {
  return await wantAgent.getWantAgent({
    wants:[{bundleName:'com.nhshelf.reader',abilityName:'EntryAbility',
      parameters:{'nhshelf.view': kind === ActivityKind.Download ? 'downloads' : 'files'}}],
    operationType:wantAgent.OperationType.START_ABILITY,
    requestCode:1810 + kind,
    wantAgentFlags:[wantAgent.WantAgentFlags.UPDATE_PRESENT_FLAG]
  })
}

class Capsule implements Indicator {
  private kind: ActivityKind
  private target?: WantAgent
  private revision: number = 0
  private status: (message:string) => void

  constructor(kind: ActivityKind, status: (message:string) => void) {
    this.kind = kind
    this.status = status
  }

  private content(percent: number, end: boolean): liveViewManager.LiveView {
    const label = VERBS[this.kind]
    const layout: liveViewManager.ProgressLayout = {
      layoutType:liveViewManager.LayoutType.LAYOUT_TYPE_PROGRESS,
      progress:percent,color:'#ED2B50'
    }
    const capsule: liveViewManager.ProgressCapsule = {
      type:liveViewManager.CapsuleType.CAPSULE_TYPE_PROGRESS,status:end ? -1 : 1,
      icon:'progress.png',max:100,progress:percent,indeterminate:true,content:label
    }
    return {
      id:1810 + this.kind,event:'PROGRESS',sequence:++this.revision,isMute:true,
      lifeCycleMode:liveViewManager.LifeCycleMode.AUTO_STOP_WHEN_APP_TERMINATE,
      liveViewData:{
        primary:{title:label + '文件',content:[{text:String(percent) + '%'}],
          keepTime:0,aliveTime:3600,clickAction:this.target,layoutData:layout},
        capsule:capsule
      }
    }
  }

  async open(percent: number): Promise<boolean> {
    try {
      if (!await liveViewManager.isLiveViewEnabled()) {
        this.status('系统未开放实况窗，应用内仍可查看进度')
        return false
      }
      this.target = await foreground(this.kind)
      const result = await liveViewManager.startLiveView(this.content(percent,false))
      if (result.resultCode === 0 || result.resultCode === 4) {
        this.status(result.resultCode === 0 ? '已提交实况，显示位置由系统决定' : '系统仅接受通知中心展示')
        return true
      }
      this.status('系统未接受进度实况，可在应用内查看')
    } catch (_) {
      this.status('当前设备或签名未开放进度实况')
    }
    return false
  }

  async change(percent: number): Promise<void> {
    const result = await liveViewManager.updateLiveView(this.content(percent,false))
    if (result.resultCode !== 0 && result.resultCode !== 4) throw new Error('无法更新实况')
  }

  async close(percent: number): Promise<void> {
    try {
      await liveViewManager.stopLiveView(this.content(percent,true))
    } catch (_) {
      this.status('未能确认实况结束，系统将按有效期收起')
    }
  }
}

// 仅在手动文件请求实际开始接收数据时申请，鉴权、限流、解压和等待队列均不占用长时任务。
class BackgroundTransfer implements Indicator {
  private context: common.UIAbilityContext
  private notice?: backgroundTaskManager.ContinuousTaskNotification
  private status: (message:string) => void
  private target?: WantAgent

  constructor(context: common.UIAbilityContext, status: (message:string) => void) {
    this.context = context
    this.status = status
  }

  async open(percent: number): Promise<boolean> {
    try {
      this.target = await foreground(ActivityKind.Download)
      this.notice = await backgroundTaskManager.startBackgroundRunning(this.context,['dataTransfer'],this.target)
    } catch (_) {
      this.status('系统未允许后台下载，建议保持前台')
      return false
    }
    this.status('已申请后台传输')
    await this.change(percent)
    return true
  }

  async change(percent: number): Promise<void> {
    const info = this.notice
    if (!info || info.notificationId < 0 ||
      info.contentType !== notificationManager.ContentType.NOTIFICATION_CONTENT_SYSTEM_LIVE_VIEW) return
    try {
      // 只更新系统已分配的长时任务通知，不自行创建系统类型的通知。
      await notificationManager.publish({
        id:info.notificationId,notificationSlotType:info.slotType,updateOnly:true,isAlertOnce:true,
        wantAgent:this.target,content:{notificationContentType:info.contentType,
          systemLiveView:{title:'下载文件',text:String(percent) + '%',typeCode:1,
            progress:{maxValue:100,currentValue:percent,isPercentage:true}}}
      })
    } catch (_) {
      this.status('系统未接受后台进度更新，请保持前台')
    }
  }

  async close(percent: number): Promise<void> {
    if (!this.notice) return
    this.notice = undefined
    try {
      await backgroundTaskManager.stopBackgroundRunning(this.context)
    } catch (_) {
      this.status('后台任务可能已由系统结束')
    }
  }
}

@ObservedV2
export class LiveTransfers {
  @Trace result: string = ''
  @Trace background: string = ''
  private lanes: ProgressLane[] = [new ProgressLane(),new ProgressLane(),new ProgressLane()]
  private service: ProgressLane = new ProgressLane(0,1800)

  begin(kind: ActivityKind, enabled: boolean, manual: boolean, hidden: boolean): void {
    if (permittedActivity(kind,enabled,manual,hidden)) {
      this.lanes[kind].begin(new Capsule(kind,(note:string) => { this.result = note }))
    }
  }

  network(ctx: common.UIAbilityContext | undefined, allowed: boolean): void {
    this.background = ''
    if (ctx && allowed) this.service.begin(new BackgroundTransfer(ctx,(note:string) => { this.background = note }))
  }

  transferred(percent: number): void {
    this.service.report(percent)
  }

  release(success: boolean): void {
    this.service.end(success)
  }

  progress(kind: ActivityKind, value: number): void {
    this.lanes[kind].report(value)
  }

  finish(kind: ActivityKind, success: boolean): void {
    this.lanes[kind].end(success)
  }

  dismiss(): void {
    for (const lane of this.lanes) lane.end(false)
    this.result = ''
  }
}
