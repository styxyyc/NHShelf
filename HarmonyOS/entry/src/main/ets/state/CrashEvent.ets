import { hiAppEvent } from '@kit.PerformanceAnalysisKit'

// 按需读取本应用的 APP_CRASH。只选取已知的程序文件名、行号和错误类型。
// 不读 external_log、message、hilog 或其他字段，不保存原始数据。
interface CrashException {
  name?: string
  stack?: string
}

interface CrashRecord {
  bundle_name?: string
  time?: number
  crash_type?: string
  exception?: CrashException
}

const SOURCES: string[] = [
  'EntryAbility','Lifecycle','Launch','StartupPanel','Index','LibraryModel','LibraryStore',
  'Models','Snapshot','ReadingWindow','OnlineModel','LiveTransfers','Downloads','ExploreModel',
  'VolumeModel','Device','Files','MediaCache','BookWorker','Catalog','FeedState','NativeWire',
  'Discovery','BookViews','Elements','ShelfPage','SettingsPage','ReaderPage','ReadingController'
]

export function faultSummary(value: Object, now: number): string {
  const info = value as CrashRecord
  if (info?.bundle_name !== 'com.nhshelf.reader' || typeof info.time !== 'number' ||
    !Number.isFinite(info.time) || info.time > now || now - info.time > 86400000) return ''
  if (info.crash_type === 'NativeCrash') return 'NativeCrash'
  if (info.crash_type !== 'JsError') return ''
  const cause = info.exception
  const kind = cause?.name ?? ''
  const label = ['TypeError','ReferenceError','RangeError','SyntaxError','OutOfMemoryError','URIError']
    .includes(kind) ? kind : 'JsError'
  if (typeof cause?.stack !== 'string') return label
  for (const line of cause.stack.slice(0, 8192).split('\n').slice(0, 16)) {
    const hit = /\/([A-Za-z]{2,32})\.(?:ets|ts|js):([1-9][0-9]{0,4})(?:[:)\s]|$)/.exec(line)
    if (hit && SOURCES.includes(hit[1])) return label + ' · ' + hit[1] + '  L' + hit[2]
  }
  return label
}

export function listenFault(output: (result: string) => void): () => void {
  let active = true
  let last = 0
  const watcher: hiAppEvent.Watcher = {
    name: 'NHShelfStart',
    appEventFilters: [{ domain: hiAppEvent.domain.OS, names: [hiAppEvent.event.APP_CRASH] }],
    onReceive: (domain: string, groups: hiAppEvent.AppEventGroup[]) => {
      if (!active || domain !== hiAppEvent.domain.OS) return
      try {
        for (const group of groups) {
          if (group.name !== hiAppEvent.event.APP_CRASH) continue
          for (const event of group.appEventInfos) {
            const info = event.params as CrashRecord
            const summary = faultSummary(info, Date.now())
            if (summary && (info.time ?? 0) > last) {
              last = info.time ?? 0
              output(summary)
            }
          }
        }
      } catch (_) {}
    }
  }
  hiAppEvent.addWatcher(watcher)
  return () => {
    if (!active) return
    active = false
    try { hiAppEvent.removeWatcher(watcher) } catch (_) {}
  }
}
