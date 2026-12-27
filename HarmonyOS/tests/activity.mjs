import assert from 'node:assert/strict'
import { mock } from 'node:test'
import { ActivityKind, ProgressLane, combinedProgress, permittedActivity } from '../entry/src/main/ets/core/Activity.ets'
let count=0
function pass(label) {console.log('PASS',++count,label)}
for(const mode of [ActivityKind.Download,ActivityKind.Import,ActivityKind.Export]) {
  assert.equal(permittedActivity(mode,true,true,false),true)
  assert.equal(permittedActivity(mode,true,false,false),false)
  assert.equal(permittedActivity(mode,false,true,false),false)
  assert.equal(permittedActivity(mode,true,true,true),false)
}
assert.equal(permittedActivity(3,true,true,false),false)
pass('允许三类主动传输，禁止预取、无痕、未知类型和关闭展示时提交')
assert.equal(combinedProgress(1,4,15,30),37)
assert.equal(combinedProgress(3,4,30,30),100)
for(const row of [[-1,3,2,10],[0,1,2,0],[1,1,2,4],[0,4,NaN,10],[0,0,1,0]]) assert.equal(combinedProgress(...row),-1)
pass('多文件合并进度与不完整数据')
mock.timers.enable({apis:['setTimeout','Date'],now:50000})
const tick=async(ms=0)=>{mock.timers.tick(ms);await new Promise(resolve=>setImmediate(resolve))}
const trace=[]
const adapter=()=>({
  async open(p){trace.push('open'+p);return true},
  async change(p){trace.push('update'+p)},
  async close(p){trace.push('stop'+p)}
})
const q=new ProgressLane()
q.begin(adapter())
q.report(3)
await tick(1499)
await q.end(true)
await tick(100)
assert.deepEqual(trace,[])
pass('1.5 秒以内完成的任务没有闪现')
q.begin(adapter()); q.report(0); q.report(12)
await tick(1500)
for(let n=13;n<=81;n++)q.report(n)
q.report(20); q.report(78)
await tick(1999);assert.deepEqual(trace,['open12'])
await tick(1);q.report(100); await q.end(true)
assert.deepEqual(trace,['open12','update81','stop100'])
await tick(2000);await q.end(false)
assert.equal(trace.length,3)
pass('连续回调合并、进度不倒退、停止一次且无尾随更新')
trace.length=0
q.begin({...adapter(),async open(p){trace.push(p);return false}})
q.report(9);await tick(1600);q.report(19);await tick(2100);await q.end(false)
assert.deepEqual(trace,[9])
pass('系统拒绝后不反复申请')
trace.length=0
let resolveStart
q.begin({...adapter(),open(n){trace.push('pending'+n);return new Promise(r=>{resolveStart=r})}})
q.report(5);await tick(1500);q.end(false)
q.begin(adapter());q.report(2);await tick(1500)
resolveStart(true);await tick(0);await q.end(false)
assert.deepEqual(trace,['pending5','stop5','open2','stop2'])
pass('打开中取消、下一任务串行接续和非成功状态的真实进度')
trace.length=0
q.begin({...adapter(),async change(){throw new Error('rejected')}})
q.report(33);await tick(1500);q.report(42);await tick(2001);await q.end(false)
assert.deepEqual(trace,['open33','stop42'])
pass('更新异常也能在退出时停止')
mock.timers.reset()
console.log('TOTAL',count)
