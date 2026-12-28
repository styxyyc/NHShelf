package io.github.styxyyc.nhshelf

import android.content.Intent
import android.net.Uri
import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*
import org.json.JSONArray

internal class BookFiles(private val model:ShelfModel) {
    private val resolver get()=model.app.contentResolver
    private val library get()=model.library
    private val db get()=model.database
    var job:Job?=null
        private set
    var lost by mutableStateOf(setOf<String>())
        private set
    var checked by mutableStateOf(false)
        private set
    var roots by mutableStateOf(runCatching {
        val a=JSONArray(model.preference("roots","[]"))
        (0 until a.length()).map {Uri.parse(a.getString(it))}
    }.getOrDefault(emptyList()))
        private set

    fun root(uri:Uri?,add:Boolean=true):Boolean {
        if(uri==null) return false
        if(add) try {
            FilesTree(model.app,uri).persist()
        } catch(_:Exception) {model.notify("目录授权失败，请在系统文件管理器中重新选择");return false}
        roots=if(add) (listOf(uri)+roots).distinct().take(50) else roots-uri
        model.store("roots",JSONArray(roots.map(Uri::toString)).toString())
        return true
    }

    fun folderImages(uri:Uri?) {
        if(uri==null) return
        model.operation("正在整理文件夹",{
            val tree=FilesTree(model.app,uri)
            val photos=tree.list().filter { !it.folder &&
                it.name.substringAfterLast('.',"").lowercase() in ComicArchive.extensions}
            if(photos.isEmpty()) problem("当前文件夹没有可导入的图片")
            tree.label() to photos.map {it.uri}
        }) {(name,items)->add(items,imageTitle=name)}
    }

    fun add(uris:List<Uri>,mount:Boolean=false,fromFolder:Boolean=false,repair:Book?=null,imageTitle:String="",openAfter:Boolean=false) {
        if(uris.isEmpty()) {model.notify("已取消导入");return}
        if(uris.size>ComicArchive.MAX_PAGES) {model.notify("单次最多选择 4096 个文件");return}
        if(job?.isActive==true || model.books==null || model.importing.value!=null) return
        val status=model.importing
        status.value=ImportStatus("正在打开文件")
        job=model.viewModelScope.launch {
            var added=0
            var failed=0
            var lastError=""
            var last:Book?=null
            fun skip(e:Exception) {
                if(e is CancellationException) throw e
                failed++
                lastError=e.explain("导入失败，请确认是完整的 CBZ、ZIP 或图片")
            }
            try {
                val changes=withContext(model.writer) {
                    val known=db.books().associateBy {it.id}.toMutableMap()
                    val photos=mutableListOf<Incoming>()
                    fun progress(it:ImportStatus) {
                        status.value=if(uris.size>1 && photos.isEmpty()) it.copy(note="第 ${added+failed+1} 项 · ${it.note}") else it
                    }
                    suspend fun accept(file:Incoming?) {
                        val result=if(mount) {
                            val item=checkNotNull(file)
                            if(!fromFolder) resolver.takePersistableUriPermission(item.uri,Intent.FLAG_GRANT_READ_URI_PERMISSION)
                            val existing=repair ?: known.values.firstOrNull { it.mounted && it.info.source==item.uri.toString() }
                            if(repair!=null && known.values.any {it.mounted && it.id!=repair.id && it.info.source==item.uri.toString()})
                                problem("文件已关联其他作品")
                            library.mount(item,existing,::progress)
                        } else library.import(file,photos,repair,imageTitle,::progress)
                        val previous=known[result.id]
                        val book=result.keepReading(previous)
                        try {db.mark(book)} catch(e:Exception) {
                            if(previous==null) library.discard(book.id)
                            throw e
                        }
                        known[book.id]=book
                        last=book
                        added++
                    }
                    for(uri in uris.distinct()) {
                        ensureActive()
                        try {
                            val file=resolver.describe(uri)
                            if(file.image && !mount && repair==null) photos+=file
                            else accept(file)
                        } catch(e:Exception) {skip(e)}
                    }
                    if(photos.isNotEmpty()) try {accept(null)} catch(e:Exception) {skip(e)}
                    db.books()
                }
                library.mounts.track(changes)
                model.images.clear()
                model.booksAfterFiles(changes)
                last?.let {lost=lost-it.id}
                checked=false
                val one=last
                if (one!=null && repair==null && added>0) {
                    if (openAfter && added==1) model.ui.openImport=one.id
                    else if(!mount && !fromFolder) model.ui.shelf(3)
                }
                model.notify(when {
                    added==0 -> lastError.ifBlank {"没有找到可导入的作品"}
                    failed>0 -> "成功 $added 本，跳过 $failed 项 · $lastError"
                    repair!=null -> "已重新关联，原阅读进度已保留"
                    mount -> "已挂载 $added 本，原文件只读"
                    added>1 || one==null -> "已导入 $added 本作品"
                    model.privacy.options.redactNotices -> "已导入作品 · ${one.count} 页"
                    else -> "已导入《${one.title}》 · ${one.count} 页"
                })
            } catch(_:CancellationException) {
                model.reload()
                model.notify(if(added>0) "已中止，保留已导入的 $added 本" else "已取消导入")
            } catch(_:OutOfMemoryError) {
                model.images.clear();model.reload();model.notify("图片过大，请缩小后重试")
            } catch(e:Exception) {
                model.reload();model.notify(e.explain("导入失败，请检查存储空间"))
            } finally {status.value=null}
        }
    }

    fun review() {
        model.operation("正在检查本机副本与外部文件",{
            val broken=mutableSetOf<String>()
            val changes=mutableListOf<Book>()
            for(book in db.books().filter {it.fileBook}) {
                currentCoroutineContext().ensureActive()
                try {changes+=library.check(book)}
                catch(e:CancellationException){throw e}
                catch(_:Exception){broken+=book.id}
            }
            db.saveAll(changes)
            db.books() to broken
        }) {(books,broken)->
            lost=broken
            checked=true
            model.images.clear()
            model.booksAfterFiles(books)
            model.notify(if(lost.isEmpty()) "文件可用，已更新索引" else "有 ${lost.size} 本需要重新关联")
        }
    }
}
