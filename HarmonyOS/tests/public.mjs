// 可选。仅匿名 GET 检查接口结构。不取图片、下载文件或读取登录信息，不输出标题、用户或作品编号。
import {Catalog,Feed} from '../entry/src/main/ets/net/Catalog.ets'
import {Throttle} from '../entry/src/main/ets/net/Throttle.ets'
import {ROOT,AGENT,ResponseMeta,acceptResponse} from '../entry/src/main/ets/net/Policy.ets'
if (!process.argv.includes('--public-metadata')) throw new Error('请明确选择匿名元数据检查')
class Public {
  count=0
  abort(){}
  async text(req) {
    req.check()
    if (req.authorized || req.method!=='GET' || !req.url.startsWith(ROOT) ||
       !/^(?:galleries|galleries\/(?:popular|tagged|\d+)|tags\/category|search)$/.test(req.route) ||
       ++this.count > 10) throw new Error('仅允许有限的公开查询')
    const r = await fetch(req.url,{method:'GET',redirect:'error',credentials:'omit', headers:{accept:'application/json','user-agent':AGENT},signal:AbortSignal.timeout(14000)})
    const m=Object.assign(new ResponseMeta(),{status:r.status,mime:r.headers.get('content-type')||'',retry:r.headers.get('retry-after')||'',size:Number(r.headers.get('content-length')||'0')})
    acceptResponse(req,m)
    if(!m.mime.includes('application/json')) throw new Error('mime')
    const chunks=[];let bytes=0
    for await (const piece of r.body) {
      bytes+=piece.length
      if(bytes>req.limit) throw new Error('limit')
      chunks.push(piece)
    }
    return Buffer.concat(chunks).toString('utf8')
  }
}
let operation='latest'
const wire=new Public()
const client=new Catalog(wire,new Throttle())
try{
  const latest=await client.list(new Feed())
  console.log('latest',latest.books.length)
  operation='popular'
  console.log('popular',(await client.list(new Feed('popular'))).books.length)
  operation='directory'
  console.log('categories',(await client.directory('category',1)).items.length)
  operation='search'
  console.log('search rows',(await client.list(new Feed('search','landscape'))).books.length)
  if(latest.books.length){
    operation='detail'
    const result=await client.detail(latest.books[0].id)
    console.log('detail page sequence valid',result.pages.length>0, 'related parsed',Array.isArray(result.related))
  }
  for (let i=0;i<4;i++){
    operation='chart-'+i
    let result=await client.list(new Feed('chart','',i===1?29963:0,i))
    console.log(operation,'rows',result.books.length,'ordered',result.books.every((b,k)=>b.rank>0&&(k===0||b.rank>result.books[k-1].rank)))
  }
  console.log('PASS',wire.count,'anonymous requests')
}catch(e){
  console.error('STOP',operation,'status',e.status??e.cause?.code??e.name)
  process.exitCode=1
}
