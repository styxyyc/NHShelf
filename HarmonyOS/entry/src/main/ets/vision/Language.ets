import { Book, Tag } from '../core/Models'
import { Line } from './Lettering'

export const CODES: string[] = ['zh','zh-Hant','ja','en','ko','es','fr','de','it','pt','ru','vi','th','id','ar']
export const NAMES: string[] = ['简体中文','繁体中文','日语','英语','韩语','西班牙语','法语','德语','意大利语','葡萄牙语',
  '俄语','越南语','泰语','印度尼西亚语','阿拉伯语']
const ALIASES: string[] = ['chinese','traditional chinese','japanese','english','korean','spanish','french','german',
  'italian','portuguese','russian','vietnamese','thai','indonesian','arabic']

export function language(code: string, fallback: string = 'auto'): string {
  if (code === 'zh-Hans') return 'zh'
  return CODES.includes(code) ? code : fallback
}

export function languageName(code: string): string {
  if (code === 'mixed') return '多语种'
  return NAMES[CODES.indexOf(language(code))] ?? '自动识别'
}

export function chinese(code: string): boolean { return code === 'zh' || code === 'zh-Hant' }

export function hintFor(book: Book): string {
  const marks: string[] = []
  for (const tag of book.tags.filter((t: Tag) => t.type === 'language')) {
    const key = tag.name.trim().toLowerCase()
    let code = CODES[ALIASES.indexOf(key)] ?? CODES[NAMES.indexOf(key)] ?? language(key,'')
    if (/^zh-(tw|hk|hant)$|繁體|繁体/.test(key)) code = 'zh-Hant'
    if (/^zh-(cn|sg|hans)$|中文|简体/.test(key)) code = 'zh'
    if (key === '日文') code = 'ja'
    if (key === '英文') code = 'en'
    if (key === '韩文') code = 'ko'
    if (code && !marks.includes(code)) marks.push(code)
  }
  return marks.length === 1 ? marks[0] : ''
}

export function detectSource(blocks: Line[], selected: string, hint: string): string {
  const fixed = language(selected)
  if (fixed !== 'auto') return fixed
  const text = blocks.map((b: Line) => b.text).join(' ').slice(0,10000)
  if (/[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d]/.test(text)) return 'ja'
  if (/[\uac00-\ud7af\u1100-\u11ff\u3131-\u318e]/.test(text)) return 'ko'
  if (/[\u0e01-\u0e5b]/.test(text)) return 'th'
  if (/[\u0600-\u06ff]/.test(text)) return 'ar'
  if (/[\u0400-\u04ff]/.test(text)) return 'ru'
  const han = text.match(/[\u3400-\u9fff]/g)?.length ?? 0
  const latin = text.match(/[a-zA-Z\u00c0-\u024f\u1e00-\u1eff]/g)?.length ?? 0
  if (han > 0 && han * 2 >= latin) {
    if (hint === 'ja' || hint === 'ko') return hint
    return hint === 'zh-Hant' || /[這嗎們說來學愛見會聽對讓還點國開門書讀車裡時長風體寫關麼從頭謝]/.test(text) ? 'zh-Hant' : 'zh'
  }
  if (latin > 0) {
    if (['en','es','fr','de','it','pt','vi','id'].includes(hint)) return hint
    if (/[¿¡ñ]/i.test(text)) return 'es'
    if (/[ßäöü]/i.test(text)) return 'de'
    if (/[ãõ]/i.test(text)) return 'pt'
    if (/[œçèêà]/i.test(text)) return 'fr'
    if (/[đơưă\u1ea0-\u1ef9]/i.test(text)) return 'vi'
    return 'en'
  }
  return hint || 'auto'
}

// Kana and Hangul are stronger clues than the language tag of the whole book.
// A short Han-only interjection can borrow the context of the surrounding Japanese text.
export function blockLanguages(blocks: Line[], selected: string, hint: string): string[] {
  const overall = detectSource(blocks, selected, hint)
  const context = !hint && (overall === 'ja' || overall === 'ko') ? overall : hint
  return blocks.map((block: Line) => detectSource([block],selected,context))
}

export function sourceLabel(codes: string[]): string {
  if (!codes.length) return ''
  if (codes.every((code: string) => chinese(code))) return codes.includes('zh-Hant') ? 'zh-Hant' : 'zh'
  return codes.every((code: string) => code === codes[0]) ? codes[0] : 'mixed'
}

// OpenCC dictionaries map one term to one or more variants. Match the longest
// available phrase before falling back to the first listed character mapping.
export class ScriptTable {
  private terms: Map<string,string> = new Map<string,string>()
  private lengths: Map<string,number> = new Map<string,number>()

  add(data: string): void {
    for (const line of data.split('\n')) {
      const tab = line.indexOf('\t')
      if (tab < 1 || line.startsWith('#')) continue
      const key = line.slice(0, tab)
      const replacement = line.slice(tab + 1).trim().split(' ')[0]
      if (!replacement || key.length > 64) continue
      this.terms.set(key, replacement)
      const head = key.charAt(0)
      this.lengths.set(head, Math.max(key.length, this.lengths.get(head) ?? 0))
    }
  }

  convert(text: string): string {
    let value = ''
    for (let start = 0; start < text.length;) {
      const head = text.charAt(start)
      const longest = Math.min(this.lengths.get(head) ?? 0, text.length - start)
      let part = ''
      let n = longest
      for (; n > 0; n--) {
        part = this.terms.get(text.slice(start, start + n)) ?? ''
        if (part) break
      }
      value += part || head
      start += Math.max(1, n)
    }
    return value
  }
}
