import type { LibraryModel } from './LibraryModel'
import { picker } from '@kit.CoreFileKit'
import { util } from '@kit.ArkTS'
import { Book, Mount, Shelf, clamp, formatBytes } from '../core/Models'
import { finishScan, installVolumeBook, documentUri } from '../core/Volumes'
import { rememberVolume, activateVolume, releaseVolume, CloudFetch } from '../storage/VolumeAccess'
import { VolumeWorker } from '../storage/VolumeWorker'
import { ScanRequest } from '../storage/VolumeScan'
import { nameFrom } from '../storage/Files'
import { forget } from '../explore/Flow'

@ObservedV2
export class VolumeModel {
  private vm:LibraryModel
  private worker:VolumeWorker = new VolumeWorker()
  private fetcher:CloudFetch = new CloudFetch()
  private canceled:boolean = false
  private selecting:boolean = false
  @Trace working:boolean = false
  @Trace hint:string = ''

  constructor(vm:LibraryModel) { this.vm = vm }

  folderSupported():boolean {
    return canIUse('SystemCapability.FileManagement.UserFileService.FolderSelection')
  }

  count(m:Mount):number {
    return Object.values(this.vm.shelf.titles).filter((b:Book) => b.mount === m.id && !b.missing).length
  }

  active():Mount[] {
    return this.vm.shelf.mounts.filter((v:Mount) => !v.inactive)
  }

  async pick(single:boolean,old?:Mount):Promise<void> {
    const vm = this.vm
    if (!vm.context || vm.busy || this.working || this.selecting) return
    const shelf = vm.shelf
    this.selecting = true
    try {
      if (!single && !this.folderSupported()) {
        vm.toast('系统不支持目录授权，可选择单个漫画文件')
        return
      }
      const dialog = new picker.DocumentViewPicker(vm.context)
      const selected = single ? await dialog.select({maxSelectNumber:1,fileSuffixFilters:['漫画|.cbz,.zip']}) :
        await dialog.select({maxSelectNumber:1,selectMode:picker.DocumentSelectMode.FOLDER})
      if (!selected.length || shelf !== vm.shelf || vm.busy) return
      const uri = selected[0].replace(/\/$/,'')
      if (!documentUri(uri)) {
        vm.toast('此来源不能挂载，请使用导入副本')
        return
      }
      const existing = shelf.mounts.find((v:Mount) => v.uri === uri)
      if (old && old.id !== existing?.id || existing && existing.single !== single) {
        vm.toast('请重新选择原来的位置。新位置可单独添加。')
        return
      }
      const m = existing ?? new Mount()
      if (!existing) {
        m.id = util.generateRandomUUID().toLowerCase()
        m.uri = uri
        m.title = nameFrom(uri)
        m.single = single
      }
      const persisted = await rememberVolume(uri)
      if (shelf !== vm.shelf) return
      m.persistent = persisted || m.persistent
      if (!existing) shelf.mounts.push(m)
      m.inactive = false
      vm.persist(false)
      await this.scan(m)
    } catch (_) {
      if (shelf === vm.shelf) vm.toast('未获得文件访问权限')
    } finally {
      this.selecting = false
    }
  }

  private begin(name:string):void {
    this.canceled = false
    this.hint = ''
    this.vm.busy = name
    this.working = true
    this.vm.percent = 0
  }

  private finish():void {
    this.working = false
    this.vm.busy = ''
    this.vm.percent = 0
  }

  cancel():void {
    this.canceled = true
    this.worker.cancel()
    this.fetcher.stop()
  }

  private async perform(m:Mount,only:string = ''):Promise<boolean> {
    const vm = this.vm
    const shelf = vm.shelf
    await activateVolume(m)
    if (this.canceled || shelf !== vm.shelf) return false
    const request = new ScanRequest(m,vm.store.root,Object.values(shelf.titles),only)
    const result = await this.worker.scan(request,(n:number,total:number) => {
      if (this.working && total) vm.percent = Math.floor(n/total*100)
    })
    if (this.canceled || shelf !== vm.shelf) return false
    const seen = new Set<string>(result.seen)
    for (const b of result.books) {
      const old = shelf.titles[b.id]
      if (b.cloud && old) {
        b.title = old.title
        b.tags = old.tags
        b.tagIds = old.tagIds
        b.count = old.count
      }
      installVolumeBook(shelf,b)
    }
    const absent = finishScan(shelf,m,seen,result.complete)
    for (const b of Object.values(shelf.titles)) {
      if (b.mount === m.id && b.missing) forget(shelf,b.id)
    }
    if (!only) {
      m.skipped = result.skipped
      m.scanned = Date.now()
    }
    vm.memoryGeneration++
    vm.explore.changed(true)
    if (!vm.persist()) return false
    if (only) return !!result.books.find((b:Book) => b.id === only && !b.cloud)
    this.hint = '可读或可按需获取 ' + this.count(m) + ' 本' + (absent ? '，未找到 ' + absent + ' 本' : '') +
      (result.skipped ? '，跳过 ' + result.skipped + ' 项' : '') + (result.complete ? '' : '，未完整扫描，保留旧记录')
    return true
  }

