import { wantAgent, WantAgent, common } from '@kit.AbilityKit'
import { liveViewManager } from '@kit.LiveViewKit'
import { notificationManager } from '@kit.NotificationKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import { image } from '@kit.ImageKit'
import { util } from '@kit.ArkTS'
import { READ_WINDOW_MS, ReadFrame, ReadTicket, canReturn } from '../core/ReadBeacon'
import { Shelf } from '../core/Models'
import { discardFile, exists, writeJson, textFile } from '../storage/Files'
import { ensureImage } from '../storage/Images'

const READER_NOTICE: number = 1841
const READER_LIVE: number = 1842

async function smallCover(path: string): Promise<image.PixelMap | undefined> {
  if (!path.startsWith('file:')) return undefined
  const file = fs.openSync(path,fs.OpenMode.READ_ONLY)
  try {
    const src = image.createImageSource(file.fd)
    if (!src) return undefined
    try {
      const info = src.getImageInfoSync()
      const w = info.size.width
      const h = info.size.height
      ensureImage(w,h)
      const scale = Math.min(1,128 / w,160 / h)
      return await src.createPixelMap({desiredSize:{
        width:Math.max(1,Math.round(w * scale)),height:Math.max(1,Math.round(h * scale))}})
    } finally { await src.release() }
  } finally { fs.closeSync(file) }
}

function returnAgent(token: string): Promise<WantAgent> {
  return wantAgent.getWantAgent({
    wants:[{bundleName:'com.nhshelf.reader',abilityName:'EntryAbility',parameters:{'nhshelf.resume':token}}],
    operationType:wantAgent.OperationType.START_ABILITY,requestCode:READER_NOTICE,
    wantAgentFlags:[wantAgent.WantAgentFlags.UPDATE_PRESENT_FLAG]
  })
}

function scene(data: ReadFrame, target: WantAgent, cover?: image.PixelMap): liveViewManager.LiveView {
  const extension: liveViewManager.ExtensionData = cover ?
    {type:liveViewManager.ExtensionType.EXTENSION_TYPE_PIC,pic:cover} :
    {type:liveViewManager.ExtensionType.EXTENSION_TYPE_PROGRESS,progress:data.percent}
  const numbers: Record<string,string> = {
    'page':String(data.page),'count':String(data.count),'seconds':String(data.seconds)
  }
  const expanded: Record<string,string> = {
    'page':numbers['page'],'count':numbers['count'],'seconds':numbers['seconds']
  }
  if (data.title) expanded['book'] = data.title
  if (data.credit) expanded['credit'] = data.credit
  const details: liveViewManager.CustomLayout = {
    layoutType:liveViewManager.LayoutType.LAYOUT_TYPE_CUSTOM,abilityName:'ReadingCard',abilityParameters:numbers
  }
  const badge: liveViewManager.ProgressCapsule = {
    type:liveViewManager.CapsuleType.CAPSULE_TYPE_PROGRESS,icon:cover ?? 'progress.png',
    progress:data.percent,max:100,indeterminate:true,status:1,content:'阅读'
  }
  return {
    id:READER_LIVE,event:'PROGRESS',isMute:true,lifeCycleMode:liveViewManager.LifeCycleMode.AUTO_STOP_WHEN_APP_TERMINATE,
    liveViewData:{primary:{title:data.title || '继续阅读',content:[{text:data.credit || '第 ' + data.page + ' / ' + data.count + ' 页'}],extensionData:extension,
      layoutData:details,clickAction:target,keepTime:0,aliveTime:READ_WINDOW_MS / 1000,
      liveViewLockScreenAbilityName:'ReadingLock',liveViewLockScreenAbilityParameters:expanded},capsule:badge}
  }
}

@ObservedV2
export class ReadingWindow {
  @Trace status: string = ''
  private prepared?: image.PixelMap
  private counter: number = 0
  private intent: number = 0
  private injected: boolean = false
  private notified: boolean = false
  private work: Promise<void> = Promise.resolve()

