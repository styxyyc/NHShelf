package io.github.styxyyc.nhshelf

import kotlinx.coroutines.*
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

internal data class Transfer(val id:String,val from:Int=0,val paused:Boolean=false,val error:String="") {
    init {
        require(DemoCatalog.card(id)!=null || (Regex("site-[1-9][0-9]{0,9}").matches(id) && id.substringAfter('-').toIntOrNull()!=null))
        require(from in 0..20000)
    }
    val runnable get()=!paused && error.isEmpty()
    val label get()=when {
        paused -> "已暂停"
        error.isNotEmpty() -> error
        from==0 -> "整本 · 等待中"
        else -> "第 $from 页起 · 等待中"
    }
    fun reload()=copy(paused=false,error="")
    companion object {
        fun encode(jobs:List<Transfer>)=JSONArray().also { a->
            jobs.forEach {t->a.put(JSONObject().put("id",t.id).put("from",t.from)
                .put("pause",t.paused).put("failed",t.error.isNotEmpty()))}
        }.toString()
        fun decode(text:String)=runCatching {
            val a=JSONArray(text)
            (0 until a.length()).map {n->
                val o=a.getJSONObject(n)
                Transfer(o.getString("id"),o.getInt("from"),o.optBoolean("pause"),if(o.optBoolean("failed"))"上次未完成，请重试" else "")
            }.distinctBy {it.id}
        }.getOrDefault(emptyList())
    }
}

internal interface DownloadSource {
    suspend fun verify()
    suspend fun volume(number:Int):Volume
    suspend fun archive(number:Int,destination:File,check:()->Unit,progress:(Long)->Unit)
    suspend fun image(page:RemotePage,save:(File)->Unit)
}

internal class AuthorizedSource(private val catalog:Catalog,private val owner:Long):DownloadSource {
    override suspend fun verify() {
        if(catalog.profile().id!=owner) problem("账号已变化，请重新连接")
    }
    override suspend fun volume(number:Int)=catalog.detail(number)
    override suspend fun archive(number:Int,destination:File,check:()->Unit,progress:(Long)->Unit) {
        catalog.download(number,destination,check,progress)
    }
    override suspend fun image(page:RemotePage,save:(File)->Unit) {
        catalog.image(page.image,false) {file->save(file)}
    }
}

internal suspend fun Transfer.perform(api:DownloadSource,store:OfflineStore,network:()->Unit,progress:(String)->Unit) {
    val job=currentCoroutineContext()
    fun check(){job.ensureActive();network()}
    check()
    api.verify()
    check()
    val number=id.substringAfter('-').toInt()
    val volume=api.volume(number)
    if(volume.book.id!=id || from>volume.book.count) problem("站点作品或页码已更改")
    val count=volume.book.count
    store.root.mkdirs()
    if(from==0) {
        if(count>ComicArchive.MAX_PAGES) problem("作品超过整本下载页数上限")
        val archive=File.createTempFile("archive-",".part",store.root)
        try {
            var reported=-1L
            check()
            api.archive(number,archive,::check) {bytes->
                if(bytes/ComicArchive.MIB>reported) {
                    reported=bytes/ComicArchive.MIB
                    progress("已下载 $reported MB")
                    ensureSpace(android.os.StatFs(store.root.absolutePath).availableBytes,0)
                }
            }
            check()
            progress("正在校验压缩包")
            ensureSpace(android.os.StatFs(store.root.absolutePath).availableBytes,archive.length())
            store.unpack(volume,archive,{job.ensureActive()}) {n->
                if(n==count || n%4==0) progress("正在入库 $n / $count")
            }
        } finally {archive.delete()}
    } else {
        check()
        store.prepare(volume)
        if (store.coverage(id).bytes > 0) store.check(id) { job.ensureActive() }
        val missing=(from..count).filter {store.page(id,it)==null}
        for((i,n) in missing.withIndex()) {
            check()
            progress("第 $n 页 · ${i+1} / ${missing.size}")
            api.image(volume.pages[n-1]) {file->
                check()
                file.inputStream().use {store.save(id,n,it,::check)}
            }
        }
    }
}
