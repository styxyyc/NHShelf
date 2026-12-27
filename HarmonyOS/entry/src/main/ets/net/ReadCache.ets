import { SiteError } from './Policy'

class Entry<T> {
  value: T
  cost: number
  time: number
  constructor(value: T, cost: number, time: number) {
    this.value = value
    this.cost = cost
    this.time = time
  }
}

export class ReadCache<T> {
  private records: Map<string,Entry<T>> = new Map<string,Entry<T>>()
  private running: Map<string,Promise<T>> = new Map<string,Promise<T>>()
  private epoch: number = 0
  private used: number = 0
  private maximum: number
  private limit: number

  constructor(maximum: number, limit: number) {
    this.maximum = maximum
    this.limit = limit
  }

  clear(): void {
    this.epoch++
    this.used = 0
    this.records.clear()
    this.running.clear()
  }

  async get(key: string, lifetime: number, reload: boolean, load: () => Promise<T>,
    cost: (v:T) => number, sanitize?: (v:T) => T): Promise<T> {
    const old = this.records.get(key)
    const alive = reload ? Math.min(lifetime,12000) : lifetime
    if (old && Date.now() - old.time < alive) return old.value
    const existing = this.running.get(key)
    if (existing) return existing
    const epoch = this.epoch
    const task = load().then((value:T) => {
      const bytes = cost(value)
      if (epoch === this.epoch && bytes <= this.limit) {
        const entry = new Entry<T>(sanitize ? sanitize(value) : value,bytes,Date.now())
        this.used += bytes - (old?.cost ?? 0)
        this.records.delete(key)
        this.records.set(key,entry)
        while (this.records.size > this.maximum || this.used > this.limit) {
          const oldest = Array.from(this.records.keys())[0]
          this.used -= this.records.get(oldest)?.cost ?? 0
          this.records.delete(oldest)
        }
      }
      return value
    }).catch((error:Error) => {
      if (epoch === this.epoch && old && error instanceof SiteError && error.status === 429 &&
        Date.now() - old.time < 3600000) return old.value
      throw error
    })
    this.running.set(key,task)
    try {
      return await task
    } finally {
      if (this.running.get(key) === task) this.running.delete(key)
    }
  }
}
