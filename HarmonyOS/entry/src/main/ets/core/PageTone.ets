export class PageTone {
  color: boolean = true
  horizontal: number = 0
  vertical: number = 0
  ratio: number = 1

  zoom(width:number,height:number): number {
    if (width <= 0 || height <= 0) return 1
    const h = Math.min(height,width/this.ratio)
    return Math.min(1.32,width/(h*this.ratio*(1-2*this.horizontal)),height/(h*(1-2*this.vertical)))
  }
}

// Preserve a guard band on both sides. Never trim a line that contains ink.
export function measurePage(data:Uint8Array,w:number,h:number): PageTone {
  const result = new PageTone()
  if (w < 16 || h < 16 || data.length !== w*h*4) return result
  result.ratio = w/h
  let chroma = 0
  let left = w, right = w, top = h, bottom = h
  const white = data[0] > 128
  for (let y=0;y<h;y++) {
    for (let x=0;x<w;x++) {
      const i = (y*w+x)*4
      const hi = Math.max(data[i],data[i+1],data[i+2])
      const lo = Math.min(data[i],data[i+1],data[i+2])
      if (hi-lo > 26) chroma++
      if (data[i+3] < 250 || (white ? lo < 243 : hi > 12)) {
        left = Math.min(left,x)
        right = Math.min(right,w-x-1)
        top = Math.min(top,y)
        bottom = Math.min(bottom,h-y-1)
      }
    }
  }
  result.color = chroma > w*h*0.008
  if (left+right < w*0.65 && top+bottom < h*0.65) {
    result.horizontal = Math.max(0,Math.min(left,right)-2)/w
    result.vertical = Math.max(0,Math.min(top,bottom)-2)/h
  }
  return result
}
