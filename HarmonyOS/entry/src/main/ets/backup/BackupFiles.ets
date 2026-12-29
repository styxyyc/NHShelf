import { fileIo as fs } from '@kit.CoreFileKit'
import { taskpool, util } from '@kit.ArkTS'
import { cryptoFramework } from '@kit.CryptoArchitectureKit'
import { Book, Shelf, MAX_BOOK } from '../core/Models'
import { decodeShelf } from '../core/Snapshot'
import { documentUri } from '../core/Volumes'
import { folderFor, FileSource, discardDir, exists, writeJson, put } from '../storage/Files'
import { ImportJob, prepare } from '../storage/ImportService'
import { Incoming, parseBackup, Portable, mergeShelves } from './Portable'
import { keyFor, fromKey } from './Entries'
import { sha256, unlock, seal, INDEX_LIMIT } from './Envelope'

const INDEX:string = '用户数据.nhbackup'
const LOCAL:string = '导入作品'
const OFFLINE:string = '离线作品'

export class BackupTarget {
  owner:string = ''
  uri:string = ''
  folder:boolean = false
  offline:boolean = false
  root:string = ''
}

export class Audit {
  index:string = ''
  count:number = 0
  copies:number = 0
  missing:number = 0
  skipped:number = 0
  bytes:number = 0
  name:string = ''
  revision:number = 0
}

export class Restored {
  snapshot:string = ''
  fresh:string[] = []
  missing:number = 0
  count:number = 0
  stage:string = ''
}

function canceled():void {
  if (taskpool.Task.isCanceled()) throw new Error('操作已停止')
}

function pathOf(uri:string):string {
  if (!documentUri(uri) || fs.lstatSync(uri).isSymbolicLink()) throw new Error('无法打开所选文件夹')
  const f = fs.openSync(uri,fs.OpenMode.READ_ONLY | fs.OpenMode.DIR)
  try {
    const path = f.path.replace(/\/$/,'')
    if (!path.startsWith('/') || path.includes('/../') || path.endsWith('/..')) throw new Error('目录不可用')
    return path
  } finally { fs.closeSync(f) }
}

function directory(dir:string):void {
  const stat = fs.lstatSync(dir)
  if (!stat.isDirectory() || stat.isSymbolicLink()) throw new Error('子目录或授权无效')
}

function regular(path:string):number {
  const stat = fs.lstatSync(path)
  if (!stat.isFile() || stat.isSymbolicLink() || stat.size < 1 || stat.size > MAX_BOOK) throw new Error('备份文件不可用')
  return stat.size
}

function hex(bytes:Uint8Array):string {
  return Array.from(bytes).map((x:number) => x.toString(16).padStart(2,'0')).join('')
}

function emptyOutput(path:string):fs.File {
  const file = fs.openSync(path,fs.OpenMode.WRITE_ONLY | (path.startsWith('file:') ? 0 :
    (fs.OpenMode.CREATE | fs.OpenMode.NOFOLLOW)))
  try {
    const stat = fs.statSync(file.fd)
    if (stat.size !== 0 || !stat.isFile()) throw new Error('目标文件已有内容，请另选空文件')
    return file
  } catch (_) {
    fs.closeSync(file)
    throw new Error('不会覆盖已有备份，请重新选择')
  }
}

export function archiveName(book:Book):string {
  const key = keyFor(book.id)
  if (!key) throw new Error('书目编号无效')
  if (key.startsWith('site-')) return key+'.cbz'
  const title = Array.from(book.title).slice(0,40).join('').replace(/[/\\:\u0000-\u001f\u007f-\u009f]/g,'-')
  return '【' + title + '】' + key + '.cbz'
}

