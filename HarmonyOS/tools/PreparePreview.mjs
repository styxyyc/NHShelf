// 在独立目录中构建预览样本。生产工程与 QA 资料一律只读，不打入正式包。
import {readFileSync,writeFileSync,cpSync,mkdirSync,existsSync} from 'node:fs'
import {resolve,dirname} from 'node:path'
import {ComicZip} from '../entry/src/main/ets/core/Archive.ets'
const boot=['Startup','Recovery','StoreError'].includes(process.env.NHSHELF_SCENE)
const r=resolve(boot?'test-output/startup-app':'test-output/preview-app'),main='entry/src/main/',ets=main+'ets/'
function put(path,data) {
  const out=resolve(r,path)
  mkdirSync(dirname(out),{recursive:true})
  writeFileSync(out,data)
}
function copy(path) {
  cpSync(path,resolve(r,path),{recursive:true,force:true})
}
for(const path of ['AppScope','hvigor','oh-package.json5','hvigorfile.ts','entry/oh-package.json5',
  'entry/hvigorfile.ts','entry/build-profile.json5','entry/libs','entry/oh-package-lock.json5',main+'cpp',main+'resources'])copy(path)
const profile=JSON.parse(readFileSync('build-profile.json5','utf8'))
// 用本次编译生成的 loader.json 提供模块映射，保持正式包的 OHM URL 设置。
put('build-profile.json5',JSON.stringify(profile,null,2))
const manifest=JSON.parse(readFileSync(main+'module.json5','utf8'))
delete manifest.module.extensionAbilities
delete manifest.module.requestPermissions
delete manifest.module.abilities[0].backgroundModes
put(main+'module.json5',JSON.stringify(manifest,null,2))
put(ets+'entryability/EntryAbility.ets',"import { UIAbility } from '@kit.AbilityKit'\nexport default class EntryAbility extends UIAbility {}\n")
if (boot) {
  copy(ets)
  // SDK Previewer 不启动 UIAbility，文件目录为空。仅在隔离副本补充两个测试目录。
  const dir=resolve(r,'sandbox').replaceAll('\\','/')
  mkdirSync(dir,{recursive:true})
  const model=ets+'state/LibraryModel.ets'
  let src=readFileSync(model,'utf8').replace(/\r\n/g,'\n')
    .replace('if (!context || !context.filesDir || !context.cacheDir)', 'if (!context)')
    .replace('this.store.initialize(context.filesDir, context.cacheDir)',
      "this.store.initialize('"+dir+"/files', '"+dir+"/cache')")
  if(!src.includes(dir))throw new Error('Missing Previewer directory substitution')
  put(model,src)
  const wire=ets+'net/NativeWire.ets'
  const offline=readFileSync(wire,'utf8').replace(/  private async transfer\([^]*?Promise<ArrayBuffer> \{[^]*?\n  \}/,
    '  private async transfer(req: WireRequest, sink?: Incoming): Promise<ArrayBuffer> { throw problem(499) }')
  if (offline.includes('this.session.fetch(')) throw new Error('Unexpected preview transport')
  put(wire,offline)
  if(process.env.NHSHELF_SCENE==='StoreError') {
    const store=ets+'storage/LibraryStore.ets'
    put(store,readFileSync(store,'utf8').replace('export class LibraryStore {',
      'export class LibraryStore {\n  private failOnce: boolean = true')
      .replace('    this.base = files', "    if (this.failOnce) { this.failOnce = false; throw new Error('书库暂时不可用') }\n    this.base = files"))
  }
  console.log('Preview only · offline launch',r)
  process.exit(0)
}
put(main+'resources/base/profile/main_pages.json',JSON.stringify({src:['pages/PreviewHome']}))
const ref=resolve(process.env.NHSHELF_REFERENCE||'./tests/reference')
const file=readFileSync(resolve(ref,'QA/Tide-demo.cbz'))
const source={length:file.length,read:(start,len)=>new Uint8Array(file.buffer,file.byteOffset+start,len)}
const book=new ComicZip(source)
put(main+'resources/base/media/tide.png',book.extract(source,book.pages[0]))
for(const path of ['live/Ring.ets','live/Presentation.ets'])copy(ets+path)
// 仅把系统注入的 LocalStorage 改成预览宿主传入的数值，保留组件的完整 build 方法。
for(const kind of ['Card','Lock']){
  const path=ets+'pages/Progress'+kind+'.ets'
  const src=readFileSync(path,'utf8').replace(/\r\n/g,'\n')
    .replace('@Entry\n@Component\nstruct ','@Component\nexport struct ')
    .replace(/@LocalStorageProp\('[^']+'\)/g,'@Prop')
  put(path,src)
}
put(ets+'pages/PreviewHome.ets',readFileSync('tests/preview/PreviewHome.ets','utf8'))
console.log('Preview only',r)

if (process.env.NHSHELF_PREVIEW_UI === '1') {
  for(const folder of ['core','state','ui','pages','storage','reader','net','live','explore','backup','vision','shelf']) {
    if(existsSync(ets+folder))copy(ets+folder)
  }
  for(const kind of ['Card','Lock']){
    const path=ets+'pages/Progress'+kind+'.ets'
    const src=readFileSync(path,'utf8').replace(/\r\n/g,'\n')
      .replace('@Entry\n@Component\nstruct ','@Component\nexport struct ').replace(/@LocalStorageProp\('[^']+'\)/g,'@Prop')
    put(path,src)
  }
  put(main+'resources/base/media/shelf_atlas.png',readFileSync(resolve(ref,'NHShelf-iOS/NHShelf/Resources/Shelf.png')))
  for (let i=0;i<3;i++)put(main+'resources/base/media/tide'+i+'.png',book.extract(source,book.pages[i]))
  function change(path,fn){put(ets+path,fn(readFileSync(ets+path,'utf8').replace(/\r\n/g,'\n')))}
  const variants=['Shelf','Discover','Me','Detail','Panel','Reader','Temporary','Download','Explore']
  put(main+'resources/base/profile/main_pages.json',JSON.stringify({src:['pages/PreviewHome','pages/Plate',...variants.map(x=>'pages/Test'+x)]}))
  put(ets+'pages/Plate.ets',readFileSync('tests/preview/Plate.ets'))
  put(ets+'pages/Fixture.ets',readFileSync('tests/preview/Fixture.ets'))
  const letters=readFileSync('tests/reference/QA/Lettering-4.cbz')
  const io={length:letters.length,read:(a,b)=>new Uint8Array(letters.buffer,letters.byteOffset+a,b)}
  const pages=new ComicZip(io)
  for(let i=0;i<4;i++)put(main+'resources/base/media/plate'+i+'.jpg',pages.extract(io,pages.pages[i]))
  const measured=JSON.parse(readFileSync('tests/preview/qa-vision.json','utf8'))
  if(measured.length!==4||measured.flatMap(p=>p.entries).length!==13)throw Error('Missing QA replay')
  const data=measured.map(p=>'if (n === '+p.page+') scan = new Scan('+p.width+','+p.height+',['+
    p.entries.map(b=>'this.block('+[JSON.stringify(b.text),JSON.stringify(b.result),b.box.x,b.box.y,b.box.w,b.box.h,b.vertical,b.dark].join(',')+')').join(',')+'])').join('\n    ')
  put(ets+'pages/FixtureVision.ets',readFileSync('tests/preview/FixtureVision.ets','utf8').replace('// PLATE_DATA',()=>data))
  change('vision/ReaderVision.ets',s=>"import { FixtureVision } from '../pages/FixtureVision'\n"+s.replace('new DeviceVision(vm, session)',"vm.filter === 'qa-letters' ? new FixtureVision() : new DeviceVision(vm, session)"))
  // 预览书页和存储只在这份临时副本中生效，禁止读取私人书库或发出网站请求。
  change('storage/LibraryStore.ets',s=>s
    .replace('  index(book: Book): Page[] {',`  index(book: Book): Page[] {
    if (book.id.startsWith('local-demo-')) {
      const sample: Page[] = []
      for (let n=1; n<=book.count; n++) sample.push(new Page('fixture'+n,832,1200))
      return sample
    }`)
    .replace('  save(): void {','  save(): void {\n    if (!this.root) return')
    .replace('  saveReading(record: ReadingRecord, book: Book): void {',
      '  saveReading(record: ReadingRecord, book: Book): void {\n    if (!this.root) return'))
  change('state/OnlineModel.ets',s=>s.replace('  connectService(): void {',
    '  connectService(): void {\n    if (!this.vm.store.root) return'))
  // 用演示图替换图片读取。Preview App 的清单已移除网络权限。
  change('ui/Elements.ets',s=>s.replace(/  private async obtain\([^)]*\): Promise<void> \{[\s\S]*?\n  \}\n\n  build/, "  private async obtain(retry: boolean = false): Promise<void> {\n    this.url = 'demo'\n  }\n\n  build")
    .replace('Image(this.url)',"Image(this.vm.filter === 'qa-letters' ? [$r('app.media.plate0'),$r('app.media.plate1'),$r('app.media.plate2'),$r('app.media.plate3')][Number(this.page?.src.slice(7)) - 1] : [$r('app.media.tide0'),$r('app.media.tide1'),$r('app.media.tide2')][(Number(this.page?.src.slice(7)) - 1) % 3])")
    .replace('} else if (this.url) {',`} else if (this.url && !this.page) {
        Stack({alignContent:Alignment.TopStart}) {
          Image($r('app.media.shelf_atlas')).width('100%').height('100%').objectFit(ImageFit.Fill)
            .autoResize(false).draggable(false)
            .scale({x:4.096,y:3.054,centerX:'0%',centerY:'0%'})
            .translate({x:String(-1.2 - (this.book.sourceId % 4) * 102.4)+'%',y:String(-0.9 - Math.floor(this.book.sourceId / 4) * 101.8)+'%'})
        }.width('100%').height('100%').clip(true)
      } else if (this.url) {`))
  change('reader/ReaderPage.ets',s=>s.replace('this.vm.onReaderBack = () =>', "if (this.vm.filter === 'qa-panel') this.controller.panel = 'progress'\n    this.vm.onReaderBack = () =>"))
  let index=readFileSync(ets+'pages/Index.ets','utf8').replace(/\r\n/g,'\n')
  for(const name of variants){
    put(ets+'pages/Test'+name+'.ets',"import { loadSample } from './Fixture'\n"+index.replace('struct Index {','struct Test'+name+' {')
       .replace('this.vm.start(this.getUIContext(),this.system.resumeToken,this.system.localStart)',"loadSample(this.vm,'"+name+"')"))
  }
}

if (process.env.NHSHELF_PREVIEW_UI === '1') {
  const path=ets+'pages/TestPanel.ets'
  const src=readFileSync(resolve(r,path),'utf8')
    .replace("loadSample(this.vm,'Panel')","")
    .replace('this.vm.wide = this.vm.width >= 720', `this.vm.wide = this.vm.width >= 720
      if (!this.vm.booted && this.vm.width > 0) {
        const sample = ['Panel','Shelf','Discover','Me','Detail','Reader','Temporary','Download','Explore']
        const w = Math.round(this.vm.width)
        const slot = w >= 1000 ? w - 1120 : w - 400
        const letters = ['Letters','Letters2','Letters3','Letters4','LettersManual','LettersStrip']
        loadSample(this.vm, letters[slot - 14] ?? sample[w === 440 ? 2 : w % 10] ?? 'Shelf')
      }`)
  put(path,src.replace(".backgroundColor(BASE).onAreaChange((_,area)",".backgroundColor(BASE).padding({top:this.vm.width === 440 ? 40 : 0}).onAreaChange((_,area)"))
}