  // 缩略图只在前台取到内存中，后台不会为此发起联网请求或解压。
  async prepare(obtain?: () => Promise<string>): Promise<void> {
    const version = ++this.counter
    const old = this.prepared
    this.prepared = undefined
    if (old) this.work = this.work.then(async () => {
      try { await old.release() } catch (_) {}
    })
    if (!obtain) return
    try {
      const uri = await obtain()
      if (version !== this.counter) return
      const next = await smallCover(uri)
      if (version !== this.counter) {
        if (next) await next.release()
      } else this.prepared = next
    } catch (_) {}
  }

  async authorize(context:common.UIAbilityContext): Promise<boolean> {
    try {
      if (!await notificationManager.isNotificationEnabled()) {
        await notificationManager.requestEnableNotification(context)
      }
      return await notificationManager.isNotificationEnabled()
    } catch (_) {
      return false
    }
  }

  private async remove(cold:boolean): Promise<void> {
    if (this.injected) {
      try {
        const end: liveViewManager.ProgressCapsule = {
          type:liveViewManager.CapsuleType.CAPSULE_TYPE_PROGRESS,status:-1
        }
        await liveViewManager.stopLiveView({id:READER_LIVE,event:'PROGRESS',isMute:true,
          liveViewData:{primary:{keepTime:0},capsule:end}})
      } catch (_) {}
      this.injected = false
    }
    if (this.notified || cold) {
      try { await notificationManager.cancel(READER_NOTICE) } catch (_) {}
      this.notified = false
    }
  }

  dismiss(root:string, cold:boolean = false): void {
    this.intent++
    if (root) discardFile(root + '/resume.json')
    this.work = this.work.then(() => this.remove(cold))
  }

  take(root:string, shelf:Shelf, token:string): string {
    const path = root + '/resume.json'
    try {
      if (token && exists(path)) {
        const ticket: ReadTicket = JSON.parse(textFile(path,4096)) as ReadTicket
        if (canReturn(ticket,token,shelf,Date.now())) return ticket.id
      }
    } catch (_) {}
    finally {
      // 首次安装没有阅读通知，无需在冷启动时唤起通知服务。
      if (token || exists(path)) this.dismiss(root,true)
    }
    return ''
  }

  show(root:string, id:string, data:ReadFrame): void {
    const token = util.generateRandomUUID()
    const ticket = new ReadTicket(token,id,data.page,Date.now())
    try { writeJson(root + '/resume.json',ticket) } catch (_) { return }
    const request = ++this.intent
    this.work = this.work.then(async () => {
      if (request !== this.intent) return
      try {
        await this.remove(false)
        const target = await returnAgent(token)
        if (request !== this.intent) return
        const icon = data.withCover ? this.prepared : undefined
        // 读取进度按真实页码描述，不创建后台下载、音频或计时任务。
        try {
          if (await liveViewManager.isLiveViewEnabled() && request === this.intent) {
            const result = await liveViewManager.startLiveView(scene(data,target,icon))
            if (result.resultCode >= 0 && result.resultCode <= 5) {
              this.injected = true
              this.status = result.resultCode === 0 ? '最近一次阅读进度已提交给系统' : '系统仅接受了部分实况内容'
              return
            }
          }
        } catch (_) {}
        this.status = '系统未开启或未授权阅读实况'
        if (!data.fallback || request !== this.intent || !await notificationManager.isNotificationEnabled()) return
        if (request !== this.intent) return
        const notice: notificationManager.NotificationRequest = {
          id:READER_NOTICE,notificationSlotType:notificationManager.SlotType.OTHER_TYPES,
          content:{notificationContentType:notificationManager.ContentType.NOTIFICATION_CONTENT_BASIC_TEXT,
            normal:{title:data.title || '继续阅读',text:data.line}},
          isAlertOnce:true,showDeliveryTime:false,largeIcon:icon,wantAgent:target,tapDismissed:true,
          distributedOption:{isDistributed:false},autoDeletedTime:ticket.until
        }
        await notificationManager.publish(notice)
        this.notified = true
        this.status = '最近一次进度已显示为本机通知'
      } catch (_) {
        this.status = '系统未能显示继续阅读提醒'
      }
    })
  }
}
