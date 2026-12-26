// A small image-only ZIP reader/writer. Work on one page at a time and
// never extract a member name to the filesystem or render active content.
const limit=48*1024*1024,totalLimit=512*1024*1024;
const table=Uint32Array.from({length:256},(_,v)=>{
  for(let n=0;n<8;n++)v=v&1?(v>>>1)^0xedb88320:v>>>1;
  return v>>>0;
});
const crc32=bytes=>{
  let value=0xffffffff;
  for(let i=0;i<bytes.length;i++)value=(value>>>8)^table[(value^bytes[i])&255];
  return (value^0xffffffff)>>>0;
};
export const isImage=name=>/\.(?:png|jpe?g|gif|webp|avif)$/i.test(name);
export const isArchive=name=>/\.(?:cbz|zip)$/i.test(name);
export const compareNames=(a,b)=>a.name.localeCompare(b.name,'zh-CN',{numeric:true,sensitivity:'base'});
function format(b){
  const at=(pos,...values)=>values.every((v,i)=>v===b[pos+i]);
  if(b.length>=16&&b.length<=limit){
    if(at(0,255,216,255))return 'jpeg';
    if(at(0,137,80,78,71,13,10,26,10))return 'png';
    if(at(0,82,73,70,70)&&at(8,87,69,66,80))return 'webp';
    if(at(0,71,73,70,56)&&[55,57].includes(b[4])&&b[5]===97)return 'gif';
    if(at(4,102,116,121,112,97,118,105))return 'avif';
  }
  throw new Error('图片已损坏、格式不支持或超过 48 MB。');
}
export async function imageData(blob,expected){
  if(blob.size>limit)throw new Error('单页不能超过 48 MB。');
  const data=new Uint8Array(await blob.arrayBuffer()),type=format(data),crc=crc32(data);
  if(expected!=null&&crc!==expected)throw new Error('图片校验失败，请检查原文件。');
  // WebKit private sessions do not reliably stage Blob files in IndexedDB.
  // Store the bytes directly and materialize a Blob only when displaying.
  return {data:data.buffer,type:'image/'+type,crc};
}
function invalid(){throw new Error('请选择完整、未加密的 CBZ 或 ZIP 图片包。');}
async function slice(file,start,size){
  if(start<0||size<0||start+size>file.size)invalid();
  return new DataView(await file.slice(start,start+size).arrayBuffer());
}
const u16=(v,n)=>v.getUint16(n,true),u32=(v,n)=>v.getUint32(n,true);
async function inflate(blob,size){
  let stream;
  try{stream=new DecompressionStream('deflate-raw');}
  catch{throw new Error('此浏览器不支持解压这种文件，请选未压缩 CBZ 或图片文件夹。');}
  const reader=blob.stream().pipeThrough(stream).getReader(),parts=[];
  let actual=0;
  try{
    for(;;){
      const {done,value}=await reader.read();
      if(done)break;
      actual+=value.byteLength;
      if(actual>size)invalid();
      parts.push(value);
    }
  }finally{await reader.cancel().catch(()=>{});}
  if(actual!==size)invalid();
  return new Blob(parts);
}
export async function archivePages(file){
  if(file.size>totalLimit)throw new Error('每个压缩包最多 512 MB。');
  const length=Math.min(file.size,65557),end=await slice(file,file.size-length,length);
  let pos=length-22;
  while(pos>=0&&(u32(end,pos)!==0x06054b50||pos+22+u16(end,pos+20)!==length))pos--;
  if(pos<0||u16(end,pos+4)||u16(end,pos+6)||u16(end,pos+8)!==u16(end,pos+10))invalid();
  const count=u16(end,pos+10),bytes=u32(end,pos+12),offset=u32(end,pos+16);
  if(!count||count>21000||bytes>12*1024*1024||offset+bytes>file.size-length+pos)invalid();
  const dir=await slice(file,offset,bytes),items=[];
  let index=0,total=0;
  const decoder=new TextDecoder();
  for(let i=0;i<count;i++){
    if(index+46>bytes||u32(dir,index)!==0x02014b50)invalid();
    const flags=u16(dir,index+8),mode=u16(dir,index+10),crc=u32(dir,index+16),
      packed=u32(dir,index+20),size=u32(dir,index+24),nameSize=u16(dir,index+28),local=u32(dir,index+42);
    const next=index+46+nameSize+u16(dir,index+30)+u16(dir,index+32);
    if(next>bytes)invalid();
    const name=decoder.decode(new Uint8Array(dir.buffer,index+46,nameSize));
    index=next;
    if(!isImage(name)||/(^|[\\/])(?:\.|__MACOSX)/i.test(name))continue;
    total+=size;
    if((flags&1)||![0,8].includes(mode)||size>limit||packed>limit||total>totalLimit||!size||!packed||local+30+packed>offset)invalid();
    items.push({name,crc,size,load:async()=>{
      const header=await slice(file,local,30);
      const start=local+30+u16(header,26)+u16(header,28);
      if(u32(header,0)!==0x04034b50||u16(header,8)!==mode||(u16(header,6)&1)||start+packed>offset)invalid();
      const input=file.slice(start,start+packed);
      const decoded=mode===0?input:await inflate(input,size);
      if(decoded.size!==size)invalid();
      return imageData(decoded,crc);
    }});
  }
  if(!items.length||items.length>20000)throw new Error('没有可读的图片，或页数超过 20000。');
  return items.sort(compareNames);
}
function record(length,entries){
  const view=new DataView(new ArrayBuffer(length));
  for(const [offset,value,wide] of entries)wide?view.setUint32(offset,value,true):view.setUint16(offset,value,true);
  return view.buffer;
}
// The parts list contains immutable Blob references, never a book-sized
// ArrayBuffer. Bitmap bytes stay compressed, so no recompression is needed.
export async function packBook(book,getPage,signal){
  if(book.bytes>0xff000000||book.pages>20000)throw new Error('文件超过普通 CBZ 的容量限制。');
  const content=[],central=[],encoder=new TextEncoder();
  let offset=0,directory=0;
  for(let n=1;n<=book.pages;n++){
    if(signal.aborted)throw new DOMException('已取消','AbortError');
    const page=await getPage(book.key,n);
    if(!page?.blob)throw new Error('缺少第 '+n+' 页，请重新下载。');
    const {blob,crc}=page,size=blob.size;
    const ext=blob.type.split('/')[1].replace('jpeg','jpg');
    if(!['jpg','webp','gif','png','avif'].includes(ext))invalid();
    const name=encoder.encode(String(n).padStart(5,'0')+'.'+ext);
    const base=[[4,20],[12,33],[14,crc,1],[18,size,1],[22,size,1],[26,name.length]];
    const local=record(30,[[0,0x04034b50,1],...base]);
    const info=record(46,[[0,0x02014b50,1],[4,20],...base.map(([k,v,w])=>[k+2,v,w]),[42,offset,1]]);
    content.push(local,name,blob);
    central.push(info,name);
    offset+=30+name.length+size;directory+=46+name.length;
  }
  const end=record(22,[[0,0x06054b50,1],[8,book.pages],[10,book.pages],[12,directory,1],[16,offset,1]]);
  const safe=book.title.replace(/[\\/:*?"<>|\x00-\x1f]/g,'_').slice(0,110).trim()||'NHShelf';
  return new File([...content,...central,end],safe+'.cbz',{type:'application/vnd.comicbook+zip'});
}
