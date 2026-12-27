// Bundle the four SDK-rendered, non-personal QA pages. Only reads test-output.
import { readFileSync, writeFileSync } from 'node:fs'
import { crc32 } from 'node:zlib'
const files = [['ComicInfo.xml',Buffer.from('<?xml version="1.0" encoding="utf-8"?><ComicInfo><Title>海边的来信 · 多语文字测试</Title><Writer>NHshelf QA</Writer><PageCount>4</PageCount></ComicInfo>')]]
for (const [i,name] of ['Plate-phone-light','Plate2','Plate3','Plate4'].entries()){
  const bytes=readFileSync('test-output/previews/'+name+'.jpg')
  if(bytes.length<100000 || bytes.readUInt16BE(0)!==0xffd8 || bytes.readUInt16BE(bytes.length-2)!==0xffd9) throw Error('bad frame '+name)
  files.push(['0'+(i+1)+'.jpg',bytes])
}
const fileParts=[],catalog=[]
let offset=0
for(const [name,data] of files){
  const label=Buffer.from(name)
  const local=Buffer.alloc(30)
  local.writeUInt32LE(0x04034b50);local.writeUInt16LE(20,4);local.writeUInt16LE(33,12)
  local.writeUInt32LE(crc32(data),14);local.writeUInt32LE(data.length,18);local.writeUInt32LE(data.length,22)
  local.writeUInt16LE(label.length,26)
  const main=Buffer.alloc(46)
  main.writeUInt32LE(0x02014b50);main.writeUInt16LE(20,4);local.copy(main,6,4,30);main.writeUInt32LE(offset,42)
  fileParts.push(local,label,data);catalog.push(main,label)
  offset+=local.length+label.length+data.length
}
const dir=Buffer.concat(catalog),end=Buffer.alloc(22)
end.writeUInt32LE(0x06054b50);end.writeUInt16LE(files.length,8);end.writeUInt16LE(files.length,10)
end.writeUInt32LE(dir.length,12);end.writeUInt32LE(offset,16)
const file='test-output/Lettering-4.cbz'
writeFileSync(file,Buffer.concat([...fileParts,dir,end]))
console.log(file,offset+dir.length+end.length)
