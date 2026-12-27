import { util } from '@kit.ArkTS'
import { Preferences, Preset, ReaderOptions, clamp } from '../core/Models'

const THEMES:string[] = ['跟随系统','浅色','深色']
const COLORS:string[] = ['莓红','海蓝','青绿','鸢紫','琥珀']
const SORTS:string[] = ['最近','标题','页数','进度']
const DENSITIES:string[] = ['大封面','标准','紧凑']
const LAYOUTS:string[] = ['自动','单页','双页','条漫']
const TONES:string[] = ['黑色','纸白','随封面']
const ZONES:string[] = ['仅滑动翻页','窄边翻页','两侧翻页']
const EVENTS:string[] = ['tab','heart','mark','page','jump','download','hold']
const FEEDBACK:string[] = ['切换栏目','收藏','书签','翻页','跳页','加入下载','长按预览']
const LANGUAGES:string[] = ['zh-Hans','zh-Hant','ja','en','ko','es','fr','de','it','pt','ru','vi','th','id','ar']

export function short(s:string|undefined,limit:number):string {
  return typeof s === 'string' ? s.replace(/[\u0000-\u0008\u000b\u000c\u000e-\u001f]/g,'').trim().slice(0,limit) : ''
}

export function strings(list:string[]|undefined,count:number,limit:number):string[] {
  if (!Array.isArray(list)) return []
  return Array.from(new Set<string>(list.slice(0,count).map((s:string) => short(s,limit)).filter((s:string) => s.length > 0)))
}

export function intValue(n:number|undefined,lo:number,hi:number,fallback:number = 0):number {
  return n !== undefined && Number.isSafeInteger(n) && n >= lo && n <= hi ? n : fallback
}

class Translation {
  enabled:boolean = false
  source?:string
  target:string = 'zh-Hans'
  lettering:boolean = true
}

export class Settings {
  mode:string = '自动'
  order:string = '从左向右'
  background:string = '黑色'
  previews:boolean = true
  hideOnOpen:boolean = false
  keepAwake:boolean = false
  fitWidth:boolean = false
  zones:string = '两侧翻页'
  counter:boolean = false
  disableAnimation:boolean = false
  disableMenu:boolean = false
  disableProgress:boolean = false
  shade:number = 0
  neighbors:number = 2
  translationOptions:Translation = new Translation()
  harmonyEmbeddedOCR?:boolean
  harmonyTap?:number

  constructor(o:ReaderOptions = new ReaderOptions()) {
    this.mode = LAYOUTS[o.layout] ?? LAYOUTS[0]
    this.order = o.rtl ? '从右向左' : '从左向右'
    this.background = TONES[o.tone] ?? TONES[0]
    this.previews = o.rail
    this.hideOnOpen = o.hideOnOpen
    this.keepAwake = o.keepAwake
    this.fitWidth = o.fitWidth
    this.zones = ZONES[o.tapRatio === 0 ? 0 : o.tapRatio < 0.25 ? 1 : 2]
    this.harmonyEmbeddedOCR = o.embeddedOCR === true
    this.harmonyTap = o.tapRatio
    this.counter = o.counter
    this.disableAnimation = !o.turnAnimation
    this.disableMenu = !o.holdMenu
    this.disableProgress = !o.progress
    this.shade = o.dim
    this.neighbors = o.preload
    this.translationOptions.enabled = o.autoTranslate
    this.translationOptions.lettering = o.showLettering
    const src = o.sourceLang === 'zh' ? 'zh-Hans' : o.sourceLang
    if (LANGUAGES.includes(src)) this.translationOptions.source = src
    if (LANGUAGES.includes(o.targetLang)) this.translationOptions.target = o.targetLang
  }
}

export function reader(s:Settings):ReaderOptions {
  const o = new ReaderOptions()
  if (!s || typeof s !== 'object') return o
  o.layout = Math.max(0,LAYOUTS.indexOf(s.mode))
  o.rtl = s.order === '从右向左'
  o.tone = Math.max(0,TONES.indexOf(s.background))
  o.rail = s.previews !== false
  o.hideOnOpen = s.hideOnOpen === true
  o.keepAwake = s.keepAwake === true
  o.fitWidth = s.fitWidth === true
  o.tapRatio = [0,0.15,0.3][ZONES.indexOf(s.zones)] ?? 0.3
  if (s.harmonyTap !== undefined && [0,0.15,0.2,0.3,0.4].includes(s.harmonyTap)) o.tapRatio = s.harmonyTap
  o.counter = s.counter === true
  o.turnAnimation = s.disableAnimation !== true
  o.holdMenu = s.disableMenu !== true
  o.progress = s.disableProgress !== true
  o.dim = clamp(s.shade,0,0.7)
  o.preload = intValue(s.neighbors,0,3,2)
  const t = s.translationOptions
  o.embeddedOCR = s.harmonyEmbeddedOCR === true
  o.autoTranslate = t?.enabled === true
  o.showLettering = t?.lettering !== false
  if (t?.source && LANGUAGES.includes(t.source)) o.sourceLang = t.source === 'zh-Hans' ? 'zh' : t.source
  if (t && LANGUAGES.includes(t.target)) o.targetLang = t.target === 'zh-Hans' ? 'zh' : t.target
  return o
}

export class NamedSettings {
  id:string = util.generateRandomUUID().toUpperCase()
  name:string
  settings:Settings

  constructor(p:Preset) {
    this.name = p.name
    this.settings = new Settings(p.options)
  }
}

