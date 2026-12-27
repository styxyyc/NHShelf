import { taskpool } from '@kit.ArkTS'
import { QueueItem } from '../core/Models'
import { RankingJob, rankJob } from './RankingJob'

@Concurrent
function rankInBackground(json:string):string {
  return rankJob(json)
}

export async function runRanking(job:RankingJob):Promise<QueueItem[]> {
  const task = new taskpool.Task(rankInBackground,JSON.stringify(job))
  return JSON.parse(await taskpool.execute(task) as string) as QueueItem[]
}
