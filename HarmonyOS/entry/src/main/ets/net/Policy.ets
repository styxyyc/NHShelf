import { MAX_BOOK, clamp } from '../core/Models'

export const ORIGIN: string = 'https://nhentai.net'
export const ROOT: string = ORIGIN + '/api/v2/'
export const AGENT: string = 'NHShelf/1.4 (native HarmonyOS reader)'
export const API_LIMIT: number = 12 * 1024 * 1024

export class SiteError extends Error {
  status: number
  delay: number
  constructor(status: number, text: string, delay: number = 0) {
    super(text)
    this.status = status
    this.delay = delay
  }
}

export function problem(code: number, seconds: number = 0): SiteError {
  let message = '服务暂时不可用，请稍后重试'
  if (code === 0) message = '网络未连接或请求超时，请检查网络后重试'
  else if (code === 401) message = '请重新登录或更新 API Key'
  else if (code === 403) message = '站点拒绝了这次访问'
  else if (code === 404) message = '未找到作品或接口'
  else if (code === 413) message = '响应超过允许的大小'
  else if (code === 416) message = '续传部分与服务器不一致，请重新下载'
  else if (code === 422) message = '站点返回了无法识别的数据'
  else if (code === 429) message = '请求过于频繁，请在 ' + seconds + ' 秒后再试'
  else if (code === 499) message = '已取消请求'
  else if (code >= 300 && code < 400) message = '站点要求跳转，已停止本次请求'
  return new SiteError(code, message, seconds)
}

export function keyValue(text: string): string {
  const key = text.replace(/^[\s\uFEFF\u200B]+|[\s\uFEFF\u200B]+$/g, '')
    .replace(/^(?:authorization:\s*)?key\s+/i, '')
  if (!/^[!-~]{1,512}$/.test(key)) throw problem(401)
  return key
}

export function requestUrl(path: string, query: Record<string,string> = {}): string {
  if (!/^[a-z0-9]+(?:\/[a-z0-9]+)*$/.test(path)) throw problem(422)
  const fields = Object.keys(query).sort().map((k:string) => encodeURIComponent(k) + '=' + encodeURIComponent(query[k]))
  return ROOT + path + (fields.length ? '?' + fields.join('&') : '')
}

export function mediaPath(value: string): string {
  if (typeof value !== 'string' || value.length > 512 || value.includes('..') ||
    !/^\/?galleries\/[a-z0-9_-]+\/[a-z0-9_.-]+\.(?:webp|png|jpe?g|gif|avif)$/i.test(value)) throw problem(422)
  return value.startsWith('/') ? value.substring(1) : value
}

export function cdnList(input: string[], thumb: boolean): string[] {
  const result: string[] = []
  const pattern = thumb ? /^https:\/\/t\d*\.nhentai\.net(?::443)?\/?$/ : /^https:\/\/i\d*\.nhentai\.net(?::443)?\/?$/
  if (Array.isArray(input)) {
    for (const it of input.slice(0, 64)) {
      if (typeof it !== 'string' || !pattern.test(it)) continue
      const host = it.replace(/(?::443)?\/?$/, '')
      if (!result.includes(host)) result.push(host)
    }
  }
  if (!result.length) result.push(thumb ? 'https://t1.nhentai.net' : 'https://i1.nhentai.net')
  return result
}

export function publicLink(raw: string): string {
  if (typeof raw !== 'string' || raw.length > 8192 || /[\s\\#\u0000-\u001f\u007f]/.test(raw) ||
    !/^https:\/\/(?:[a-z0-9-]+\.)*nhentai\.net(?::443)?\/[^/?][^\s]*$/i.test(raw)) throw problem(422)
  const path = raw.split('?')[0].slice(8)
  if (path.includes('..') || /%2e|%5c|%2f|%00|%0a|%0d/i.test(path) || /\/api\//i.test(path)) throw problem(422)
  return raw
}

export function avatarLink(value: string): string {
  if (!value || value.length > 2048) throw problem(422)
  const url = value.startsWith('//') ? 'https:' + value : value.startsWith('/') ? ORIGIN + value :
    value.includes(':') ? value : ORIGIN + '/' + value
  return publicLink(url)
}

export function retrySeconds(text: string, now: number = Date.now()): number {
  if (!text) return 60
  if (/^-?\d+$/.test(text)) return clamp(Number(text),1,86400)
  const stamp = Date.parse(text)
  return Number.isFinite(stamp) ? clamp(Math.ceil((stamp - now) / 1000),1,86400) : 60
}

export class WireRequest {
  url: string
  method: string
  authorized: boolean
  limit: number
  route: string
  priority: number = 2
  offset: number = 0
  validator: string = ''
  accept: string = 'application/json'
  canceled: () => boolean = () => false

  constructor(url: string, route: string, method: string, authorized: boolean, limit: number = API_LIMIT) {
    this.url = url
    this.route = route
    this.method = method
    this.authorized = authorized
    this.limit = limit
  }

  check(): void {
    if (this.canceled()) throw problem(499)
    if (!['GET','POST','DELETE'].includes(this.method)) throw problem(422)
    if (this.route === 'media') {
      if (this.authorized || this.method !== 'GET') throw problem(422)
      publicLink(this.url)
    } else if (this.url.split('?')[0] !== requestUrl(this.route) || /[\s\\#]/.test(this.url)) {
      throw problem(422)
    }
  }
}

export class ResponseMeta {
  status: number = 0
  mime: string = ''
  retry: string = ''
  size: number = 0
  etag: string = ''
  modified: string = ''
  range: string = ''
  encoding: string = ''
}

export function acceptResponse(request: WireRequest, meta: ResponseMeta): void {
  const code = meta.status
  if (code === 429) throw problem(429,retrySeconds(meta.retry))
  if (code !== 200 && !((code === 201 || code === 204) && request.method !== 'GET') &&
      !(code === 206 && request.offset > 0)) throw problem(code)
  if (/^(?:text\/html|application\/xhtml\+xml)(?:$|;)/i.test(meta.mime.trim())) throw problem(422)
  if (meta.size > request.limit) throw problem(413)
}

export function strongValidator(v: string): boolean {
  return !!v && v.length < 512 && /^[\x20-\x7e]+$/.test(v) && !/^W\//i.test(v)
}

export function resumeSize(req: WireRequest, m: ResponseMeta): number {
  acceptResponse(req,m)
  if (m.encoding && m.encoding.toLowerCase() !== 'identity') throw problem(416)
  if (m.status === 200) return m.size
  const match = /^bytes (\d+)-(\d+)\/(\d+)$/.exec(m.range)
  if (m.status !== 206 || !match || !strongValidator(req.validator) ||
    (req.validator !== m.etag && req.validator !== m.modified)) throw problem(416)
  const total = Number(match[3])
  if (Number(match[1]) !== req.offset || Number(match[2]) !== total - 1 ||
    total <= req.offset || total > MAX_BOOK || (m.size && m.size !== total - req.offset)) throw problem(416)
  return total
}
