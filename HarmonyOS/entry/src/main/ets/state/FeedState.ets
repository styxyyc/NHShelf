import { Book, Tag, mergeBook, normalize } from '../core/Models'
import { Catalog, Feed } from '../net/Catalog'
import { SiteError } from '../net/Policy'
import { languages } from '../net/Codec'
import { calculate } from '../core/DiscoveryCore'

export function errorLabel(e: Error): string {
  if (e instanceof SiteError) return e.message
  return e?.message && e.message.length < 90 && /^[一-龥，。a-zA-Z0-9 、]+$/.test(e.message) &&
    /[一-龥]/.test(e.message) ? e.message : '暂时无法取得数据，请稍后再试'
}

class PageRow {
  id:string
  title:string
  languages:string[]
  constructor(b:Book) {
    this.id=b.id
    this.title=normalize(b.title+' '+b.original)
    this.languages=languages(b)
  }
}

class FilterRequest {
  op:string='page'
  rows:PageRow[]
  ignored:string[]
  language:string
  constructor(items:Book[],language:string,ignored:string[]) {
    this.rows=items.map((b:Book)=>new PageRow(b))
    this.ignored=ignored
    this.language=language
  }
}

@ObservedV2
export class FeedState {
  @Trace feed: Feed = new Feed()
  @Trace items: Book[] = []
  @Trace page: number = 0
  @Trace pages: number = 0
  @Trace failed: string = ''
  @Trace loading: boolean = false
  @Trace filter: string = ''
  @Trace ignored: string[] = []
  @Trace version: number = 0
  @Trace total: number = 0
  private base: Book[] = []
  private revision: number = 0
  private api?: Catalog

  bind(api: Catalog, feed: Feed, ignored: string[]): void {
    this.api = api
    this.ignored = ignored
    this.reset(feed)
  }

  reset(feed: Feed): void {
    this.revision++
    this.feed = feed
    this.page = 0
    this.pages = 0
    this.total = 0
    this.failed = ''
    this.loading = false
    this.items = []
    this.base = []
    this.filter = ''
    this.version++
  }

  applyFilter(value: string): void {
    this.filter = value
    const exclusions = this.ignored.map((s:string) => normalize(s)).filter((s:string) => s.length > 0)
    if (!value && !exclusions.length) {
      this.items=this.base.slice()
      return
    }
    const matches=JSON.parse(calculate(new FilterRequest(this.base,value,exclusions))) as number[][]
    this.items=matches.map((pair:number[])=>this.base[pair[0]])
  }

  async fetch(refresh: boolean = false): Promise<void> {
    if (!this.api || this.loading || (!refresh && this.page && this.page >= this.pages)) return
    if (this.feed.kind === 'search' && !this.feed.query.length) return
    const token = ++this.revision
    const page = refresh ? 1 : this.page + 1
    this.loading = true
    this.failed = ''
    try {
      const value = await this.api.list(this.feed,page,refresh)
      if (this.revision !== token) return
      const all = page === 1 ? [] as Book[] : this.base.slice()
      const seen = new Set<string>(all.map((b:Book) => b.id))
      for (const b of value.books) {
        if (!seen.has(b.id)) {
          seen.add(b.id)
          all.push(b)
        }
      }
      this.page = page
      this.pages = value.count
      this.total = value.total ?? 0
      this.base = all
      this.applyFilter(this.filter)
    } catch (error) {
      if (this.revision === token) this.failed = errorLabel(error as Error)
    } finally {
      if (this.revision === token) this.loading = false
    }
  }
}

@ObservedV2
export class TagState {
  @Trace group: number = 0
  @Trace items: Tag[] = []
  @Trace page: number = 0
  @Trace pages: number = 0
  @Trace loading: boolean = false
  @Trace failed: string = ''
  @Trace filter: string = ''
  private token: number = 0

  async load(api: Catalog, types: string[], key: number, page: number): Promise<void> {
    const revision = ++this.token
    if (this.group !== key) {
      this.items = []
      this.page = 0
      this.pages = 0
      this.filter = ''
    }
    this.group = key
    this.loading = true
    this.failed = ''
    try {
      const data = await api.directory(types[key],page)
      if (revision !== this.token) return
      this.page = page
      this.pages = data.count
      this.items = data.items
    } catch (e) {
      if (revision === this.token) this.failed = errorLabel(e as Error)
    } finally {
      if (revision === this.token) this.loading = false
    }
  }
}