function digestCopy(input:string,out:string = ''):string {
  const source = new FileSource(input)
  let file:fs.File|undefined
  try {
    if (source.length <= 0 || source.length > MAX_BOOK) throw new Error('漫画文件长度不符')
    if (out) file = emptyOutput(out)
    const md = cryptoFramework.createMd('SHA256')
    for (let at = 0; at < source.length; at += 1048576) {
      canceled()
      const bytes = source.read(at,Math.min(1048576,source.length-at))
      md.updateSync({data:bytes})
      if (file) put(file.fd,bytes.buffer as ArrayBuffer)
    }
    if (file) {
      fs.fsyncSync(file.fd)
      if (fs.statSync(file.fd).size !== source.length) throw new Error('漫画副本保存不完整')
    }
    return hex(md.digestSync().data)
  } finally {
    source.close()
    if (file) fs.closeSync(file)
  }
}

export async function saveBackup(target:BackupTarget,current:string,code:string):Promise<Audit> {
  const s = decodeShelf(current,target.owner)
  const portable = new Portable(s)
  const core = await import('./Exchange')
  portable.exchange = core.capture(s,portable.profile)
  const report = new Audit()
  const entries = portable.library.entries
  report.count = Object.keys(entries).length
  if (!documentUri(target.uri)) throw new Error('请重新选择备份位置')
  let output = target.uri
  if (target.folder) {
    const parent = pathOf(target.uri)
    report.name = 'NHshelf-' + Date.now().toString() + '-' + util.generateRandomUUID().slice(0,8)
    const dir = parent + '/' + report.name
    if (exists(dir)) throw new Error('目标目录冲突')
    fs.mkdirSync(dir)
    directory(dir)
    output = dir + '/' + INDEX
    const keys = Object.keys(entries).filter((key:string) => {
      const b = s.titles[fromKey(key)]
      return !b.missing && (b.id.startsWith('local-') || target.offline && b.downloaded)
    })
    for (const key of keys) {
      canceled()
      const b = s.titles[fromKey(key)]
      const source = folderFor(target.root,b.id) + '/book.cbz'
      const sub = dir + '/' + (b.id.startsWith('local-') ? LOCAL : OFFLINE)
      if (!exists(sub)) fs.mkdirSync(sub)
      directory(sub)
      report.bytes += regular(source)
      entries[key].harmonyDigest = digestCopy(source,sub + '/' + archiveName(b))
      report.copies++
      taskpool.Task.sendData(report.copies,keys.length+1)
    }
  }
  // 索引最后写出。中止时不触碰任何原件或其他备份。
  canceled()
  const bytes = seal(JSON.stringify(portable),code)
  const file = emptyOutput(output)
  try {
    put(file.fd,bytes.buffer as ArrayBuffer)
    fs.fsyncSync(file.fd)
    if (fs.statSync(file.fd).size !== bytes.length) throw new Error('备份索引保存不完整')
    report.bytes += bytes.length
  } finally { fs.closeSync(file) }
  return report
}

class ReadPlan {
  data:Incoming
  report:Audit = new Audit()
  sources:Record<string,string> = {}
  constructor(data:Incoming) { this.data = data }
}

function candidates(dir:string,local:boolean):Map<string,string> {
  const map = new Map<string,string>()
  if (!exists(dir)) return map
  directory(dir)
  const names = fs.listFileSync(dir,{listNum:50001})
  if (names.length > 50000) throw new Error('备份文件过多')
  for (const name of names) {
    if (/[/\\\u0000]/.test(name)) continue
    const match = local ? /】(local-[\da-f-]{36})\.cbz$/i.exec(name) : /^(site-[1-9]\d{0,10})\.cbz$/.exec(name)
    if (!match) continue
    const id = fromKey(match[1])
    if (!id) continue
    map.set(id,map.has(id) ? '' : dir+'/'+name)
  }
  return map
}

