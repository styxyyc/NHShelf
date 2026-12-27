// Node 只在测试中代替端侧系统加密接口，输出再交给独立的 combined 格式读写器对照。
import {registerHooks} from 'node:module'
import {randomBytes,createHash,createCipheriv,createDecipheriv} from 'node:crypto'
import {strict as a} from 'node:assert'
import {util} from './fs-adapter.mjs'
registerHooks({resolve(spec,ctx,next){
  if(spec==='@kit.CryptoArchitectureKit')return{url:import.meta.url,shortCircuit:true}
  return next(spec,ctx)
}})
util.Base64Helper=class{
 encodeToStringSync(b){return Buffer.from(b).toString('base64')}
 decodeSync(s){return new Uint8Array(Buffer.from(s,'base64'))}
}
util.TextDecoder={create:(kind,o)=>({decodeToString:b=>new TextDecoder(kind,o).decode(b)})}
export let openKeys=0
export const cryptoFramework={
 CryptoMode:{ENCRYPT_MODE:1,DECRYPT_MODE:2},
 createRandom(){return{generateRandomSync:n=>({data:new Uint8Array(randomBytes(n))})}},
 createMd(name){
  a.equal(name,'SHA256')
  const h=createHash('sha256')
  return{updateSync:b=>h.update(b.data),digestSync:()=>({data:new Uint8Array(h.digest())})}
 },
 createSymKeyGenerator(name){
  a.equal(name,'AES256')
  return{convertKeySync({data}){
   a.equal(data.length,32);openKeys++
   const key=new Uint8Array(data)
   return{data:key,clearMem(){key.fill(0);openKeys--}}
  }}
 },
 createCipher(alg){
  a.equal(alg,'AES256|GCM')
  let cipher,mode
  return{initSync(op,key,params){
    mode=op;a.equal(params.algName,'GcmParamsSpec');a.equal(params.iv.data.length,12)
    a.equal(params.aad.data.length,0);a.equal(params.authTag.data.length,16)
    cipher=(op===1?createCipheriv:createDecipheriv)('aes-256-gcm',key.data,params.iv.data)
    if(op===2)cipher.setAuthTag(params.authTag.data)
   },
   updateSync(blob){return{data:new Uint8Array(cipher.update(blob.data))}},
   doFinalSync(b){a.equal(b,null);const out=cipher.final()
    return mode===2?(out.length?{data:new Uint8Array(out)}:null):{data:new Uint8Array(Buffer.concat([out,cipher.getAuthTag()]))}
   }
  }
 }
}
