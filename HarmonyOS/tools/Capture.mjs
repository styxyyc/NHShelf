// 使用项目私有 SDK Previewer 的本机帧通道。调用前由 Environment.ps1 配置。
import {spawn} from 'node:child_process'
import {createServer} from 'node:net'
import {resolve,join,dirname} from 'node:path'
import {mkdirSync,copyFileSync,existsSync,writeFileSync,appendFileSync} from 'node:fs'
import {setTimeout as delay} from 'node:timers/promises'
const args=process.argv.slice(2)
const [root='test-output/preview-app',name='cover',w='936',h='1968',sd='360',url='pages/PreviewHome',mode='light',device='phone']=args
const base=resolve(root,'entry/.preview/default/intermediates')
const sdk=resolve(process.env.DEVECO_SDK_HOME,'default/openharmony/previewer/common/bin')
const out=resolve('test-output/previews')
const compiled=resolve(base,'loader_out/default/ets'), res=resolve(base,'res/default')
const abc=resolve(base,'assets/default/ets')
mkdirSync(abc,{recursive:true})
for (const f of ['modules.abc','sourceMaps.map']) {
  if (existsSync(join(compiled,f)))copyFileSync(join(compiled,f),join(abc,f))
}
if(!existsSync(join(abc,'modules.abc')))throw new Error('Please run PreviewBuild first.')
mkdirSync(out,{recursive:true})
const log=join(out,name+'.log'),dest=join(out,name+'.jpg')
const pipe='Shelf'+process.pid
const pipes=[]
let commandPipe
const events=join(out,name+'.events')
writeFileSync(events,'')
const servers=[]
const port=await new Promise(resolvePort=>{
  const server=createServer()
  server.listen(0,'127.0.0.1',()=>{const p=server.address().port; server.close(()=>resolvePort(p))})
})
for(const type of ['_commandPipe','_imagePipe','Trace']){
  const srv=createServer(s=>{
    pipes.push(s)
    if(type==='_commandPipe')commandPipe=s
    s.on('error',()=>{})
    s.on('data',b=>{
      if(type==='_commandPipe')appendFileSync(join(out,name+'.events'),b)
    })
  })
  await new Promise(r=>srv.listen('\\\\.\\pipe\\'+pipe+type,r))
  servers.push(srv)
}
const params=['-j',abc.replaceAll('\\','/'),'-n','NHShelf','-or',w,h,'-cr',w,h,'-device',device,'-shape','rect',
  '-url',url,'-refresh','full','-pm','Stage','-av','ACE_2_0','-arp',res.replaceAll('\\','/'),'-pages','main_pages',
  '-lws',String(port),'-sd',sd,'-cm',mode,'-sm','dynamic','-l','zh_CN','-o',Number(w)<Number(h)?'portrait':'landscape',
  '-s',pipe,'-ts',pipe+'Trace','-projectID','75001','-card','false','-cpm','false']
const loader=resolve(base,'loader/default/loader.json')
if (existsSync(loader)) params.push('-ljPath',loader.replaceAll('\\','/'))
writeFileSync(log,params.join(' ')+'\n')
const child=spawn(join(sdk,'Previewer.exe'),params,{cwd:sdk,windowsHide:true,stdio:['ignore','pipe','pipe']})
let done=false,closed=false,frames=0,at=Date.now(),ws
const accum=b=>appendFileSync(log,b)
child.stdout.on('data',accum)
child.stderr.on('data',accum)
child.on('exit',(code)=>{done=true;console.log(name,'Previewer exit',code)})
const open=()=>{
  if(done||closed)return
  ws=new WebSocket('ws://127.0.0.1:'+port+'/','ws')
  ws.binaryType='arraybuffer'
  ws.onopen=()=>console.log('Local frame channel ready')
  ws.onerror=()=>{}
  ws.onclose=()=>{if(!done&&!closed)setTimeout(open,160)}
  ws.onmessage=e=>{
    const data=Buffer.from(e.data)
    const idx=data.indexOf(Buffer.from([0xff,0xd8,0xff]))
    if(idx<0){if(!frames)console.log('frame',data.length,data.subarray(0,24).toString('hex'));return}
    const end=data.lastIndexOf(Buffer.from([0xff,0xd9]))
    if(end<=idx)return
    frames++
    writeFileSync(dest,data.subarray(idx,end+2))
    if(frames===1)at=Date.now()
  }
}
await delay(300)
open()
while(!done&&Date.now()-at<(frames?2100:8500))await delay(80)
if(args[8]&&frames&&commandPipe){
  const action=(command,args={})=>commandPipe.write(JSON.stringify({version:'1.0.1',type:'action',command,args})+'\0')
  copyFileSync(dest,join(out,name+'-0.jpg'))
  let i=0
  for(const step of args[8].split('/')){
    const [x,y,d=65,x1=x,y1=y]=step.split(',').map(Number)
    const steps=x1===x&&y1===y?0:10
    action('MousePress',{x,y})
    if(steps){
      for(let j=1;j<=steps;j++){
        await delay(Math.round(d/steps))
        action('MouseMove',{x:Math.round(x+(x1-x)*j/steps),y:Math.round(y+(y1-y)*j/steps)})
      }
    }else await delay(d)
    action('MouseRelease',{x:x1,y:y1})
    await delay(name.startsWith('Vision') ? 1130 : 580)
    action('inspector')
    await delay(name.startsWith('Vision') ? 420 : 210)
    copyFileSync(dest,join(out,name+'-'+(++i)+'.jpg'))
  }
}
closed=true
if(ws)ws.close()
if(!done)child.kill()
for(const p of pipes)p.destroy()
for(const srv of servers)srv.close()
console.log(name,'Frames',frames)
if(!frames)process.exitCode=1
