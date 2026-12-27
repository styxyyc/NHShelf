import { problem, WireRequest } from './Policy'
import { clamp } from '../core/Models'

class Ticket {
  priority: number
  constructor(priority: number) { this.priority = priority }
}

export function routeName(path: string): string {
  if (path.startsWith('tags/') && path !== 'tags/ids') return 'tags/*'
  return path.replace(/\/[0-9]+(?=\/|$)/g, '/*')
}

export function budget(route: string, authorized: boolean): number {
  if (route === 'galleries/popular') return 8
  if (route === 'search') return authorized ? 20 : 10
  if (route === 'galleries/*') return authorized ? 45 : 20
  if (route === 'galleries/*/related') return authorized ? 30 : 12
  if (route === 'galleries/*/favorite' || route === 'tags/ids') return 15
  if (route === 'galleries/*/download') return 7
  if (route === 'favorites') return 25
  if (route === 'user') return 45
  return authorized ? 30 : 15
}

export function pause(ms: number): Promise<void> {
  return new Promise<void>((resolve: () => void) => { setTimeout(resolve,ms) })
}

export class Throttle {
  until: number = 0
  private recent: Map<string,number[]> = new Map<string,number[]>()
  private media: Ticket[] = []
  private apiAfter: number = 0
  private mediaAfter: number = 0
  private favoritesAfter: number = 0
  private waits: Map<Ticket,number> = new Map<Ticket,number>()
  remember: (until: number) => void = () => {}
  changed: () => void = () => {}
  now: () => number = () => Date.now()
  sleep: (ms: number) => Promise<void> = pause

  restore(value: number): void {
    const now = this.now()
    if (value > now) this.until = Math.min(now + 86400000, value)
  }

  hold(seconds: number): void {
    this.until = Math.max(this.until, this.now() + clamp(seconds,1,86400) * 1000)
    this.remember(this.until)
    this.changed()
  }

  deadline(): number {
    const now = this.now()
    if (this.until > now) return this.until
    let deadline = 0
    this.waits.forEach((d:number) => {
      if (d > now && (!deadline || d < deadline)) deadline = d
    })
    return deadline
  }

  delay(path: string, signed: boolean, now: number): number {
    if (this.until > now) throw problem(429,Math.ceil((this.until-now)/1000))
    if (path === 'media') return Math.max(0,this.mediaAfter - now)
    const next = path === 'favorites' ? Math.max(this.apiAfter,this.favoritesAfter) : this.apiAfter
    if (next > now) return next-now
    const route = routeName(path)
    const span = route === 'galleries/*/download' ? 301000 : 60000
    const window = (this.recent.get(route) ?? []).filter((n:number) => now - n < span)
    if (window.length >= budget(route,signed)) return Math.max(1,window[0]+span-now)
    return 0
  }

  private take(path: string, now: number): void {
    if (path === 'media') {
      this.mediaAfter = now + 120
      return
    }
    const route = routeName(path)
    const span = route === 'galleries/*/download' ? 301000 : 60000
    const window = (this.recent.get(route) ?? []).filter((n:number) => now-n < span)
    window.push(now)
    this.recent.set(route,window)
    this.apiAfter = now + 240
    if (path === 'favorites') this.favoritesAfter = now + 1200
  }

  async acquire(req: WireRequest): Promise<void> {
    const ticket = new Ticket(req.priority)
    const media = req.route === 'media'
    if (media) {
      const index = this.media.findIndex((t: Ticket) => t.priority < req.priority)
      this.media.splice(index < 0 ? this.media.length : index,0,ticket)
    }
    try {
      while (true) {
        if (req.canceled()) throw problem(499)
        const now = this.now()
        const wait = this.delay(req.route,req.authorized,now)
        if (wait > 0) {
          if (wait >= 1500 && !this.waits.has(ticket)) {
            this.waits.set(ticket,now + wait)
            this.changed()
          }
          await this.sleep(Math.min(300,wait))
        } else if (media && this.media[0] !== ticket) {
          await this.sleep(12)
        } else {
          this.take(req.route,now)
          return
        }
      }
    } finally {
      if (media) this.media = this.media.filter((t: Ticket) => t !== ticket)
      if (this.waits.delete(ticket)) this.changed()
    }
  }
}
