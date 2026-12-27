// 桌面经典图标与书架页签共享书脊位置、倾角和镂空尺寸，避免换成系统通用书架符号。
export const spines = [[275,775,118,515,0],[445,775,148,454,0],[744,769,132,526,-.273]]
export function spineGeometry(rect) {
  return spines.map(([x,y,w,h,r])=>{
    const paths=[rect(-w/2,-h,w,h,31)]
    if (x===445) for(const n of [65,112])paths.push(rect(-w*.28,-n-26,w*.56,26,12))
    return {x,y,h,r,paths}
  })
}
export function navArtwork(rect) {
  const d=spineGeometry(rect).map(({x,y,r,paths})=>paths.map(path=>path.map((p,i)=>{
    const pts=[]
    for(let j=0;j<p.length;j+=2){
      pts.push(+(x+Math.cos(r)*p[j]-Math.sin(r)*p[j+1]).toFixed(3),
        +(y+Math.sin(r)*p[j]+Math.cos(r)*p[j+1]).toFixed(3))
    }
    return (!i?'M':p.length===6?'C':'L')+pts.join(' ')
  }).join('')+'Z').join('')).join('')
  return '<svg xmlns="http://www.w3.org/2000/svg" width="28" height="26" viewBox="180 218 666 618"><path fill="#191919" fill-rule="evenodd" d="'+d+'"/></svg>\n'
}
