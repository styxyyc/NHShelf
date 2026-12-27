import { Shelf, ReadingRecord, Book, Tag, MAX_COUNT, boundPage, clamp } from './Models'

export function validId(id: string): boolean {
  return typeof id === 'string' && /^(?:local-[a-z0-9-]+|mounted-[a-z0-9-]+|[1-9]\d{0,10})$/.test(id) && id.length <= 96
}

export function validOwner(id: string): boolean {
  return typeof id === 'string' && /^(?:guest|user-[1-9]\d{0,17})$/.test(id)
}

export class Account {
  id: string = 'guest'
  name: string = '访客'
}

export class Accounts {
  active: string = 'guest'
  users: Account[] = [new Account()]
}

export function decodeAccounts(text: string): Accounts {
  const data: Accounts = JSON.parse(text) as Accounts
  if (!data || !validOwner(data.active) || !Array.isArray(data.users) || !data.users.length ||
      !data.users.some((a: Account) => a.id === data.active) ||
      !data.users.every((a: Account) => validOwner(a.id) && typeof a.name === 'string')) {
    throw new Error('账号索引损坏')
  }
  return data
}

export class ReadingDelta {
  revision: number = 0
  record: ReadingRecord
  book?: Book

  constructor(revision: number, record: ReadingRecord, book?: Book) {
    this.revision = revision
    this.record = record
    this.book = book
  }
}

function validBook(book: Book, id: string): boolean {
  if (!book || book.id !== id || typeof book.title !== 'string' || !Array.isArray(book.tags) ||
    !Number.isSafeInteger(book.count) || book.count < 0 || book.count > MAX_COUNT ||
    !book.tags.every((t: Tag) => !!t && typeof t.name === 'string' && typeof t.type === 'string')) return false
  // 早期书目可能只存了标签。恢复派生索引，避免打开详情或匹配相关作品时访问空数组。
  if (!Array.isArray(book.tagIds)) book.tagIds = book.tags.map((t: Tag) => t.id)
  return true
}

export function decodeShelf(json: string, owner: string): Shelf {
  const data: Shelf = JSON.parse(json) as Shelf
  if (!data || data.schema !== 1 || !validOwner(owner) || data.owner !== owner || !data.titles ||
    !data.records || !data.settings || !data.settings.reader || !data.explore || data.explore.queues?.length !== 3 ||
    !Array.isArray(data.mounts) || !Array.isArray(data.transfers) || !Array.isArray(data.searches)) {
    throw new Error('书库版本或归属不符')
  }
  for (const id of Object.keys(data.titles)) {
    const book = data.titles[id]
    if (!validId(id) || !validBook(book, id)) throw new Error('书目有误')
  }
  for (const id of Object.keys(data.records)) {
    const r = data.records[id]
    if (!validId(id) || r.id !== id || !Array.isArray(r.evidence) || !Array.isArray(r.marks)) throw new Error('阅读记录损坏')
  }
  if (!data.revision) data.revision = 0
  return data
}

// 进度以追加方式落盘，崩溃后忽略最后一条未写完的行。已并入完整快照的记录不会重复回放。
export function replay(shelf: Shelf, log: string): number {
  let count = 0
  for (const row of log.split('\n')) {
    if (!row) continue
    try {
      const d: ReadingDelta = JSON.parse(row) as ReadingDelta
      if (!d || !Number.isSafeInteger(d.revision) || d.revision <= shelf.revision || !d.record) continue
      const id = d.record.id
      // 先校验整行，避免损坏的增量只替换了有效书目，影响下一次启动。
      if (!validId(id) || !Array.isArray(d.record.marks) || !Array.isArray(d.record.evidence) ||
        !Number.isSafeInteger(d.record.page) || !Number.isFinite(d.record.fraction)) continue
      const b = d.book ?? shelf.titles[id]
      if (!validBook(b, id) || b.count === 0) continue
      d.record.page = d.record.page > 0 ? boundPage(d.record.page, b.count) : 0
      d.record.fraction = clamp(d.record.fraction, 0, 1)
      if (d.book) shelf.titles[id] = b
      shelf.records[id] = d.record
      shelf.revision = d.revision
      count++
    } catch (_) {
      // 上次休眠时可能只写出半条。
    }
  }
  return count
}
