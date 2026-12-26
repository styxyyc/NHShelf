'use strict';
// Use two pages from the generated demo book. No user files are read.
const {crc32,deflateRawSync}=require('node:zlib');
const fs=require('node:fs/promises'),path=require('node:path');
function pages(cbz){
  const out=[];
  for(let offset=0;out.length<2;){
    const size=cbz.readUInt32LE(offset+18);
    const start=offset+30+cbz.readUInt16LE(offset+26)+cbz.readUInt16LE(offset+28);
    out.push(cbz.subarray(start,start+size));offset=start+size;
  }
  return out;
}
function compressed(page,bad){
  const name=Buffer.from('1.jpg'),payload=deflateRawSync(page);
  const local=Buffer.alloc(30),dir=Buffer.alloc(46),end=Buffer.alloc(22);
  local.writeUInt32LE(0x04034b50);
  local.writeUInt16LE(20,4);local.writeUInt16LE(8,8);
  local.writeUInt32LE((crc32(page)^(bad?1:0))>>>0,14);
  local.writeUInt32LE(payload.length,18);local.writeUInt32LE(page.length,22);
  local.writeUInt16LE(name.length,26);
  dir.writeUInt32LE(0x02014b50);dir.writeUInt16LE(20,4);local.copy(dir,6,4,30);
  end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(1,8);end.writeUInt16LE(1,10);
  end.writeUInt32LE(dir.length+name.length,12);end.writeUInt32LE(local.length+name.length+payload.length,16);
  return Buffer.concat([local,name,payload,dir,name,end]);
}
module.exports=async function files(p,engine,cbz,{tap,show,modal,check,choose,waitForBody}){
  const [first,second]=pages(cbz);
  const imported=p.locator('[data-device^="file:"]');
  const dismiss=()=>p.waitForFunction(()=>!document.querySelector('#drawer[open]'));
  const removeFirst=async()=>{
    const node=imported.first(),key=await node.getAttribute('data-device');
    await node.locator('[aria-label="移除本机副本"]').tap();
    await modal(p,'移除副本');
    await p.locator('[data-device="'+key+'"]').waitFor({state:'detached'});
  };
  if(await p.evaluate(()=>{try{return !!new DecompressionStream('deflate-raw');}catch{return false;}})){
    await choose(compressed(first,true));await waitForBody(p,'图片校验失败');
    await p.locator('.sheet-heading button').tap();await dismiss();
    check(await imported.count()===0,engine+' corrupt CRC rejected before creating an empty import');
    await choose(compressed(first,false));await show(p,'[data-device^="file:"][data-status="ready"]');await dismiss();
    check((await imported.innerText()).includes('1 页'),engine+' ordinary DEFLATE CBZ imports and verifies page data');
    await removeFirst();
  }
  const tmp=path.resolve('.build');
  await fs.mkdir(tmp,{recursive:true});
  const directory=await fs.mkdtemp(path.join(tmp,'local-folder-'));
  const files=['10.jpg','2.jpg','readme.txt'];
  try{
    await Promise.all(files.map((name,i)=>fs.writeFile(path.join(directory,name),[second,first,'ignored'][i])));
    await tap(p,'导入文件');
    await p.locator('input[aria-label="本机文件夹"]').setInputFiles(directory);
    await modal(p,'仅导入此设备');await show(p,'[data-device^="file:"][data-status="ready"]');await dismiss();
    check((await imported.innerText()).includes('2 页')&&(await imported.innerText()).includes(path.basename(directory)),
      engine+' folder input groups two images and ignores unrelated files');
    const download=p.waitForEvent('download');
    await imported.locator('button[aria-label="导出 CBZ"]').tap();await p.locator('#drawer a[download]').tap();
    const exported=pages(await fs.readFile(await (await download).path()));
    check(exported[0].equals(first)&&exported[1].equals(second),engine+' folder natural page order and exact byte round-trip');
    await modal(p,'关闭');await removeFirst();
  }finally{
    for(const name of files)await fs.unlink(path.join(directory,name)).catch(()=>{});
    await fs.rmdir(directory);
  }
  if(await p.evaluate(()=>typeof showDirectoryPicker==='function'&&typeof navigator.storage?.getDirectory==='function')){
    // Substitute a private, disposable directory handle for the OS picker.
    // The app's handle storage, permission, scanning and import remain real.
    await p.evaluate(async data=>{
      const root=await navigator.storage.getDirectory();
      const folder=await root.getDirectoryHandle('test-library',{create:true});
      const file=await folder.getFileHandle('1.jpg',{create:true});
      const stream=await file.createWritable();
      await stream.write(Uint8Array.from(atob(data),c=>c.charCodeAt(0)));await stream.close();
      window.showDirectoryPicker=async options=>{
        if(options.mode!=='read')throw new Error('Unexpected write request');
        return folder;
      };
    },first.toString('base64'));
    await tap(p,'导入文件');await modal(p,'关联文件夹');await modal(p,'仅导入此设备');
    await show(p,'[data-device^="file:"][data-status="ready"]');await dismiss();
    await tap(p,'导入文件');await modal(p,'重新扫描');await modal(p,'仅导入此设备');await dismiss();
    await tap(p,'导入文件');await modal(p,'取消关联');await dismiss();
    await tap(p,'导入文件');await show(p,'[aria-label="关联文件夹"]');await modal(p,'关闭');
    check(await imported.count()===1&&await imported.locator('img.ready').count()===1,
      engine+' read-only handle persists across scans, duplicate suppressed, unlink keeps imported copy');
    await removeFirst();
  }
};
