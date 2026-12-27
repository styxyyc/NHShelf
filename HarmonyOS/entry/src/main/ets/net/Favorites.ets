import { Book, Shelf, editRecord, mergeBook, isLocal } from '../core/Models'
import { FeedResult } from './Codec'
import { problem } from './Policy'

export function setHeart(shelf: Shelf, book: Book, flag: boolean, discovered: boolean = false): void {
  const old = shelf.titles[book.id]
  const value = mergeBook(old, book)
  shelf.titles[book.id] = value
  const record = editRecord(shelf,value)
  if (record.favorite !== flag) {
    record.favorite = flag
    record.savedAt = flag && !discovered ? Date.now() : 0
  }
  record.wasFavorite = record.wasFavorite || flag
  if (!discovered) {
    shelf.favoriteOrder = shelf.favoriteOrder.filter((id: string) => id !== book.id)
    if (flag) shelf.favoriteOrder.unshift(book.id)
  }
}

// 有序前缀可在分页过程中展示。只有页数稳定、编号唯一、总量一致并完整读完，才可信地移除旧收藏。
export class FavoriteSync {
  next: number = 1
  pages: number = 0
  total?: number
  private seen: Set<string> = new Set<string>()
  private order: string[] = []

  receive(shelf: Shelf, page: number, feed: FeedResult): void {
    if (page !== this.next || (page > 1 && (page > this.pages || feed.count !== this.pages ||
      feed.total !== this.total))) throw problem(422)
    if (page === 1) {
      this.pages = feed.count
      this.total = feed.total
    }
    const ids = new Set<string>()
    for (const b of feed.books) {
      if (isLocal(b) || this.seen.has(b.id) || ids.has(b.id)) throw problem(422)
      ids.add(b.id)
    }
    if (this.total !== undefined && this.seen.size + ids.size > this.total) throw problem(422)
    for (const b of feed.books) {
      this.seen.add(b.id)
      this.order.push(b.id)
      setHeart(shelf,b,true,true)
    }
    this.next++
    this.reorder(shelf)
  }

  private reorder(shelf: Shelf): void {
    const local = shelf.favoriteOrder.filter((id:string) => !this.seen.has(id) && !!shelf.records[id]?.favorite)
    shelf.favoriteOrder = this.order.concat(local)
  }

  finish(shelf: Shelf): void {
    if (this.next === 1 || this.next <= this.pages || (this.total !== undefined && this.seen.size !== this.total)) {
      throw problem(422)
    }
    for (const id of Object.keys(shelf.records)) {
      const r = shelf.records[id]
      if (r.favorite && /^[1-9]\d*$/.test(id) && !this.seen.has(id)) {
        r.favorite = false
        r.savedAt = 0
      }
    }
    this.reorder(shelf)
    shelf.lastSync = Date.now()
  }
}
