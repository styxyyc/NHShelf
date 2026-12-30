package io.github.styxyyc.nhshelf

import android.net.Uri
import androidx.compose.runtime.*
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.*
import java.io.File
import java.security.MessageDigest
import java.util.Date
import java.text.DateFormat
import org.json.JSONObject

internal class Vault(private val model: ShelfModel) {
    private val app get() = model.app
    private val library get() = model.library
    private val db get() = model.database
    private val prefs get() = model.prefs
    var plan by mutableStateOf<RestorePlan?>(null)
        private set
    var directory by mutableStateOf(prefs.getString("autoTree",null))
        private set
    var last by mutableStateOf(prefs.getString("lastCopy","").orEmpty())
        private set
    var choices by mutableStateOf<List<TreeFile>>(emptyList())
        private set
    private var restoreTree: FilesTree? = null
    private var pending: Job? = null
    var transferCode = ""
    private val keys = listOf("collections","reader","schemes","density","sort","shelfTab","presentation")

    private fun options() = JSONObject().also { out ->
        keys.forEach { key -> prefs.getString(key,null)?.let { out.put(key,it) } }
    }.toString()

    private fun status(text: String) {
        last = text
        prefs.edit().putString("lastCopy",text).apply()
    }

    private val exchange by lazy {
        val device = prefs.getString("exchangeDevice",null) ?: java.util.UUID.randomUUID().toString().also {
            prefs.edit().putString("exchangeDevice",it).apply()
        }
        ShelfExchange(model.profile?.let { "account-${it.id}" } ?: "guest",device)
    }
    val davSnapshot by lazy { DavSnapshot(checkNotNull(model.profile).id, exchange) }
    private val prior get() = prefs.getString("exchangeBase",null)

    fun export(uri: Uri?) {
        val code = transferCode
        transferCode = ""
        if (uri == null) return
        model.operation("正在导出备份", {
            val job = currentCoroutineContext()
            val books = db.books()
            val packet = if (CorePage.available) exchange.capture(books,prior) else null
            val out = app.contentResolver.openOutputStream(uri,"w") ?: problem("无法创建备份")
            out.use { Backup.export(it,books,code,options(), { job.ensureActive() },packet,library::archive) }
            if (packet!=null) prefs.edit().putString("exchangeBase",packet).apply()
        }) { model.notify("备份已导出") }
    }

    fun preview(uri: Uri?) {
        val code = transferCode
        transferCode = ""
        if (uri == null) return
        cancelPlan()
        model.operation("正在验证备份", {
            val job = currentCoroutineContext()
            val input = app.contentResolver.openInputStream(uri) ?: problem("无法打开备份")
            input.buffered().use {
                val packet = if (CorePage.available) Backup.openExchange(it,code) { job.ensureActive() } else null
                if (packet!=null) {
                    val (changes,base) = exchange.receive(db.books(),prior,packet)
                    RestorePlan(changes,emptyMap(),null,exchange=base)
                } else Backup.stage(it,app.cacheDir,code, { stream -> ImageDecoder.bounds(stream) }, { job.ensureActive() })
            }
        }) { plan = it }
    }

    fun cancelPlan() {
        val old = plan
        plan = null
        if (old != null) model.viewModelScope.launch(Dispatchers.IO) { old.close() }
    }