export function presets(items:NamedSettings[]|undefined):Preset[] {
  const list:Preset[] = []
  if (Array.isArray(items)) {
    for (const item of items.slice(0,32)) {
      const p = new Preset()
      p.name = short(item?.name,24)
      if (!p.name || !item?.settings || list.some((a:Preset) => a.name.toLowerCase() === p.name.toLowerCase())) continue
      p.options = reader(item.settings)
      list.push(p)
    }
  }
  return list
}

export class AppOptions {
  appearance:string = '跟随系统'
  accent:string = '莓红'
  startup?:number
  collapseNavigation:boolean = true
  dock:string = '系统'
  haptics:boolean = true
  hapticStrength:number = 0.7
  actionHints:boolean = true
  mutedFeedback:string[] = []
  pullToExit:boolean = true
  twoFingerExit:boolean = false
  toolbarSwipe:boolean = true
  showNextBook:boolean = true
  continueReading:boolean = true
  layout:string = '标准'
  showMetadata:boolean = true
  showLanguage:boolean = true
  showHeart:boolean = true
  showProgress:boolean = true
  twoLineTitles:boolean = true
  coverOpensReader:boolean = false
  expandTags:boolean = false
  shelfSort:string = '最近'
  keepHistory:boolean = true
  keepSearches:boolean = true
  autoPage:boolean = true
  autoSyncFavorites:boolean = true
  refreshFolders:boolean = true
  preloadExplore:boolean = true
  imageCacheMB:number = 384
  showDownloadBadge:boolean = true
  harmonyIgnore:string[] = []
  harmonyMuted:string[] = []

  constructor(p:Preferences = new Preferences()) {
    this.appearance = THEMES[p.theme] ?? THEMES[0]
    this.accent = COLORS[p.accent] ?? COLORS[0]
    if (p.startup >= 0) this.startup = p.startup
    this.collapseNavigation = p.collapseBar
    this.dock = p.barOnRight ? '右侧' : '系统'
    this.haptics = p.feedback
    this.hapticStrength = p.intensity / 100
    this.mutedFeedback = p.muted.filter((s:string) => EVENTS.includes(s)).map((s:string) => FEEDBACK[EVENTS.indexOf(s)])
    this.harmonyMuted = p.muted.filter((s:string) => !EVENTS.includes(s))
    this.pullToExit = p.pullToExit !== false
    this.twoFingerExit = p.doubleTapExit
    this.toolbarSwipe = p.toolbarSwipe !== false
    this.showNextBook = p.showNextBook !== false
    this.continueReading = p.showContinue
    this.layout = p.list ? '列表' : DENSITIES[p.density] ?? DENSITIES[1]
    this.showMetadata = p.showMetadata !== false
    this.showLanguage = p.showLanguages
    this.showHeart = p.showHeart !== false
    this.showProgress = p.showProgress !== false
    this.twoLineTitles = p.twoLineTitles === true
    this.coverOpensReader = p.coverOpensReader === true
    this.expandTags = p.tagsExpanded
    this.shelfSort = SORTS[p.shelfSort] ?? SORTS[0]
    this.keepHistory = p.history
    this.keepSearches = p.rememberSearch
    this.autoPage = p.autoPage !== false
    this.autoSyncFavorites = p.autoSync
    this.refreshFolders = p.refreshFolders === true
    this.preloadExplore = p.preloadExplore
    this.imageCacheMB = p.cacheMiB
    this.showDownloadBadge = p.showDownloadBadge !== false
    this.harmonyIgnore = p.ignore
  }
}

export function preferences(o:AppOptions):Preferences {
  const p = new Preferences()
  if (!o || typeof o !== 'object') return p
  p.theme = Math.max(0,THEMES.indexOf(o.appearance))
  p.accent = Math.max(0,COLORS.indexOf(o.accent))
  p.startup = intValue(o.startup,0,4,-1)
  p.collapseBar = o.collapseNavigation === true
  p.barOnRight = o.dock === '右侧'
  p.feedback = o.haptics !== false
  p.intensity = Math.round(clamp(o.hapticStrength ?? 0.7,0.1,1)*100)
  p.muted = strings(o.mutedFeedback,16,16).filter((s:string) => FEEDBACK.includes(s))
    .map((s:string) => EVENTS[FEEDBACK.indexOf(s)]).concat(strings(o.harmonyMuted,8,16)
    .filter((s:string) => s === 'later' || s === 'explore'))
  p.pullToExit = o.pullToExit !== false
  p.doubleTapExit = o.twoFingerExit === true
  p.toolbarSwipe = o.toolbarSwipe !== false
  p.showNextBook = o.showNextBook !== false
  p.showContinue = o.continueReading !== false
  p.list = o.layout === '列表'
  p.density = DENSITIES.includes(o.layout) ? DENSITIES.indexOf(o.layout) : 1
  p.showMetadata = o.showMetadata !== false
  p.showLanguages = o.showLanguage !== false
  p.showHeart = o.showHeart !== false
  p.showProgress = o.showProgress !== false
  p.twoLineTitles = o.twoLineTitles === true
  p.coverOpensReader = o.coverOpensReader === true
  p.tagsExpanded = o.expandTags === true
  p.shelfSort = Math.max(0,SORTS.indexOf(o.shelfSort))
  p.history = o.keepHistory !== false
  p.rememberSearch = o.keepSearches !== false
  p.autoPage = o.autoPage !== false
  p.autoSync = o.autoSyncFavorites !== false
  p.refreshFolders = o.refreshFolders === true
  p.preloadExplore = o.preloadExplore !== false
  p.cacheMiB = intValue(o.imageCacheMB,128,1024,384)
  p.showDownloadBadge = o.showDownloadBadge !== false
  p.ignore = strings(o.harmonyIgnore,200,160)
  return p
}
