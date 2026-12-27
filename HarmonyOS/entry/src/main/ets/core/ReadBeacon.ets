import { ReadingSession } from './Reading'
import { languages } from '../net/Codec'
import { Shelf, readRecord, Book, author } from './Models'
import { validId } from './Snapshot'

export const READ_WINDOW_MS: number = 10 * 60 * 1000

export function displayPart(value:string, max:number): string {
  const clean = value.replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g,' ').replace(/\s+/g,' ').trim()
  if (/(?:https?|file|data):|[A-Za-z]:[\\/]|@[^ ]+\.[a-z]{2,}/i.test(clean)) return ''
  const chars = Array.from(clean)
  return chars.length > max ? chars.slice(0,max-1).join('') + '…' : clean
}

export function creditLine(book: Book): string {
  const credit = displayPart(author(book),16)
  const language = displayPart(languages(book)[0] ?? '',8)
  return [credit,language].filter((v:string) => v.length > 0).join('  ·  ')
}

export class ReadFrame {
  page: number
  count: number
  percent: number
  withCover: boolean
  line: string
  title: string = ''
  credit: string = ''
  seconds: number = 0
  fallback: boolean

  constructor(page: number, count: number, withCover: boolean, fallback: boolean) {
    this.page = page
    this.count = count
    this.withCover = withCover
    this.fallback = fallback
    this.percent = Math.floor(100 * page / count)
    this.line = '第 ' + page + ' / ' + count + ' 页  ·  ' + this.percent + '%'
  }
}

// 只展示经确认并已保存的页码。百分比代表位置，不向阅读记录写入“已读完”。
export function readFrame(session: ReadingSession | undefined, hidden: boolean): ReadFrame | undefined {
  if (!session || hidden || !session.writable()) return undefined
  const opts = session.shelf.settings
  if (opts.readWindow !== 1 && opts.readWindow !== 2) return undefined
  const saved = readRecord(session.shelf,session.book.id)
  if (saved.completedRun || saved.page !== session.page || saved.page < 1 || saved.page > session.book.count) return undefined
  const data = new ReadFrame(saved.page,session.book.count,opts.readWindow === 2,opts.readFallback === true)
  if (data.withCover && opts.readIdentity !== false) {
    data.title = displayPart(session.book.title,40)
    data.credit = creditLine(session.book)
  }
  data.seconds = Math.max(0,Math.floor(saved.seconds))
  return data
}

// 一次性恢复上下文只留在当前账号的私有目录。外部 Want 仅含随机票据。
export class ReadTicket {
  token: string
  id: string
  page: number
  until: number

  constructor(token:string, id:string, page:number, now:number) {
    this.token = token
    this.id = id
    this.page = page
    this.until = now + READ_WINDOW_MS
  }
}

export function canReturn(ticket: ReadTicket, token:string, shelf:Shelf, now:number): boolean {
  if (!ticket || token.length < 24 || ticket.token !== token || !validId(ticket.id) ||
      !Number.isFinite(ticket.until) || now >= ticket.until || ticket.until - now > READ_WINDOW_MS ||
      !shelf.settings.history || !(shelf.settings.readWindow > 0)) return false
  const b = shelf.titles[ticket.id]
  const r = shelf.records[ticket.id]
  return !!b && !b.missing && !!r && !r.completedRun && r.page === ticket.page && r.page > 0 && r.page <= b.count
}