  async scan(m:Mount):Promise<void> {
    if (this.vm.busy || this.working || m.inactive) return
    this.begin('扫描挂载位置')
    try {
      await this.perform(m)
    } catch (_) {
      this.hint = '未能访问目录或文件，请检查网络、文件格式和授权。旧索引已保留。'
    } finally {
      if (this.canceled) this.hint = '已停止扫描，原文件未变动'
      this.finish()
      if (this.hint) this.vm.toast(this.hint)
    }
  }

  async openCloud(b:Book,start:number,preview:boolean,hidden:boolean):Promise<void> {
    const vm = this.vm
    if (!vm.ui || vm.busy || this.working || this.selecting) return
    const m = this.active().find((v:Mount) => v.id === b.mount)
    if (!m) return
    const shelf = vm.shelf
    const route = vm.routeToken
    this.selecting = true
    let done = false
    try {
      const choice = await vm.ui.getPromptAction().showDialog({title:'从云端读取漫画？',
        message:'将通过系统文件服务获取所选漫画' + (b.bytes ? '，约 ' + formatBytes(b.bytes) : '') +
          '。可能使用移动数据。需要离线长期保存时，请导入副本。',
        buttons:[{text:'取消',color:'#888888'},{text:'读取',color:vm.accent}]})
      if (choice.index !== 1 || shelf !== vm.shelf || route !== vm.routeToken || vm.busy) return
      this.begin('读取云端漫画')
      await activateVolume(m)
      const uris = await this.worker.cloud(m,b)
      for (let i=0;i<uris.length;i++) {
        if (this.canceled) return
        vm.busy = '从云端获取 ' + (i+1) + ' / ' + uris.length
        await this.fetcher.waitFor(uris[i],(n:number,size:number) => {
          vm.percent = Math.floor(100*(i+clamp(n/size,0,1))/uris.length)
        })
      }
      if (this.canceled) return
      vm.busy = '校验漫画'
      done = await this.perform(m,b.id)
      if (!done && !this.canceled) vm.toast('云端文件未就绪，请在系统文件管理中下载后刷新')
    } catch (_) {
      if (this.working && !this.canceled) vm.toast('未能取得文件，请在系统文件管理中下载后刷新')
    } finally {
      this.selecting = false
      if (this.working) this.finish()
    }
    if (!done || shelf !== vm.shelf || route !== vm.routeToken || this.canceled) return
    const current = shelf.titles[b.id]
    if (vm.selected.id === b.id) {
      vm.selected = current
      vm.selectedPages = vm.store.index(current)
    }
    vm.read(current,start,preview,hidden)
  }

  async disconnect(m:Mount):Promise<void> {
    const vm = this.vm
    if (!vm.ui || vm.busy || this.working || m.inactive) return
    const shelf = vm.shelf
    try {
      const result = await vm.ui.getPromptAction().showDialog({title:'断开只读挂载？',
        message:m.title + '\n书架将隐藏此位置的作品，保留阅读进度。重新选择同一位置可恢复。外部文件保持原样。',
        buttons:[{text:'取消',color:'#888888'},{text:'断开',color:vm.accent}]})
      if (result.index !== 1 || vm.shelf !== shelf || vm.busy) return
      m.inactive = true
      for (const b of Object.values(shelf.titles)) {
        if (b.mount !== m.id) continue
        b.missing = true
        forget(shelf,b.id)
      }
      vm.explore.changed(true)
      if (!vm.persist()) return
      const shared = vm.store.sharedVolume(m.uri)
      const ok = shared || await releaseVolume(m)
      if (shelf !== vm.shelf) return
      m.persistent = false
      vm.persist(false)
      this.hint = shared ? '已断开，其他书库的授权已保留' : ok ? '已断开，外部文件保持原样' : '已断开，系统未确认撤回文件授权'
    } catch (_) {}
  }
}
