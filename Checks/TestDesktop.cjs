'use strict';
// Disposable Windows account and library fixtures inside the test process.
const path=require('node:path');
const {spawn}=require('node:child_process');
const {createInterface}=require('node:readline');
const checks=path.join(__dirname,'bin','Release','net10.0-windows','win-x64','NativeChecks.exe');
module.exports=async function service(){
  const child=spawn(checks,['--mobile-browser'],{windowsHide:true,stdio:'pipe'});
  let waiting;
  const lines=createInterface({input:child.stdout});
  const stopped=new Promise(resolve=>child.on('exit',code=>{waiting?.reject(new Error('Checks closed '+code));resolve(code);}));
  child.on('error',e=>waiting?.reject(e));
  child.stderr.on('data',s=>process.stderr.write(s));
  lines.on('line',value=>{
    if(value.startsWith('READY '))waiting.resolve(JSON.parse(value.substring(6)));
    else if(value==='REVOKED')waiting.resolve(true);
    else if(!value.includes('PASS')&&!value.includes('pass')&&!value.includes(' OK '))console.log('[host]',value);
  });
  const query=cmd=>new Promise((resolve,reject)=>{
    const timer=setTimeout(()=>{reject(new Error('test server timeout'));child.kill();},30000);
    waiting={resolve:v=>{clearTimeout(timer);waiting=null;resolve(v);},reject:e=>{clearTimeout(timer);waiting=null;reject(e);}};
    if(cmd)child.stdin.write(cmd+'\n');
  });
  const start=await query();
  return {start,pair:()=>query('pair'),revoke:()=>query('revoke'),trust:()=>query('trust'),ordinary:()=>query('ordinary'),
    close:async()=>{if(!child.stdin.writableEnded)child.stdin.end('done\n');return stopped;}};
};
