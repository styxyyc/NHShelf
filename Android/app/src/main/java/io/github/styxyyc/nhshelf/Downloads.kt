package io.github.styxyyc.nhshelf

import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.SystemClock
import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*

internal class Downloads(private val model:ShelfModel) {
    private val store get()=model.offline
    private val connectivity=model.app.getSystemService(ConnectivityManager::class.java)
    var queue by mutableStateOf(Transfer.decode(model.preference("transfers","[]")))
        private set
    var coverage by mutableStateOf<Map<String,Coverage>>(emptyMap())
        private set
    var wifi by mutableStateOf(model.preference("wifi","1")!="0")
        private set
    var running by mutableStateOf("")
        private set
    var status by mutableStateOf("")
        private set
    var blocked by mutableStateOf("")
        private set
    private var worker:Job?=null
    private var ready=false
    private var foreground=false
    private var allowed=false
    private var lastWifi=0L
    private class WaitForWifi:Exception()

    fun initialize() {
        if(model.profile==null && !model.demo) return
        model.viewModelScope.launch {
            coverage=withContext(Dispatchers.IO) {store.reload()}
            ready=true
            pump()
        }
    }
    fun active(value:Boolean) {foreground=value;pump()}
    fun unlocked(value:Boolean) {allowed=value;pump()}

    private fun checkWifi(force:Boolean=false) {
        if(!wifi) return
        val now=SystemClock.elapsedRealtime()
        if(!force && now-lastWifi in 0..450) return
        if(connectivity.getNetworkCapabilities(connectivity.activeNetwork)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI)!=true)
            throw WaitForWifi()
        lastWifi=now
    }
    private fun publish(jobs:List<Transfer>) {
        queue=jobs
        model.store("transfers",Transfer.encode(jobs))
    }
    private fun update(id:String,edit:(Transfer)->Transfer) {publish(queue.map {if(it.id==id) edit(it) else it})}
    private fun updateCoverage(id:String) {
        val row=store.coverage(id)
        coverage=if(row.total>0) coverage+(id to row) else coverage-id
    }
    fun onlyWifi(value:Boolean) {
        wifi=value;model.store("wifi",if(wifi)"1" else "0");lastWifi=0
        if(value) worker?.cancel()
        pump()
    }
    fun enqueue(book:Book,from:Int=0) {
        if(!(model.demo && book.sample) && (!model.signedIn || !book.online)) {model.notify("请先连接站点账号");return}
        if(queue.any {it.id==book.id}) {model.notify("作品已在队列中");return}
        if(coverage[book.id]?.complete==true) {model.notify("整本已离线保存");return}
        val previous=model.books.orEmpty().firstOrNull {it.id==book.id}
        if(previous==null) model.saveBooks(listOf(book))
        publish(queue+Transfer(book.id,from.coerceIn(0,book.count)))
        model.notify("已加入下载队列")
        pump()
    }
    fun pause(id:String) {update(id){it.copy(paused=true,error="")};if(id==running) worker?.cancel();pump()}
    fun resume(id:String) {update(id){it.reload()};pump()}
    fun cancel(id:String) {publish(queue.filterNot {it.id==id});if(id==running) worker?.cancel();pump()}
    fun first(id:String) {
        val item=queue.find {it.id==id} ?: return
        publish(listOf(item.reload())+(queue-item))
        if(id!=running) worker?.cancel()
        pump()
    }
    fun pauseAll() {publish(queue.map {it.copy(paused=true,error="")});worker?.cancel()}
    fun resumeAll() {publish(queue.map {it.reload()});pump()}

    private fun pump() {
        val owner=model.profile
        if(!ready || !foreground || !allowed || !(model.demo || model.signedIn)) {worker?.cancel();return}
        if(worker!=null) return
        val task=queue.firstOrNull {it.runnable} ?: run {blocked="";return}
        worker=model.viewModelScope.launch(start=CoroutineStart.LAZY) {
            val id=task.id
            var started=false
            try {
                val sample=if(model.demo) DemoCatalog.card(id) else null
                if(sample==null && owner==null) problem("此书库中无法使用该下载任务")
                val wait=if(sample!=null) 0L else model.catalog.cooldown()
                if(wait>0) {
                    blocked="站点要求稍后再试 · ${wait/1000+1} 秒"
                    delay(minOf(wait,5000L));return@launch
                }
                if(sample==null) checkWifi(true)
                blocked=""
                running=id
                started=true
                status="正在确认权限"
                if(sample!=null) {
                    withContext(Dispatchers.IO) {
                        store.prepare(Volume(sample))
                        val job=currentCoroutineContext()
                        val saved=store.coverage(id).saved
                        for(n in maxOf(task.from,1)..sample.count) {
                            job.ensureActive()
                            if(n in saved) continue
                            withContext(Dispatchers.Main) {status="正在保存第 $n / ${sample.count} 页"}
                            model.library.samples.read(id,n-1) {store.save(id,n,it) {job.ensureActive()}}
                        }
                    }
                } else {
                    val source=AuthorizedSource(model.catalog,checkNotNull(owner).id)
                    withContext(Dispatchers.IO) {
                        task.perform(source,store,{checkWifi()}) {label->
                            if(isActive) model.viewModelScope.launch {
                                if(running==id) status=label
                            }
                        }
                    }
                }
                ensureActive()
                publish(queue.filterNot {it.id==id})
                model.notify("离线保存完成")
            } catch(e:CancellationException){throw e}
            catch(_:WaitForWifi) {
                blocked="正在等待 Wi-Fi 连接"
                running=""
                delay(2500)
            } catch(_:OutOfMemoryError) {
                model.images.clear()
                update(id){it.copy(error="内存不足，请稍后重试")}
            } catch(e:Exception) {
                update(id){it.copy(error=e.explain("下载中断，请检查网络后重试"))}
            } finally {
                withContext(NonCancellable+Dispatchers.Main.immediate) {
                    if(started) {
                        val row=withContext(Dispatchers.IO) {store.coverage(id)}
                        if(row.total>0) coverage=coverage+(id to row)
                        model.images.clear()
                    }
                    running=""
                    status=""
                    worker=null
                    if(model.viewModelScope.isActive) pump()
                }
            }
        }
        worker?.start()
    }

    fun inspect(book:Book) {
        if(active(book)) return
        model.operation("正在检查离线页面",{
            val job=currentCoroutineContext()
            store.check(book.id){job.ensureActive()}
        }) {row->
            updateCoverage(book.id)
            model.images.clear()
            model.notify(if(row.complete) "全部 ${row.total} 页校验通过" else "有 ${row.total-row.saved.size} 页需要补齐")
        }
    }
    fun remove(book:Book) {
        if(active(book)) return
        model.operation("正在移除离线文件",{store.remove(book.id)}) {
            updateCoverage(book.id)
            model.images.clear()
            model.notify("已移除离线文件，阅读记录保留")
        }
    }
    private fun active(book:Book):Boolean {
        val busy=book.id==running || queue.any {it.id==book.id}
        if(busy) model.notify("请先取消这本书的下载任务")
        return busy
    }
    fun export(book:Book,uri:Uri) {
        if(active(book)) return
        model.operation("正在导出 CBZ",{
            val job=currentCoroutineContext()
            val stream=model.app.contentResolver.openOutputStream(uri,"w") ?: problem("无法打开导出文件")
            stream.use {store.export(book.id,it){job.ensureActive()}}
        }) {model.notify("已导出完整 CBZ")}
    }
}
