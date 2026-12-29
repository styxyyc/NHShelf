import { util } from '@kit.ArkTS'
import { Book, Shelf } from '../core/Models'
import { keyFor, fromKey } from './Entries'
import { profile } from './Portable'
import { exchange } from '../core/NativeShelf'

class Position {
  page:number
  furthest:number
  total:number
  constructor(page:number, count:number) {
    this.page = page
    this.furthest = page
    this.total = count
  }
}

function edition(b:Book):string {
  return (/^[0-9]{1,64}$/.test(b.mediaId) ? 'media-'+b.mediaId+'-' : '')+'pages-'+b.count
}

class Change {
  work:string
  edition:string
  field:string
  revision:number
  device:string = 'harmony'
  value:Position|boolean|null
  constructor(b:Book,field:string,value:Position|boolean,revision:number) {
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
    if (r.favorite) packet.records.push(new Change(b,'favorite',true,s.revision))
    if (r.laterAt > 0) packet.records.push(new Change(b,'later',true,s.revision))
    if (r.page > 0 && r.page <= b.count) {
      packet.records.push(new Change(b,'reading',new Position(r.page,b.count),s.revision))
    }
  }
  return JSON.stringify(checked(profile,JSON.stringify(packet)))
}

export function applyPacket(s:Shelf,packet:string):void {
  for (const row of checked(profile(s.owner),packet).records) {
    if (!row.work.startsWith('site-')) continue
    const id = fromKey(row.work)
    const b = s.titles[id]
    const r = s.records[id]
    if (!b || !r) continue
    if (row.field === 'favorite' && row.edition === 'work') r.favorite = row.value === true
    if (row.field === 'later' && row.edition === 'work') r.laterAt = row.value ? r.laterAt || Date.now() : 0
    if (row.field === 'reading' && row.edition === edition(b)) {
      const position = row.value as Position|null
      if (position && position.total !== b.count) throw new Error('作品页数不符')
      const page = position?.page ?? 0
      if (page !== r.page) r.fraction = 0
      r.page = page
    }
  }
}
