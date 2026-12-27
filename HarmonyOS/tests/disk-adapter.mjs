// Only for isolated child processes. Map the production sandbox to a test-owned directory.
// File reads, writes, renames, append and flush use real host files. The picker and PNG
// metadata boundary stay simulated. No personal data, device, or external network.
import fs from 'node:fs'
import {join, resolve, dirname, basename, sep} from 'node:path'
import {fileIo, taskpool} from './fs-adapter.mjs'
import {picker} from './boot-adapter.mjs'

export function mountDisk(folder) {
  const root=fs.realpathSync(folder)
  if (dirname(root)!==fs.realpathSync('test-output') || !/^reopen-[a-zA-Z0-9]+$/.test(basename(root))) {
    throw Error('Expected a new test directory')
  }
  function local(name) {
    if (name.startsWith('file:')) name=decodeURIComponent(new URL(name).pathname)
    if (!name.startsWith('/data/') || name.includes('..') || /[\\:]/.test(name)) throw Error('Out of sandbox')
    const path=resolve(root,'.'+name)
    if(!path.startsWith(root+sep))throw Error('Bad path')
    return path
  }
  const cursors=new Map()
  Object.assign(fileIo,{
    accessSync:name=>fs.existsSync(local(name)),
    mkdirSync:name=>fs.mkdirSync(local(name),{recursive:true}),
    mkdtempSync:name=>name+fs.mkdtempSync(local(name)).slice(local(name).length),
    statSync:key=>typeof key==='number'?fs.fstatSync(key):fs.statSync(local(key)),
    readTextSync:name=>fs.readFileSync(local(name),'utf8'),
    listFileSync:name=>fs.readdirSync(local(name)),
    openSync(name,mode) {
      const flags=fs.constants
      const fd=fs.openSync(local(name),(mode&1?flags.O_WRONLY:flags.O_RDONLY) |
        (mode&2?flags.O_CREAT:0) | (mode&4?flags.O_APPEND:0) | (mode&16?flags.O_TRUNC:0))
      cursors.set(fd,0)
      return {fd,path:name}
    },
    closeSync(h){const fd=h.fd??h;fs.closeSync(fd);cursors.delete(fd)},
    lseek(fd,offset){cursors.set(fd,offset);return offset},
    readSync(fd,buf){
      const at=cursors.get(fd)
      const n=fs.readSync(fd,new Uint8Array(buf),0,buf.byteLength,at)
      cursors.set(fd,at+n)
      return n
    },
    writeSync:(fd,data)=>fs.writeSync(fd,Buffer.from(data)),
    write:async(fd,data)=>fileIo.writeSync(fd,data),
    fsyncSync:fd=>fs.fsyncSync(fd),
    fsync:async fd=>fs.fsyncSync(fd),
    renameSync:(from,to)=>fs.renameSync(local(from),local(to)),
    unlinkSync:name=>fs.unlinkSync(local(name)),
    rmdirSync(name){
      if (!/^\/data\/files\/library\/guest\/books\/\.import-[a-zA-Z0-9]+$/.test(name)) throw Error('Unexpected cleanup')
      fs.rmSync(local(name),{recursive:true})
    }
  })
  let running
  class Task {
    constructor(fn,...args){this.fn=fn;this.args=args}
    onReceiveData(cb){this.report=cb}
    static sendData(...values){running?.report?.(...values)}
    static isCanceled(){return !!running?.aborted}
  }
  Object.assign(taskpool,{
    Task,
    cancel(task){task.aborted=true},
    async execute(task,...args){
      if (typeof task==='function') return task(...args)
      if (running) throw Error('Tests run sequentially')
      running=task
      try{return await task.fn(...task.args)}finally{running=undefined}
    }
  })
  let selected=[]
  picker.DocumentViewPicker=class{ async select(){return selected} }
  return {local,openCount:()=>cursors.size,pick:async(vm,names)=>{selected=names;await vm.pick()}}
}