async function plan(target:BackupTarget,s:Shelf,code:string):Promise<ReadPlan> {
  if (!documentUri(target.uri) || s.owner !== target.owner) throw new Error('备份位置或书库已变化')
  const dir = target.folder ? pathOf(target.uri) : ''
  const index = dir ? dir+'/'+INDEX : target.uri
  if (dir) regular(index)
  const f = new FileSource(index)
  let bytes:Uint8Array
  try {
    if (f.length < 29 || f.length > INDEX_LIMIT) throw new Error('索引长度不符，最大支持 32 MiB')
    bytes = f.read(0,f.length)
  } finally { f.close() }
  const data = parseBackup(unlock(bytes,code),target.owner)
  if (data.exchange) {
    const core = await import('./Exchange')
    if (data.packetOnly) {
      data.entries = core.applyPacket(s,data.exchange,true)
      if (!data.entries) throw new Error('没有匹配的作品或版本')
    } else core.applyPacket(data.shelf,data.exchange)
  }
  const result = new ReadPlan(data)
  const report = result.report
  report.revision = s.revision
  report.index = hex(sha256(bytes))
  report.count = data.entries
  report.skipped = data.skipped
  if (data.packetOnly) return result
  const locals = dir ? candidates(dir+'/'+LOCAL,true) : new Map<string,string>()
  const offline = dir && target.offline ? candidates(dir+'/'+OFFLINE,false) : new Map<string,string>()
  for (const id of Object.keys(data.shelf.records)) {
    const old = s.titles[id]
    const local = id.startsWith('local-')
    if (old && !old.missing && (old.downloaded || local)) continue
    const file = local ? locals.get(id) : offline.get(id)
    if (!file || (!local && !data.digests[id])) {
      if (local) report.missing++
      continue
    }
    if (exists(folderFor(target.root,id))) throw new Error('目标目录已存在，已保留原文件，请检查书库')
    report.bytes += regular(file)
    report.copies++
    result.sources[id] = file
  }
  return result
}

export async function inspectBackup(target:BackupTarget,current:string,code:string):Promise<Audit> {
  return (await plan(target,decodeShelf(current,target.owner),code)).report
}

export async function restoreBackup(target:BackupTarget,current:string,code:string,expected:Audit,
  options:boolean):Promise<Restored> {
  const s = decodeShelf(current,target.owner)
  const info = await plan(target,s,code)
  const report = info.report
  if (report.index !== expected.index || report.copies !== expected.copies || report.bytes !== expected.bytes ||
    report.missing !== expected.missing || report.revision !== expected.revision) throw new Error('内容已变化，请重新检查后恢复')
  const result = new Restored()
  result.missing = report.missing
  result.count = report.count
  const stage = fs.mkdtempSync(target.root+'/books/.restore-')
  result.stage = stage
  try {
    for (const id of Object.keys(info.sources)) {
      canceled()
      const original = info.data.shelf.titles[id]
      const job = new ImportJob()
      job.root = target.root
      job.source = info.sources[id]
      job.report = false
      const dir = stage+'/'+id
      fs.mkdirSync(dir)
      const checked = await prepare(job,dir)
      if (original.count !== checked.count && original.count > 0) throw new Error('备份中的页数与漫画不符')
      const digest = info.data.digests[id]
      if (digest && digest !== digestCopy(dir+'/book.cbz')) throw new Error('漫画校验未通过，未合并书库')
      original.count = checked.count
      original.bytes = checked.bytes
      original.stamp = checked.stamp
      original.added = original.added || checked.added
      original.downloaded = !id.startsWith('local-')
      original.missing = false
      writeJson(dir+'/book.json',original)
      result.fresh.push(id)
      taskpool.Task.sendData(result.fresh.length,report.copies+1)
    }
    canceled()
    result.snapshot = JSON.stringify(info.data.packetOnly ? s : mergeShelves(s,info.data.shelf,options))
    if (new util.TextEncoder().encodeInto(result.snapshot).byteLength > 64000000) throw new Error('合并后的书库索引过大')
    canceled()
    return result
  } catch (error) {
    discardDir(stage)
    throw new Error((error as Error).message)
  }
}