    fun restore(replace: Boolean) {
        val source = plan ?: return
        val original = model.books.orEmpty().associateBy { it.id }
        val accepted = source.books.filter { b ->
            (!b.sample || model.demo) && (!b.online || !model.demo) && (!b.mounted || b.id in original) && (replace || b.id !in original)
        }.map { b ->
            val before = original[b.id]
            b.copy(info = b.info.copy(source = before?.info?.source.orEmpty()),
                notes = b.notes.copy(siteOrder = before?.notes?.siteOrder ?: -1))
        }
        if (accepted.isEmpty()) { model.notify("没有需要合并的作品"); cancelPlan(); return }
        plan = null
        model.operation("正在合并备份", {
            val job = currentCoroutineContext()
            source.use {
                val placed = mutableListOf<File>()
                try {
                    for (book in accepted.filter { it.hasCopy }) {
                        job.ensureActive()
                        val dest = library.archive(book.id)
                        dest.parentFile!!.mkdirs()
                        if (dest.exists()) {
                            val digest = MessageDigest.getInstance("SHA-256")
                            dest.inputStream().use { input ->
                                val buffer = ByteArray(65536)
                                while (true) {
                                    val n = input.read(buffer)
                                    if (n < 0) break
                                    digest.update(buffer,0,n)
                                    job.ensureActive()
                                }
                            }
                            if ("local-${digest.digest().hex()}" != book.id)
                                problem("本机有损坏的副本，请先在文件管理中修复")
                        } else {
                            if (source.files[book.id]?.renameTo(dest) != true) problem("无法保存恢复的副本")
                            placed.add(dest)
                        }
                    }
                    job.ensureActive()
                    db.saveAll(accepted.asReversed())
                    source.exchange?.let { prefs.edit().putString("exchangeBase",it).apply() }
                } catch (e: Throwable) {
                    placed.forEach { it.delete() }
                    throw e
                }
                if (source.exchange==null && (replace || original.isEmpty())) {
                    val saved = runCatching { JSONObject(source.preferences) }.getOrNull()
                    if (saved != null) {
                        val editor = prefs.edit()
                        keys.filter { saved.has(it) }.forEach { editor.putString(it,saved.optString(it).take(50000)) }
                        editor.apply()
                    }
                }
            }
            db.books()
        }) {
            model.replaceBooks(it)
            model.notify("已恢复 ${accepted.size} 本，其他作品保留")
        }
    }

    fun enable(uri: Uri?) {
        if (uri == null) return
        runCatching { FilesTree(app,uri).persist(true) }.onFailure {
            model.notify("请选择允许读写的目录"); return
        }
        directory = uri.toString()
        prefs.edit().putString("autoTree",directory).apply()
        saveIncrement()
    }

    fun disable() {
        pending?.cancel()
        directory = null
        prefs.edit().remove("autoTree").apply()
        status("已停止，先前导出的备份仍在原目录中")
    }

    fun saveIncrement(automatic: Boolean = false) {
        val path = directory ?: return
        if (pending?.isActive == true || model.books == null || model.privacy.options.privateMode) return
        pending = model.viewModelScope.launch {
            try {
                if (!automatic) status("正在写入增量备份")
                withContext(model.writer) {
                    val task = currentCoroutineContext()
                    val books = db.books()
                    val packet = if (CorePage.available) exchange.capture(books,prior) else null
                    FilesTree(app,Uri.parse(path)).incremental(books,options(),library::archive,packet) { task.ensureActive() }
                    if (packet!=null) prefs.edit().putString("exchangeBase",packet).apply()
                }
                status("上次备份  " + DateFormat.getDateTimeInstance(DateFormat.SHORT,DateFormat.SHORT).format(Date()))
            } catch (e: CancellationException) { throw e }
            catch (e: Exception) { status(e.explain("增量备份失败，请检查目录权限和空间")) }
        }
    }

    fun browse(uri: Uri?) {
        if (uri == null) return
        val tree = FilesTree(app,uri)
        restoreTree = tree
        model.operation("正在读取快照", {
            tree.snapshots().ifEmpty { problem("没有找到 NHShelf 记录，请选择备份所在的目录") }
        }) { choices = it }
    }

    fun pick(file: TreeFile?) {
        choices = emptyList()
        if (file == null) return
        val tree = restoreTree ?: return
        cancelPlan()
        model.operation("正在检查增量备份", {
            val job = currentCoroutineContext()
            tree.preview(app.cacheDir,file) { job.ensureActive() }
        }) { plan = it }
    }
}
