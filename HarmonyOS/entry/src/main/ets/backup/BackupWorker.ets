import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool } from '@kit.ArkTS'
import { Shelf } from '../core/Models'
import { decodeShelf } from '../core/Snapshot'
import { LibraryStore } from '../storage/LibraryStore'
import { folderFor, discardDir, exists } from '../storage/Files'
import { BackupTarget, Audit, Restored, saveBackup, inspectBackup, restoreBackup } from './BackupFiles'

@Concurrent
async function work(action:string,selection:string,contents:string,code:string,expected:string,options:boolean):Promise<string> {
  const target = JSON.parse(selection) as BackupTarget
  try {
    if (action === 'save') return JSON.stringify(await saveBackup(target,contents,code))
    if (action === 'check') return JSON.stringify(await inspectBackup(target,contents,code))
    if (action !== 'restore') throw new Error('不支持的备份操作')
    return JSON.stringify(await restoreBackup(target,contents,code,JSON.parse(expected) as Audit,options))
  } catch (e) {
    throw new Error((e as Error).message || '无法打开备份')
  }
}

export class BackupWorker {
  private task?:taskpool.Task
  async run(action:string,target:BackupTarget,s:Shelf,code:string,report:(n:number,total:number) => void,
    expected:Audit = new Audit(),options:boolean = false):Promise<string> {
    if (this.task) throw new Error('正在处理备份')
    const t = new taskpool.Task(work,action,JSON.stringify(target),JSON.stringify(s),code,JSON.stringify(expected),options)
    t.onReceiveData(report)
    this.task = t
    try {
      return await taskpool.execute(t) as string
    } finally { this.task = undefined }
  }

  cancel():void {
    if (this.task) {
      try { taskpool.cancel(this.task) } catch (_) {}
    }
  }
}

export function commitRestore(store:LibraryStore,old:Shelf,expected:Audit,result:Restored):void {
  const moved:string[] = []
  const prefix = store.root+'/books/.restore-'
  if (!result.stage.startsWith(prefix) || !/^[A-Za-z0-9-]+$/.test(result.stage.slice(prefix.length))) {
    throw new Error('未完成恢复，工作目录校验失败')
  }
  try {
    if (old !== store.shelf || expected.revision !== old.revision) throw new Error('书库发生变化，请重新检查')
    const next = decodeShelf(result.snapshot,old.owner)
    for (const id of result.fresh) {
      const dir = folderFor(store.root,id)
      if (exists(dir) || !next.titles[id] || next.titles[id].missing) throw new Error('已有副本，保留原书库')
      fs.renameSync(result.stage+'/'+id,dir)
      moved.push(id)
    }
    store.shelf = next
    store.save()
  } catch (error) {
    if (store.shelf.owner === old.owner) store.shelf = old
    for (const id of moved) discardDir(folderFor(store.root,id))
    throw new Error((error as Error).message)
  } finally {
    discardDir(result.stage)
  }
}
