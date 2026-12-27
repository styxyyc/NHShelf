import { taskpool } from '@kit.ArkTS'
import { Mount, Book } from '../core/Models'
import { targets, scanAndIndex, ScanRequest, ScanResult } from './VolumeScan'

@Concurrent
async function runVolume(json:string):Promise<string> {
  return scanAndIndex(JSON.parse(json) as ScanRequest)
}

@Concurrent
function runCloud(mount:string,book:string):string[] {
  return targets(JSON.parse(mount) as Mount,JSON.parse(book) as Book)
}

export class VolumeWorker {
  private current?:taskpool.Task

  async scan(input:ScanRequest,onProgress:(n:number,total:number) => void):Promise<ScanResult> {
    const job = new taskpool.Task(runVolume,JSON.stringify(input))
    this.current = job
    job.onReceiveData(onProgress)
    try {
      return JSON.parse(await taskpool.execute(job) as string) as ScanResult
    } finally { this.current = undefined }
  }

  async cloud(m:Mount,b:Book):Promise<string[]> {
    return await taskpool.execute(runCloud,JSON.stringify(m),JSON.stringify(b)) as string[]
  }

  cancel():void {
    try { if (this.current) taskpool.cancel(this.current) } catch (_) {}
  }
}
