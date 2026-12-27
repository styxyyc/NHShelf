import { rcp } from '@kit.RemoteCommunicationKit'
import { fileIo as fs } from '@kit.CoreFileKit'
import { util } from '@kit.ArkTS'
import { AGENT, acceptResponse, problem, keyValue, SiteError, WireRequest, ResponseMeta } from './Policy'
import type { Wire } from './Catalog'
import { discardFile, writeFile } from '../storage/Files'
import { inspectImage } from '../storage/Images'
import { Incoming } from './Incoming'

function field(fields: rcp.ResponseHeaders, key: string): string {
  const name = Object.keys(fields).find((k:string) => k.toLowerCase() === key)
  if (!name) return ''
  const v = fields[name]
  return typeof v === 'string' ? v : v?.[0] ?? ''
}

function parseHeaders(code: number, fields: rcp.ResponseHeaders): ResponseMeta {
  const info = new ResponseMeta()
  info.status = code
  info.mime = field(fields,'content-type')
  info.retry = field(fields,'retry-after')
  info.etag = field(fields,'etag')
  info.modified = field(fields,'last-modified')
  info.range = field(fields,'content-range')
  info.encoding = field(fields,'content-encoding')
  const length = field(fields,'content-length')
  if (/^\d+$/.test(length)) info.size = Number(length)
  return info
}

// 每个账号一条独立会话。Key 在发送前临时取出，禁止重定向、调试报文和异常明文。
class Failure {
  error?: SiteError
  raise(): void {
    if (this.error) throw this.error
  }
}

export class NativeWire implements Wire {
  private session: rcp.Session
  private credentials: () => Promise<string>
  private closed: boolean = false

  constructor(key: () => Promise<string> = async () => '') {
    this.credentials = key
    this.session = rcp.createSession({
      requestConfiguration: {
        transfer: { autoRedirect: false,timeout: {connectMs:12000,transferMs:45000} },
        security: { remoteValidation:'system' },
        tracing: { verbose:false,plaintextInException:false }
      }
    })
  }

  abort(): void {
    this.closed = true
    this.credentials = async () => ''
    try {
      this.session.cancel()
      this.session.close()
    } catch (_) {}
  }

  private async transfer(req: WireRequest, sink?: Incoming): Promise<ArrayBuffer> {
    req.check()
    if (this.closed) throw problem(499)
    const headers: rcp.RequestHeaders = { 'accept':req.accept,'user-agent':AGENT,'cache-control':'no-store' }
    if (req.authorized) headers['authorization'] = 'Key ' + keyValue(await this.credentials())
    if (sink) {
      headers['accept-encoding'] = 'identity'
      if (req.offset) {
        headers['range'] = 'bytes=' + req.offset + '-'
        headers['if-range'] = req.validator
      }
    }
    req.check()
    if (this.closed) throw problem(499)
    const request = new rcp.Request(req.url,req.method,headers)
    let code = 0
    let header: rcp.ResponseHeaders | undefined = undefined
    const failure = new Failure()
    let bytes = 0
    const chunks: Uint8Array[] = []
    const cancel = (reason: SiteError): void => {
      if (failure.error) return
      failure.error = reason
      try {
        this.session.cancel(request)
      } catch (_) {}
    }
    const consume = (block:ArrayBuffer): void => {
      if (failure.error) return
      if (req.canceled() || this.closed) {
        cancel(problem(499))
        return
      }
      bytes += block.byteLength
      if (bytes > req.limit) {
        cancel(problem(413))
        return
      }
      try {
        const meta = code >= 200 && header !== undefined ? parseHeaders(code,header) : undefined
        if (meta) acceptResponse(req,meta)
        if (sink) sink.accept(block,meta)
        else if (block.byteLength) chunks.push(new Uint8Array(block.slice(0)))
      } catch (e) {
        cancel(e instanceof SiteError ? e : new SiteError(507,'保存数据失败，请检查本机空间'))
      }
    }
    request.configuration = {
      transfer: { autoRedirect:false, timeout: {connectMs:12000,transferMs:sink ? 3600000 : 45000,inactivityMs:30000} },
      security: {remoteValidation:'system'},
      tracing: {
        verbose:false, plaintextInException:false,
        httpEventsHandler: {
          onStatusCodeReceive: (v: number) => { code = v },
          onHeaderReceive: (v:rcp.ResponseHeaders) => { header = v }
        }
      }
    }
    request.destination = consume
    const timer = setInterval(() => {
      if (this.closed || req.canceled()) cancel(problem(499))
    },200)
    try {
      const response = await this.session.fetch(request)
      failure.raise()
      if (this.closed || req.canceled()) throw problem(499)
      const result = parseHeaders(response.statusCode,response.headers)
      acceptResponse(req,result)
      if (bytes === 0 && response.body?.byteLength) consume(response.body)
      failure.raise()
      if (sink) {
        await sink.finish(result)
        return new ArrayBuffer(0)
      }
      const data = new Uint8Array(bytes)
      let offset = 0
      for (const item of chunks) {
        data.set(item,offset)
        offset += item.length
      }
      return data.buffer as ArrayBuffer
    } catch (error) {
      failure.raise()
      if (error instanceof SiteError) throw error
      if (this.closed || req.canceled()) throw problem(499)
      throw problem(0)
    } finally {
      clearInterval(timer)
      headers['authorization'] = undefined
      request.headers = {}
      chunks.length = 0
    }
  }

  async text(req: WireRequest): Promise<string> {
    const data = await this.transfer(req)
    if (!data.byteLength) return ''
    try {
      return util.TextDecoder.create('utf-8',{fatal:true}).decodeToString(new Uint8Array(data))
    } catch (_) {
      throw problem(422)
    }
  }

  async image(req: WireRequest, dest: string): Promise<void> {
    const data = await this.transfer(req)
    const temp = dest + '.incoming'
    try {
      await inspectImage(data)
      writeFile(temp,data)
      fs.renameSync(temp,dest)
    } catch (_) {
      discardFile(temp)
      throw new Error('无效图片或缓存空间不足')
    }
  }

  async download(req: WireRequest,dest: string,progress:(bytes:number,total:number) => void): Promise<void> {
    const sink = new Incoming(req,dest,progress)
    try {
      await this.transfer(req,sink)
    } finally {
      sink.close()
    }
  }
}
