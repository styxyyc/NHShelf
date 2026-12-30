import { Book, Shelf, SmartRule, author } from './Models'
import { languages } from '../net/Codec'

export function languageCode(raw:string):string {
  const value = raw.trim().toLowerCase()
  if (['zh','zh-cn','zh-hans','zh-hant','zh-tw','zh-hk','chinese','中文','简体中文','繁体中文','繁體中文'].includes(value)) return 'zh'
  if (['ja','jp','ja-jp','jpn','japanese','日文','日本語'].includes(value)) return 'ja'
  if (['en','eng','en-us','en-gb','english','英文'].includes(value)) return 'en'
  if (['ko','ko-kr','kor','korean','韩文'].includes(value)) return 'ko'
  if (value === '多语言') return 'multi'
  if (['未知','unknown','n/a'].includes(value)) return 'und'
  return value
}

function bookLanguage(book:Book):string {
  const codes:string[] = []
  for (const name of languages(book)) {
    const code = languageCode(name)
    if (!['','translated','translation','rewrite','original','und'].includes(code) && !codes.includes(code)) codes.push(code)
  }
  if (codes.length === 0) return 'und'
  if (codes.length === 1) return codes[0]
  if (codes.includes('multi') || codes.filter((code:string) => ['zh','ja','en','ko'].includes(code)).length > 1) return 'multi'
  return codes.join('、')
}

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
      language:bookLanguage(book),
      pages:book.count, current:record?.page ?? 0, furthest:record?.furthestPage ?? 0,
      finished:(record?.finishedAt ?? 0) > 0 || record?.completedRun === true, multi:false
    }
    items.push(item)
  }
  const mapped:SmartRule = {state:rule.state, query:rule.query, language:languageCode(rule.language), minPages:rule.minPages}
  const request:SmartRequest = {op:'smart', items:items, rule:mapped}
  const ids = JSON.parse(calculate(request)) as string[]
  return ids.map((id:string) => shelf.titles[id])
}
