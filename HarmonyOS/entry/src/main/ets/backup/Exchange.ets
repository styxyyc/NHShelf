import { util } from '@kit.ArkTS'
import { Book, Shelf, editRecord } from '../core/Models'
import { keyFor, fromKey } from './Entries'
import { profile } from './Portable'
import { exchange } from '../core/NativeShelf'

class Position {
  page:number
  furthest:number
  total:number
  constructor(page:number, count:number, high:number) {
    this.page = page
    this.furthest = Math.min(count,Math.max(page,high))
    this.total = count
  }
}

function edition(b:Book):string {
  const cover = /^\/?galleries\/([^/]+)\/[^/]+$/.exec(b.cover)
  const media = b.mediaId || cover?.[1]
  if (media && !/^[0-9]{1,64}$/.test(media)) return ''
  return (media ? 'media-'+media+'-' : '')+'pages-'+b.count
}

class Change {
  work:string
  edition:string
  field:string
  revision:number
  device:string = 'harmony'
  extensions?:Record<string,Object>
  value:Position|boolean|null
  constructor(b:Book,field:string,value:Position|boolean|null,revision:number) {
    this.work = keyFor(b.id)
    this.edition = field === 'reading' ? edition(b) : 'work'
    this.field = field
    this.value = value
    this.revision = Math.max(1,revision)
  }
}

class Packet {
  profile:string
  version:number = 1
  records:Change[] = []
  constructor(profile:string) { this.profile = profile }
}

function checked(profile:string, packet:string):Packet {
  const encoder = new util.TextEncoder()
  const base = encoder.encodeInto(JSON.stringify(new Packet(profile)))
  return JSON.parse(exchange(base.buffer as ArrayBuffer,encoder.encodeInto(packet).buffer as ArrayBuffer,false)) as Packet
}

// A portable backup is a snapshot. Absence is not a deletion.
export function capture(s:Shelf,profile:string):string {
  const packet = new Packet(profile)
  for (const id of Object.keys(s.records)) {
    const b = s.titles[id]
    if (!b || !keyFor(id).startsWith('site-')) continue
    const r = s.records[id]
    const add = (field:string,value:Position|boolean|null):void => {
      const saved = r.exchangeBase?.[field]
      const old = saved ? JSON.parse(saved) as Change : undefined
      const row = new Change(b,field,value,s.revision)
      if (old && old.edition === row.edition && old.work === row.work) {
        if (JSON.stringify(old.value) === JSON.stringify(value)) {
          packet.records.push(old)
          return
        }
        row.revision = Math.max(row.revision,old.revision+1)
        row.extensions = old.extensions
      } else if (value === null) return
      packet.records.push(row)
    }
    add('favorite',r.favorite ? true : null)
    add('later',r.laterAt > 0 ? true : null)
    if (b.count > 0 && r.page <= b.count && edition(b)) {
      add('reading',r.page > 0 ? new Position(r.page,b.count,r.furthestPage ?? r.page) : null)
    }
  }
  return JSON.stringify(checked(profile,JSON.stringify(packet)))
}

export function applyPacket(s:Shelf,packet:string,standalone:boolean = false):number {
  const changed = new Set<string>()
  for (const row of checked(profile(s.owner),packet).records) {
    if (!row.work.startsWith('site-')) continue
    const id = fromKey(row.work)
    const b = s.titles[id]
    if (!b || row.edition !== (row.field === 'reading' ? edition(b) : 'work')) continue
    const r = editRecord(s,b)
    if (!r.exchangeBase) r.exchangeBase = {}
    r.exchangeBase[row.field] = JSON.stringify(row)
    changed.add(id)
    if (row.field === 'favorite') r.favorite = row.value === true
    if (row.field === 'later') r.laterAt = row.value ? r.laterAt || Date.now() : 0
    if (row.field === 'reading') {
      const position = row.value as Position|null
      if (position && position.total !== b.count) throw new Error('作品页数不符')
      const page = position?.page ?? 0
      if (page !== r.page) r.fraction = 0
      if (standalone && page !== r.page) {
        r.lastRead = page ? Date.now() : 0
        r.completedRun = page > 0 && page === b.count
      }
      r.furthestPage = position ? Math.max(position.furthest,r.furthestPage ?? r.page) : 0
      r.page = page
    }
  }
  if (standalone) {
    s.favoriteOrder = s.favoriteOrder.filter((id:string) => !changed.has(id) || s.records[id].favorite)
    const ordered = new Set<string>(s.favoriteOrder)
    changed.forEach((id:string) => {
      if (s.records[id].favorite && !ordered.has(id)) s.favoriteOrder.push(id)
    })
  }
  return changed.size
}
