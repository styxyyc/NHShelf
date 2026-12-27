// Integration adapter for the optional Windows host check. Only the OS file,
// Core Vision and PixelMap boundary is replaced. Both native bindings are real.
import { registerHooks, stripTypeScriptTypes, createRequire } from 'node:module'
import { readFileSync, existsSync, createReadStream, mkdtempSync, unlinkSync } from 'node:fs'
import { open, unlink, rename, stat, statfs as getstatfs, readFile } from 'node:fs/promises'
import { createHash } from 'node:crypto'
import { resolve, join, dirname } from 'node:path'
import assert from 'node:assert/strict'

const root=import.meta.url
const require=createRequire(root)
const attachments=['libnhocr.so','libnhshelf.so']
const kits=['@kit.CoreFileKit','@kit.ArkTS','@kit.ImageKit','@kit.CoreVisionKit']
registerHooks({
  resolve(spec,ctx,next) {
    if (kits.includes(spec)) return {url:root,shortCircuit:true}
    if (attachments.includes(spec)) return {url:'qa-native:'+spec,shortCircuit:true}
    if (ctx.parentURL?.endsWith('.ets') && spec.startsWith('.') && existsSync(new URL(spec+'.ets',ctx.parentURL))) {
      return {url:new URL(spec+'.ets',ctx.parentURL).href,shortCircuit:true}
    }
    return next(spec,ctx)
  },
  load(url,ctx,next) {
    if (url.startsWith('qa-native:')) {
      const name=url.slice('qa-native:'.length)
      if (!attachments.includes(name)) throw new Error(name)
      return {format:'module',shortCircuit:true,source:"import {native} from "+JSON.stringify(root)+"; export default native('"+name+"')"}
    }
    if (url.endsWith('.ets')) {
      const raw=readFileSync(new URL(url),'utf8').replace(/^\s*import type [^\n]+/gm,'').replace(/^@ObservedV2\s*$/gm,'').replace(/@Trace /g,'')
      const source=stripTypeScriptTypes(raw,{mode:'transform',sourceUrl:url})
      return {format:'module',shortCircuit:true,source}
    }
    return next(url,ctx)
  }
})
export const counters={resources:0,checks:0,core:0,closed:0,maps:0,opens:0,raw:0,modules:[]}
export function native(name) {
  assert(attachments.includes(name))
  counters.modules.push(name)
  return require('../test-output/'+name.slice(3,-3)+'.node')
}
export const input=resolve(process.argv[2])
export const sandbox=mkdtempSync(join(resolve('test-output'),'local-reader-'))
const sample=n=>resolve('test-output/plate'+n+'.rgba')
const samples=[1,2,3,4].map(sample)
const files=new Map()
export const util={TextDecoder:{create:enc=>({decodeToString:raw=>new TextDecoder(enc).decode(raw)})}}
function own(path) {
  const p=resolve(path)
  assert.equal(dirname(p),sandbox)
  return p
}
export const fileUri={}
export const statfs={async getFreeSize(p){assert.equal(p,sandbox);const st=await getstatfs(p);return st.bavail*st.bsize}}
export const fileIo={
  OpenMode:{READ_ONLY:0,WRITE_ONLY:1,CREATE:2,TRUNC:4},
  async open(path,mode){
    const p=resolve(path)
    if (mode!==0 || (p!==input && !samples.includes(p))) own(p)
    const handle=await open(p,mode===0?'r':'w')
    files.set(handle.fd,handle)
    counters.opens++
    return {fd:handle.fd}
  },
  accessSync:path=>existsSync(own(path)),
  async stat(path){return typeof path==='number'?files.get(path).stat():stat(own(path))},
  async read(fd,buf){return (await files.get(fd).read(new Uint8Array(buf))).bytesRead},
  async write(fd,buf){return (await files.get(fd).write(new Uint8Array(buf))).bytesWritten},
  async fsync(fd){await files.get(fd).sync()},
  async close({fd}){await files.get(fd).close();files.delete(fd);counters.opens--},
  unlinkSync:p=>unlinkSync(own(p)),unlink:p=>unlink(own(p)),rename:(a,b)=>rename(own(a),own(b))
}
export const hash={async hash(p,kind){
  counters.checks++
  const h=createHash(kind)
  for await (const chunk of createReadStream(own(p))) h.update(chunk)
  return h.digest('hex').toUpperCase()
}}
export const resourceManager={async getRawFileContent(p){
  assert(/^(ocr\/(det|rec|ko)\.(param|bin)|(ST|TS)(Characters|Phrases)\.txt)$/.test(p))
  counters.resources++
  if (p.startsWith('ocr/')) counters.raw++
  const data=await readFile('entry/src/main/resources/rawfile/'+p)
  // Test both the whole ArrayBuffer and a view of one returned by a decoder.
  if (p.endsWith('.param')) return Buffer.concat([Buffer.from('abc'),data]).subarray(3)
  return data
}}
export const image={
  CropAndScaleStrategy:{CROP_FIRST:0},PixelMapFormat:{RGBA_8888:3},DecodingDynamicRange:{SDR:1},
  createImageSource(fd){
    const buf=readFileSync(fd)
    const size={width:buf.readUInt16BE(0),height:buf.readUInt16BE(2)}
    return {
      getImageInfo:async()=>({size}),release:async()=>{},
      async createPixelMap(opts){
        assert.deepEqual(opts.desiredSize,size)
        assert.deepEqual(opts.desiredRegion,{x:0,y:0,size})
        counters.maps++
        return {
          getImageInfo:async()=>({size,pixelFormat:3}),
          async readPixelsToBuffer(a){new Uint8Array(a).set(buf.subarray(4))},
          async release(){counters.maps--}
        }
      }
    }
  }
}
let capability='missing'
export function system(value){ capability=value }
globalThis.canIUse=name=>name==='SystemCapability.AI.OCR.TextRecognition' && capability!=='missing'
export const textRecognition={
  async init(){counters.core++;return capability!=='unavailable'},
  async release(){counters.closed++},
  async recognizeText(){
    if(capability==='failure')throw new Error('simulated service interruption')
    if(capability==='empty')return {blocks:[]}
    return {blocks:[{lines:[{value:'system boundary',cornerPoints:[{x:22,y:44},{x:274,y:96}]}]}]}
  }
}
export function mockDevice(){
  const pages=samples.map(src=>({src}))
  const session={book:{id:'offline-test',tags:[],count:4}}
  const vm={reader:session,pages,onScreen:true,context:{filesDir:sandbox,resourceManager},
    media:{async get(book,page){assert.equal(book,session.book);assert(pages.includes(page));return page.src}}}
  return {session,vm}
}
