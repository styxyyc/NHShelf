import { Book, Shelf, SmartRule, author, Tag } from './Models'

interface SmartItem {
  id: string
  title: string
  author: string
  language: string
  pages: number
  current: number
  furthest: number
  finished: boolean
  multi: boolean
}

interface SmartRequest {
  op: string
  items: SmartItem[]
  rule: SmartRule
}

export function smartBooks(shelf:Shelf, rule:SmartRule, calculate:(request:Object)=>string):Book[] {
  const items:SmartItem[] = []
  for (const id of Object.keys(shelf.titles)) {
    const book = shelf.titles[id]
    if (book.missing) continue
    const record = shelf.records[id]
    const item:SmartItem = {
      id:id, title:book.title, author:author(book),
      language:book.tags.find((tag:Tag) => tag.type === 'language')?.name ?? '',
      pages:book.count, current:record?.page ?? 0, furthest:record?.furthestPage ?? 0,
      finished:(record?.finishedAt ?? 0) > 0, multi:false
    }
    items.push(item)
  }
  const request:SmartRequest = {op:'smart', items:items, rule:rule}
  const ids = JSON.parse(calculate(request)) as string[]
  return ids.map((id:string) => shelf.titles[id])
}
