// 由 HarmonyOS Command Line Tools 的 Node 24 执行。不读外部图片，不依赖 npm。
// R3 的 1024 单位母版重新描成独立路径，系统负责裁切、桌面动效与合成。
import { deflateSync, crc32 } from 'node:zlib'
import { mkdirSync, writeFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { navArtwork, spineGeometry } from './shelf-mark.mjs'
const app = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const N = 1024
const media = resolve(app, 'AppScope/resources')
const audit = resolve(app, 'test-output/icons')
mkdirSync(audit, {recursive: true})
function u32(x) {
  const b=Buffer.alloc(4)
  b.writeUInt32BE(x)
  return b
}
function chunk(kind, bytes) {
  const block=Buffer.concat([Buffer.from(kind),bytes])
  return Buffer.concat([u32(bytes.length),block,u32(crc32(block))])
}
function png(where, pixels, w=N, h=N) {
  const scan=Buffer.alloc((w*4+1)*h)
  for (let y=0;y<h;y++) {
    const off=y*(w*4+1)
    scan[off]=1
    for(let x=0;x<w*4;x++){
      const i=y*w*4+x
      scan[off+1+x]=pixels[i]-(x<4?0:pixels[i-4])
    }
  }
  writeFileSync(where,Buffer.concat([Buffer.from('89504e470d0a1a0a','hex'),
    chunk('IHDR',Buffer.concat([u32(w),u32(h),Buffer.from([8,6,0,0,0])])),
    chunk('sRGB',Buffer.from([0])),chunk('IDAT',deflateSync(scan,{level:9})),chunk('IEND',Buffer.alloc(0))]))
}
function rgb(hex){return [hex>>16,hex>>8&255,hex&255]}
function coords(x,y,r=0,s=1) {
  const co=Math.cos(r), si=Math.sin(r)
  return (u,v)=>[x+co*s*u-si*v,y+si*s*u+co*v]
}
const eye=coords(0,0)
function rect(x,y,w,h,r) {
  const right=x+w, base=y+h, k=r*.55228475
  return [[x+r,y],[right-r,y],[right-r+k,y,right,y+r-k,right,y+r],
    [right,base-r],[right,base-r+k,right-r+k,base,right-r,base],
    [x+r,base],[x+r-k,base,x,base-r+k,x,base-r],[x,y+r],[x,y+r-k,x+r-k,y,x+r,y]]
}
// 二次、三次曲线和直线端点转为 4x 亚像素扫描线，奇偶填充保留镂空。
function mask(paths, transform) {
  const k=8, lines=Array.from({length:k*N},()=>[]), a=new Float32Array(N*N)
  function edge(p,q){
    if (p[1]>q[1]) [p,q]=[q,p]
    for(let y=Math.max(0,Math.ceil(k*p[1]-.5));y<Math.min(N*k,k*q[1]-.5);y++){
      lines[y].push(p[0]+((y+.5)/k-p[1])*(q[0]-p[0])/(q[1]-p[1]))
    }
  }
  for(const path of paths){
    const start=transform(...path[0])
    let last=start
    for(const step of path.slice(1)){
      const points=[last]
      for(let j=0;j<step.length;j+=2)points.push(transform(step[j],step[j+1]))
      const total=step.length===2?1:48
      for(let j=1;j<=total;j++){
        const t=j/total, v=1-t
        const pt=points.length===2 ? points[1]:[0,1].map(i=>points.length===3?
          v*v*points[0][i]+2*v*t*points[1][i]+t*t*points[2][i]:
          v**3*points[0][i]+3*v*v*t*points[1][i]+3*v*t*t*points[2][i]+t**3*points[3][i])
        edge(last,pt)
        last=pt
      }
    }
    edge(last,start)
  }
  for(let y=0;y<lines.length;y++){
    const line=lines[y].sort((a,b)=>a-b)
    if (line.length%2)throw Error('路径没有闭合')
    for(let j=0;j<line.length;j+=2){
      const l=line[j],r=line[j+1]
      for(let x=Math.floor(l);x<r;x++)
        a[Math.floor(y/k)*N+x]+=(Math.min(x+1,r)-Math.max(x,l))/k
    }
  }
  return a
}
function blur(src, radius) {
  let read=src
  for(let pass=0;pass<6;pass++){
    const dest=new Float32Array(src.length)
    const step=pass%2 ? N:1
    for(let row=0;row<N;row++){
      const off=pass%2 ? row:row*N
      let sum=0
      for(let j=-radius;j<N;j++){
        if(j+radius<N)sum+=read[off+(j+radius)*step]
        if(j>radius)sum-=read[off+(j-radius-1)*step]
        if(j>=0)dest[off+j*step]=sum/(2*radius+1)
      }
    }
    read=dest
  }
  return read
}
function over(buf,i,a,r,g,b) {
  const hold=buf[i+3]*(1-a)/255, out=a+hold
  if(out<=.001)return
  buf[i]=(r*a+buf[i]*hold)/out
  buf[i+1]=(g*a+buf[i+1]*hold)/out
  buf[i+2]=(b*a+buf[i+2]*hold)/out
  buf[i+3]=255*out
}
function topLight(colors) {return (colors[0]&255)>200}
function layer(buf,paths,colors,axis,trans=eye,shadow=0,radius=16,drop=17) {
  const a=mask(paths,trans)
  const [x0,y0]=trans(axis[0],axis[1]),[x1,y1]=trans(axis[2],axis[3])
  const dx=x1-x0,dy=y1-y0,den=dx*dx+dy*dy
  const inks=colors.map(rgb)
  if(shadow){
    const b=blur(a,radius)
    for(let j=N*drop+3;j<b.length;j++){
      const opacity=shadow*b[j-N*drop-3]
      if(opacity>.001)over(buf,j*4,opacity,18,3,14)
    }
  }
  for(let j=0;j<a.length;j++){
    if(a[j]<=0)continue
    const t=Math.min(1,Math.max(0,((j%N-x0)*dx+(Math.floor(j/N)-y0)*dy)/den))*(inks.length-1)
    const i=Math.min(inks.length-2,Math.floor(t)), p=inks[i],q=inks[i+1], f=t-i
    // 沿真实轮廓留一线柔和高光。暗色图层仍让系统背景从镂空区域透出。
    const rim=shadow>0 ? Math.max(0,1-(a[j-2*N-1]??1))*(topLight(colors)?0.44:0.25) : 0
    const highlight=rim*255
    over(buf,j*4,Math.min(1,a[j]),
      (p[0]+(q[0]-p[0])*f)*(1-rim)+highlight,
      (p[1]+(q[1]-p[1])*f)*(1-rim)+highlight,
      (p[2]+(q[2]-p[2])*f)*(1-rim)+highlight)
  }
}
function draw(name, appearance) {
  const dark=appearance==='dark', tint=appearance==='mono'
  const buf=new Uint8ClampedArray(N*N*4)
  const paper=tint?[0xffffff,0xececec,0xcfcfcf]:dark?[0xff8975,0xff655e,0xf12850]:[0xffffff,0xfff6f4,0xffe6e2]
  const [top,mid,low]=paper
  const edge=tint?0x999999:dark?0xb21040:0xffc8c2
  const accent=tint?[0x656565,0x9d9d9d,0xcacaca]:dark?[0x321927,0xa92249,0xe94750]:[0xe92853,0xff7770,0xffbfba]
  const lift=dark?.42:.16
  const paint=(p,c,a,t=eye,s=0,b=16,d=17)=>layer(buf,p,c,a,t,s,b,d)
  const labels=(x,y,w)=>[65,112].map(n=>rect(x-w*.28,y-n-26,w*.56,26,12))
  switch(name) {
    case 'classic':
      for (const {x,y,h,r,paths} of spineGeometry(rect)) {
        paint(paths,paper,[0,-h,0,10],coords(x,y,r),lift,15,18)
      }
      break
    case 'spine':
      paint([[[254,285],[254,268,275,260,286,278],[370,406],[376,415,376,426],
        [376,789],[376,823,342,823],[288,823],[254,823,254,789]],...labels(315,823,122)],
        paper,[315,263,315,823],eye,lift)
      paint([[[274,233],[263,217,276,201,293,201],[375,201],[396,201,406,217],[750,747],
        [724,823],[681,823],[659,823,648,804]]],paper,[315,201,700,826],eye,lift)
      paint([rect(648,201,122,622,34)],paper,[700,201,700,823],eye,lift)
      break
    case 'turn':
      for(const s of [-1,1]){
        const tr=coords(512,0,0,s)
        paint([[[0,345],[130,270,300,291],[352,297,352,347],[352,686],[352,752,287,746],
          [125,734,42,796,0,796]]],[edge,low],[0,790,350,530],tr,.19)
      }
      for(const s of [-1,1]){
        paint([[[0,342],[90,259,239,242],[310,234,310,304],[310,631],[310,690,254,692],
          [119,695,45,762,0,762]]],[edge,mid,top],[0,480,272,490],coords(512,0,0,s),.20,12,13)
      }
      paint([[[512,347],[527,266,651,199],[726,159,726,244],[726,534],[726,580,681,604],
        [596,647,549,690,512,762]]],[edge,top,mid],[510,348,722,384],eye,.21,16,11)
      break
    case 'stack':
      for(const [x,y] of [[231,523],[183,261]]){
        const tr=coords(x,y)
        paint([[[565,41],[536,120,565,200],[116,200],[20,200,20,41,116,41]]],accent,[320,60,320,166],tr,.19)
        paint([[[573,0],[620,0,620,72,573,72],[124,72],[58,72,58,168,124,168],[573,168],
          [620,168,620,240,573,240],[120,240],[-40,240,-40,0,120,0]]],paper,[177,0,181,240],tr,.18,14,17)
      }
      break
    case 'bound': {
      const tr=coords(512,512,-.138)
      paint([rect(-235,-281,470,601,70)],[mid,edge],[0,123,0,315],tr,.24,20,23)
      paint([rect(-210,168,428,116,49)],accent,[0,224,0,280],tr)
      paint([[[-235,253],[-235,-226],[-235,-316,-144,-316],[174,-316],[235,-316,235,-255],
        [235,157],[235,219,174,219],[-152,219],[-235,219,-235,299]]],paper,[-86,-303,97,244],tr)
      paint([[[-235,-226],[-235,-312,-153,-316],[-153,219],[-235,219,-235,299]]],
        [low,top,mid,edge],[-235,0,-153,0],tr)
      paint([[[25,-316],[140,-316],[140,-86],[140,-68,125,-79],[82,-114],[40,-79],[25,-68,25,-86]]],
        accent.slice(0,2),[50,-316,96,-71],tr,.15,6,8)
    }
  }
  return buf
}
const navMedia=resolve(app,'entry/src/main/resources/base/media')
mkdirSync(navMedia,{recursive:true})
writeFileSync(resolve(navMedia,'nav_shelf.svg'),navArtwork(rect))
const names=['classic','spine','turn','stack','bound']
const pitch=320, side=256, pad=(pitch-side)/2
const preview=new Uint8ClampedArray(5*pitch*pitch*3*4)
const proof=new Uint8ClampedArray(5*pitch*pitch*2*4)
function sample(bg,fg,x,y,c) {
  const idx=(y*N+x)*4
  const alpha=fg[idx+3]/255
  return bg[idx+c]*(1-alpha)+fg[idx+c]*alpha
}
for(const [row,mode] of ['base','dark','mono'].entries()) {
  const folder=mode==='mono'?audit:resolve(media,mode,'media')
  mkdirSync(folder,{recursive:true})
  const bg=new Uint8ClampedArray(N*N*4)
  layer(bg,[rect(0,0,N,N,0)],mode==='dark'?[0x382532,0x100d15]:mode==='mono'?[0x383838,0x080808]:[0xff7569,0xf2525e,0xe12250],[512,0,512,N])
  png(resolve(folder,'coral_base.png'),bg)
  for(const [col,name] of names.entries()) {
    const fg=draw(name,mode)
    png(resolve(folder,'mark_'+name+'.png'),fg)
    // 启动窗口需要一张小尺寸平面图。与桌面图标共用 R3 的母版、渐变和阴影。
    if(col===0 && mode!=='mono'){
      const logo=new Uint8ClampedArray(side*side*4)
      for(let y=0;y<side;y++)for(let x=0;x<side;x++){
        const sum=[0,0,0]
        let count=0
        for(let i=0;i<4;i++)for(let j=0;j<4;j++){
          const X=x*4+i,Y=y*4+j
          if(((X-511.5)/512)**4+((Y-511.5)/512)**4>1)continue
          for(let c=0;c<3;c++)sum[c]+=sample(bg,fg,X,Y,c)
          count++
        }
        if(count)logo.set([...sum.map(v=>v/count),count*255/16],(y*side+x)*4)
      }
      png(resolve(folder,'launch_logo.png'),logo,side,side)
    }
    if(mode==='base'){
      if (col===0) {
        // 实况窗单色小图直接从矢量绘制的 alpha 覆盖率生成。图中不使用封面。
        const raw=resolve(app,'entry/src/main/resources/rawfile')
        mkdirSync(raw,{recursive:true})
        const mark=new Uint8ClampedArray(64*64*4)
        for(let y=0;y<64;y++) for(let x=0;x<64;x++) {
          let weight=0
          for(let a=0;a<16;a++) for(let b=0;b<16;b++) {
            const alpha=fg[4*((16*y+a)*N+16*x+b)+3]
            if(alpha>100) weight+=alpha
          }
          mark.set([255,255,255,weight/256],(y*64+x)*4)
        }
        png(resolve(raw,'progress.png'),mark,64,64)
      }
      const id=col===0?'app_icon':'icon_'+name
      writeFileSync(resolve(folder,id+'.json'),JSON.stringify({'layered-image':{background:'$media:coral_base',foreground:'$media:mark_'+name}},null,2)+'\n')
    }
    // 对合成图与遮罩边缘使用 4×4 面积采样。前后景以完整正方形打包。
    const base=mode==='dark'?[23,22,26]:[246,245,244]
    for(let y=0;y<pitch;y++)for(let x=0;x<pitch;x++) {
      const d=((row*pitch+y)*5*pitch+col*pitch+x)*4
      const acc=[0,0,0], round=[0,0,0]
      for(let v=0;v<4;v++) for(let u=0;u<4;u++) {
        const X=4*(x-pad)+u,Y=4*(y-pad)+v
        const dx=(X-511.5)/512,dy=(Y-511.5)/512
        const circle=dx*dx+dy*dy<=1
        const squircle=(dx**4+dy**4)<=1
        for(let c=0;c<3;c++) {
          const shade=squircle?sample(bg,fg,X,Y,c):base[c]
          acc[c]+=circle?shade:base[c]
          round[c]+=shade
        }
      }
      for(let c=0;c<3;c++){
        preview[d+c]=acc[c]/16
        if(row<2) proof[d+c]=round[c]/16
      }
      preview[d+3]=255
      if(row<2)proof[d+3]=255
    }
  }
}
png(resolve(audit,'icons.png'),preview,pitch*5,pitch*3)
png(resolve(audit,'R3.png'),proof,pitch*5,pitch*2)
console.log('R3 • 5 款图标 × 3 组配色，浅色、深色分层入包，灰度只作校样。')
