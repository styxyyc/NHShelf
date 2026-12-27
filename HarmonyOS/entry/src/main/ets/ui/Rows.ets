export class Rows implements IDataSource {
  private listeners: DataChangeListener[] = []
  private count: number = 0
  generation: number = 0

  totalCount(): number {
    return this.count
  }

  getData(index: number): number {
    return index
  }

  set(count: number): void {
    this.count = count
    this.generation++
    for (const listener of this.listeners) listener.onDataReloaded()
  }

  registerDataChangeListener(listener: DataChangeListener): void {
    if (!this.listeners.includes(listener)) this.listeners.push(listener)
  }

  unregisterDataChangeListener(listener: DataChangeListener): void {
    this.listeners = this.listeners.filter((value: DataChangeListener) => value !== listener)
  }
}

export function columns(width: number, desired: number, minimum: number = 2, maximum: number = 8): number {
  return Math.max(minimum, Math.min(maximum, Math.floor((width + 8) / desired)))
}

export function cells(count: number): number[] {
  const result: number[] = []
  for (let i = 0; i < count; i++) result.push(i)
  return result
}
