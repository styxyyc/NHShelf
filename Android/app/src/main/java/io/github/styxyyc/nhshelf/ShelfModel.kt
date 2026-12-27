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

internal class ShelfModel(app: Application) : AndroidViewModel(app) {
    private val database = ShelfDatabase(app)
    private val library = Library(app)
    private val catalog = Catalog(app.cacheDir)
    val images = Images(library, catalog)
    val privacy = Privacy(app)
    val visibleBooks: List<Book>
        get() = if (!privacy.options.privateMode) books.orEmpty() else
            books.orEmpty().filterNot { it.online }.map { it.copy(page = 0, opened = 0) }
    var displaySession by mutableIntStateOf(0)
        private set

    fun setPrivacy(options: PrivacyOptions) {
        val changed = options.privateMode != privacy.options.privateMode
        privacy.preferences(options)
        if (changed) {
            clearSearch()
            images.clear()
            loaded = null
            displaySession++
        }
    }
    private val writer = Dispatchers.IO.limitedParallelism(1)
    private val channel = Channel<String>(Channel.BUFFERED)
    val notices = channel.receiveAsFlow()
    var books by mutableStateOf<List<Book>?>(null)
        private set
    var loadError by mutableStateOf<String?>(null)
        private set

    val importing = MutableStateFlow<ImportStatus?>(null)
    private var importJob: Job? = null
    var guest by mutableStateOf(false)
        private set
    var listing by mutableStateOf<Listing?>(null)
        private set
    var searching by mutableStateOf(false)
        private set
    var searchError by mutableStateOf<String?>(null)
        private set
    var searchTerm by mutableStateOf("")
        private set
    var requestedPage = 1
        private set
    private var searchJob: Job? = null
    private var loaded: Volume? = null

    init { reload() }

    fun notify(message: String) { channel.trySend(message) }

    fun reload() {
        loadError = null
        viewModelScope.launch {
            try {
                books = withContext(writer) { database.books().also(library::cleanup) }
            } catch (_: Exception) {
                loadError = "书库暂时无法打开，请检查手机存储空间"
            }
        }
    }

    fun importFile(uri: Uri?) {
        if (uri == null) {
            notify("已取消导入")
            return
        }
        if (importJob?.isActive == true || books == null) return
        importing.value = ImportStatus("正在打开文件")
        importJob = viewModelScope.launch {
            try {
                val book = withContext(writer) {
                    val newBook = library.import(uri) { importing.value = it }
                    try {
                        database.add(newBook)
                        newBook
                    } catch (e: Exception) {
                        library.discard(newBook.id)
                        throw e
                    }
                }
                books = listOf(book) + books.orEmpty()
                notify(if (privacy.options.redactNotices) "已导入作品 · ${book.count} 页"
                    else "已导入《${book.title}》 · ${book.count} 页")
            } catch (_: CancellationException) {
                // The file might have been committed immediately before cancellation.
                val previous = books.orEmpty().map { it.id }.toSet()
                val committed = withContext(kotlinx.coroutines.NonCancellable + writer) {
                    runCatching { database.books() }.getOrNull()
                }
                if (committed != null) books = committed
                notify(if (committed?.any { it.id !in previous } == true) "文件已导入" else "已取消导入")
            } catch (_: OutOfMemoryError) {
                images.clear()
                notify("图片过大，内存不足，无法导入")
            } catch (e: Exception) {
                notify(e.explain("导入失败，请确认文件是完整、未加密的 CBZ 或 ZIP"))
            } finally {
                importing.value = null
            }
        }
    }

    fun cancelImport() { importJob?.cancel() }

    fun record(book: Book, page: Int) {
        if (privacy.options.skipHistory || privacy.privateReader || privacy.locked) return
        val value = book.copy(page = page.coerceIn(1, book.count), opened = System.currentTimeMillis())
        val previous = books.orEmpty()
        books = if (previous.any { it.id == value.id })
            previous.map { if (it.id == value.id) value else it }
        else listOf(value) + previous
        viewModelScope.launch(writer) {
            try {
                database.mark(value)
            } catch (_: Exception) {
                notify("进度暂未保存，请检查手机存储空间")
            }
        }
    }

    fun remove(book: Book, done: () -> Unit) {
        viewModelScope.launch {
            try {
                withContext(writer) {
                    database.remove(book.id)
                    if (!book.online) library.discard(book.id)
                }
                books = books.orEmpty().filterNot { it.id == book.id }
                done()
                notify(if (book.online) "已清除阅读记录" else "已从书架移除，原文件已保留")
            } catch (_: Exception) {
                notify("移除失败，请稍后重试")
            }
        }
    }

    fun enableGuest() { guest = true }

    fun search(query: String, page: Int = 1) {
        if (!guest) return
        searchJob?.cancel()
        requestedPage = page
        searchTerm = query.trim().take(512)
        searching = true
        searchError = null
        listing = null
        searchJob = viewModelScope.launch {
            try {
                listing = catalog.listing(searchTerm, page)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                searchError = e.explain("无法加载在线目录，请检查网络后重试")
            } finally {
                if (coroutineContext[Job]?.isActive == true) searching = false
            }
        }
    }

    fun clearSearch() {
        searchJob?.cancel()
        searchTerm = ""
        listing = null
        searching = false
        searchError = null
    }

    suspend fun volume(id: String): Volume {
        val saved = visibleBooks.firstOrNull { it.id == id }
        if (!id.startsWith("site-")) return Volume(saved ?: problem("在本机找不到这本书"))
        if (!guest) problem("请先进入在线目录")
        val result = loaded?.takeIf { it.book.id == id }
            ?: catalog.detail(id.removePrefix("site-").toInt()).also { loaded = it }
        return result.copy(book = result.book.copy(
            page = minOf(saved?.page ?: 0, result.book.count),
            opened = saved?.opened ?: 0
        ))
    }
}
