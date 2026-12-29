package io.github.styxyyc.nhshelf

import android.app.Application
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal class ShelfModel(val app: Application) : AndroidViewModel(app) {
    val accounts=Accounts(app)
    val profile=accounts.current
    val demo = accounts.demo
    val space=ShelfSpace(app,profile?.id,demo)
    val database = ShelfDatabase(app,space.database)
    val library = Library(app,space.files,space.cache)
    val prefs = app.getSharedPreferences(space.settings, android.content.Context.MODE_PRIVATE)
    val tasks = Operations(this)
    val vault = Vault(this)
    val privacy = Privacy(app)
    val ui = NavigationState(this)
    val signedIn get() = profile!=null && !privacy.options.privateMode
    private val connectivity=app.getSystemService(android.net.ConnectivityManager::class.java)
    fun canWarmBrowse() = !privacy.options.privateMode && !connectivity.isActiveNetworkMetered && catalog.keepsImages() &&
        connectivity.restrictBackgroundStatus != android.net.ConnectivityManager.RESTRICT_BACKGROUND_STATUS_ENABLED
    private val displayPrefs=app.getSharedPreferences("display",android.content.Context.MODE_PRIVATE)
    var coverColumns by mutableIntStateOf(displayPrefs.getInt("columns",2).coerceIn(2,4))
        private set
    fun changeColumns(count:Int) {
        require(count in 2..4)
        coverColumns=count
        displayPrefs.edit().putInt("columns",count).apply()
    }
    val netPrefs=app.getSharedPreferences("network",android.content.Context.MODE_PRIVATE)
    private val network=SiteNetwork({netPrefs.getBoolean("smart",true)},{
        if(profile==null && !demo && !privacy.options.privateMode) netPrefs.getString("mirror",null) else null
    },line={netPrefs.getInt("line",0)})
    fun resetNetwork() { network.reset(); catalog.forget() }
    val catalog = Catalog(space.cache,network=network,
        retainMedia={ !demo && !privacy.privateReader && !privacy.options.skipHistory && netPrefs.getString("mirror",null)==null },
        connected={connectivity.activeNetwork!=null}) {
        if(signedIn) accounts.access(checkNotNull(profile)) else null
    }
    val offline=OfflineStore(java.io.File(space.files,"downloads"))
    val images = Images(library, catalog,offline)
    val downloads = Downloads(this)
    val favorites = SiteFavorites(this)
    val visibleBooks: List<Book>
        get() = if (!privacy.options.privateMode) books.orEmpty() else
            books.orEmpty().filterNot { it.online }.map { it.copy(page = 0, opened = 0, notes = it.notes.forPrivateMode()) }
    var displaySession by mutableIntStateOf(0)
        private set

    fun setPrivacy(options: PrivacyOptions) {
        val changed = options.privateMode != privacy.options.privateMode
        privacy.preferences(options)
        if (changed) {
            online.clear()
            catalog.forget()
            images.clear()
            loaded = null
            displaySession++
        }
    }
    val writer = Dispatchers.IO.limitedParallelism(1)
    private val channel = Channel<String>(Channel.BUFFERED)
    val notices = channel.receiveAsFlow()
    var books by mutableStateOf<List<Book>?>(null)
        private set
    var loadError by mutableStateOf<String?>(null)
        private set

    val importing = MutableStateFlow<ImportStatus?>(null)
    val files = BookFiles(this)
    val lan = LanSync(this)
    val guest get() = !demo
    val online = Online(this)
    private var lastNetwork=connectivity.activeNetwork
    private val changes=object:android.net.ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network:android.net.Network) = changed()
        override fun onLost(network:android.net.Network) = changed()
        private fun changed() {
            viewModelScope.launch {
                val current=connectivity.activeNetwork
                if(current==lastNetwork) return@launch
                lastNetwork=current
                resetNetwork()
                if (current!=null) lan.schedule()
                if(current!=null && !demo && guest && !privacy.options.privateMode &&
                    (online.error!=null || online.listing?.cached==true || online.loading) &&
                    online.feed==Feed.Latest) online.retry()
            }
        }
    }
    init { connectivity.registerDefaultNetworkCallback(changes) }
    override fun onCleared() {
        connectivity.unregisterNetworkCallback(changes)
        super.onCleared()
    }
    private var loaded: Volume? = null

    init {
        images.resize(value("cacheMb",8..96,48))
        downloads.initialize()
        reload()
    }

    fun notify(message: String) { channel.trySend(message) }

    fun reload() {
        loadError = null
        viewModelScope.launch {
            try {
                books = withContext(writer) {
                    if(!BuildConfig.DEBUG && profile==null) migrateLocalBooks()
                    val existing = database.books()
                    val rows = if (demo && existing.isEmpty() && preference("seed")!="1") {
                        database.saveAll(DemoCatalog.initial(System.currentTimeMillis()))
                        store("seed","1")
                        database.books()
                    } else existing
                    rows.also(library::cleanup)
                }
                lan.schedule()
            } catch (_: Exception) {
                loadError = "书库暂时无法打开，请检查手机存储空间"
            }
        }
    }

    // Only recover real imports. Never overwrite guest books or remove the original files.
    private fun migrateLocalBooks() {
        if(prefs.getBoolean("importsRecovered",false)) return
        val old=ShelfSpace(app,null,true)
        if(app.getDatabasePath(old.database).exists()) {
            val known=database.books().mapTo(hashSetOf()) { it.id }
            val imports=ShelfDatabase(app,old.database).use { it.books() }
                .filter { it.fileBook && it.id !in known }
            var complete=true
            for(book in imports) {
                try {
                    if(!book.mounted) {
                        val source=java.io.File(old.files,"archives/${book.id}.cbz")
                        val dest=library.archive(book.id)
                        if(!source.isFile) continue
                        dest.parentFile?.mkdirs()
                        val tmp=java.io.File.createTempFile("recover-",".part",dest.parentFile)
                        try {
                            source.copyTo(tmp,overwrite=true)
                            check(tmp.length()==source.length() && tmp.renameTo(dest))
                        } finally { tmp.delete() }
                    }
                    database.saveAll(listOf(book))
                } catch(_:Exception) { complete=false }
            }
            if(!complete) {
                notify("部分旧书未能恢复，原文件已保留")
                return
            }
        }
        prefs.edit().putBoolean("importsRecovered",true).apply()
    }

    fun cancelImport() { files.job?.cancel() }

    fun booksAfterFiles(value:List<Book>) { books=value }

    fun replaceBooks(value: List<Book>) {
        library.mounts.track(value)
        images.clear()
        loaded = null
        books = value
        displaySession++
    }

    private val partialTime = mutableMapOf<String,Long>()
    fun addReadingTime(id: String, millis: Long) {
        if (privacy.options.skipHistory || millis <= 0) return
        val book = books.orEmpty().find { it.id == id } ?: return
        val accumulated = (partialTime[id] ?: 0L) + millis
        partialTime[id] = accumulated % 1000
        if (accumulated < 1000 || book.page == 0) return
        update(book) { it.visit(it.page,it.opened,seconds = accumulated / 1000,offset = it.notes.offset) }
    }

    fun record(book: Book, page: Int, offset: Float = 0f, seconds: Long = 0L) {
        if (privacy.options.skipHistory || privacy.privateReader || privacy.locked) return
        val previous = books.orEmpty().firstOrNull { it.id == book.id }
        val source = if (previous == null) book else book.copy(notes = previous.notes, page = previous.page)
        saveBooks(listOf(source.visit(page, System.currentTimeMillis(), seconds = seconds, offset = offset)))
    }

    fun update(book: Book, transform: (Book) -> Book) {
        val current = books.orEmpty().firstOrNull { it.id == book.id } ?: book
        saveBooks(listOf(transform(current)))
    }

    fun saveBooks(values: List<Book>) {
        if (values.isEmpty()) return
        if (privacy.options.privateMode && values.any { it.online }) {
            notify("请先退出隐私模式再保存在线作品")
            return
        }
        if (values.any { it.online }) lan.schedule(15000)
        showSaved(values)
        viewModelScope.launch(writer) {
            try { database.saveAll(values) }
            catch (_: Exception) {
                notify("暂未保存，请检查手机存储空间")
                withContext(Dispatchers.Main) { reload() }
            }
        }
    }

    private fun showSaved(values:List<Book>) {
        val byId=values.associateBy { it.id }
        val old=books.orEmpty()
        val ids=old.mapTo(mutableSetOf()) { it.id }
        books=values.filterNot { it.id in ids } + old.map { byId[it.id] ?: it }
    }

    // Acknowledge the remote baseline only after the same serialized SQLite write as local edits.
    suspend fun saveSynced(values:List<Book>) {
        showSaved(values)
        try { withContext(writer) { database.saveAll(values) } }
        catch (e:Exception) { reload(); throw e }
    }

    fun remove(book: Book, done: () -> Unit) {
        if (!book.fileBook && book.page>0) {
            update(book) { it.copy(page=0,opened=0,notes=it.notes.cleanHistory()) }
            notify("已清除阅读记录，书签与收藏保留")
            done()
            return
        }
        viewModelScope.launch {
            try {
                withContext(writer) {
                    database.remove(book.id)
                    if (book.fileBook) library.discard(book.id)
                }
                books = books.orEmpty().filterNot { it.id == book.id }
                done()
                notify(if (book.online) "已清除阅读记录" else "已从书架移除，原文件已保留")
            } catch (_: Exception) {
                notify("移除失败，请稍后重试")
            }
        }
    }

    fun restart() {
        app.startActivity(android.content.Intent(app,MainActivity::class.java).addFlags(
            android.content.Intent.FLAG_ACTIVITY_NEW_TASK or android.content.Intent.FLAG_ACTIVITY_CLEAR_TASK))
    }

    suspend fun volume(id: String): Volume {
        val saved = visibleBooks.firstOrNull { it.id == id }
        if (id.startsWith("demo-")) {
            val item = DemoCatalog.card(id) ?: problem("演示作品不存在")
            return Volume(saved ?: item, related = DemoCatalog.all.filterNot { it.id == id }.take(6))
        }
        if (!id.startsWith("site-")) return Volume(saved ?: problem("在本机找不到这本书"))
        if (!guest) problem("请切换到访客书库")
        val stored = if(signedIn && downloads.coverage[id]?.saved?.isNotEmpty()==true)
            withContext(Dispatchers.IO) {offline.load(id)} else null
        val result = stored ?: loaded?.takeIf { it.book.id == id }
            ?: catalog.detail(id.removePrefix("site-").toInt()).also { loaded = it }
        return result.copy(book = result.book.copy(
            notes = saved?.notes ?: Notes(),
            page = minOf(saved?.page ?: 0, result.book.count),
            opened = saved?.opened ?: 0
        ))
    }
}
