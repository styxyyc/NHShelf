// 沙箱式内存文件系统。所有源文件只读，主机的真实文件系统不接受任何写入。
import {randomUUID} from 'node:crypto'
import {registerHooks} from 'node:module'
import {posix} from 'node:path'
const root=import.meta.url
registerHooks({
  resolve(name,context,next){
    if(['@kit.CoreFileKit','@kit.ArkTS','@kit.ImageKit'].includes(name))return{url:root,shortCircuit:true}
    if(name==='libnhcbz_ohos.so')return{url:new URL('./snapshot-adapter.mjs',root).href,shortCircuit:true}
    return next(name,context)
  }
})
export const nodes=new Map(), handles=new Map(), log=[], progress=[]
export let cancel=false
export function cancelTasks(v){cancel=v}
let inode=100,handle=1
const canonical=name=>name.startsWith('file:')?decodeURIComponent(new URL(name).pathname):name
export function seed(path,content=null,extra={}){
 path=canonical(path)
 const node={bytes:content===null?null:Buffer.from(content),mtime:100,ino:inode++,location:1,...extra}
 nodes.set(path,node)
 return node
}
function guard(path){
 path=canonical(path)
 if(!path.startsWith('/data/')||path.includes('..'))throw new Error('外部写入 '+path)
 log.push(path)
 return path
}
function get(name){
 const node=nodes.get(canonical(name))
 if(!node)throw new Error('Missing '+name)
 return node
}
export const util={generateRandomUUID:randomUUID,TextEncoder:class{
 encodeInto(s){return new TextEncoder().encode(s)}
}}
export const statfs={getFreeSizeSync:()=>16e9}
export const fileUri={FileUri:class{constructor(uri){this.name=posix.basename(uri)}},getUriFromPath:p=>'file://'+p}
export const fileShare={},cloudSync={}
export const taskpool={Task:class{static isCanceled(){return cancel}static sendData(...values){progress.push(values)}}}
export const image={createImageSource(data){
 const b=Buffer.from(data)
 if (b.subarray(1,4).toString()!=='PNG') throw new Error('test adapter only reads PNG IHDR')
 return {getImageInfoSync(){return{size:{width:b.readUInt32BE(16),height:b.readUInt32BE(20)}}},createPixelMapSync(){return{release(){}}},release(){}}
},createImagePacker(){return {async packToData(){return new Uint8Array([1,2]).buffer},release(){}}}}
export const fileIo={
 OpenMode:{READ_ONLY:0,WRITE_ONLY:1,CREATE:2,APPEND:4,DIR:8,TRUNC:16,NOFOLLOW:32},
 WhenceType:{SEEK_SET:0},
 listFileSync(path){get(path);return Array.from(nodes.keys()).filter(s=>s!==path&&posix.dirname(s)===path).map(s=>posix.basename(s))},
 accessSync(p){return nodes.has(canonical(p))},
 mkdirSync(p){let t=guard(p);while(t.startsWith('/data/')&&!nodes.has(t)){seed(t);t=posix.dirname(t)}},
 mkdtempSync(p){const path=guard(p)+randomUUID();seed(path);return path},
 openSync(p,mode){
  const path=canonical(p)
  if(mode&1)guard(path)
  if(mode&2&&!nodes.has(path))seed(path,[])
  const node=get(path)
  if(mode&16)node.bytes=Buffer.alloc(0)
  const fd=handle++
  handles.set(fd,{node,path,cursor:mode&4?node.bytes.length:0})
  return{fd,path}
 },
 closeSync(handle){if(!handles.delete(handle.fd??handle))throw Error('Double close')},
 lstatSync(p){return fileIo.statSync(p)},
 statSync(p){const n=typeof p==='number'?handles.get(p).node:get(p)
  return{size:n.bytes?.length??0,ino:n.ino,mtime:n.mtime,location:n.location,isSymbolicLink:()=>!!n.link,isFile:()=>n.bytes!==null,isDirectory:()=>n.bytes===null}},
 readTextSync(p){return get(p).bytes.toString('utf8')},
 readSync(fd,buf){
  const h=handles.get(fd),n=h.node
  if(n.location===2)throw Error('Unexpected cloud read')
  const size=Math.min(n.bytes.length-h.cursor,buf.byteLength)
  new Uint8Array(buf).set(n.bytes.subarray(h.cursor,h.cursor+size));h.cursor+=size;return size
 },
 writeSync(fd,buf){
  const h=handles.get(fd);guard(h.path)
  const n=h.node
  n.bytes=Buffer.concat([n.bytes.subarray(0,h.cursor),Buffer.from(buf),n.bytes.subarray(h.cursor+buf.byteLength)])
  h.cursor+=buf.byteLength;return buf.byteLength
 },
 fsyncSync(){},lseek(fd,off){return handles.get(fd).cursor=off},
 truncateSync(fd,sz){const h=handles.get(fd);guard(h.path);h.node.bytes=h.node.bytes.subarray(0,sz)},
 renameSync(from,to){
  guard(from);guard(to);get(from)
  for(const [k,n] of [...nodes])if(k===from||k.startsWith(from+'/')){nodes.delete(k);nodes.set(to+k.slice(from.length),n)}
 },
 rmdirSync(dir){guard(dir);for(const k of [...nodes.keys()])if(k===dir||k.startsWith(dir+'/'))nodes.delete(k)},
 unlinkSync(file){nodes.delete(guard(file))}
}
