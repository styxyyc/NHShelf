package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import java.io.InputStream

internal object ImageDecoder {
    data class Size(val width: Int, val height: Int)

    fun bounds(input: InputStream): Size {
        val opts = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeStream(input, null, opts)
        val w = opts.outWidth
        val h = opts.outHeight
        if (w <= 0 || h <= 0) problem("图片损坏或当前系统不支持该格式")
        if (w > 48000 || h > 48000 || w.toLong() * h > 120_000_000)
            problem("图片尺寸过大，请先缩小图片")
        return Size(w, h)
    }

    fun decode(input: InputStream, dimensions: Size, longEdge: Int): Bitmap {
        val (w, h) = dimensions
        // Keep space for the current spread, both neighbors and the rest of the UI.
        val pixels = minOf(5_000_000L, Runtime.getRuntime().maxMemory() / 40)
        var sample = 1
        while ((w.toLong() * h / (sample * sample) > pixels) ||
            maxOf(w, h) / sample > longEdge * 1.65f) sample *= 2
        val opts = BitmapFactory.Options().apply { inSampleSize = sample }
        return BitmapFactory.decodeStream(input, null, opts) ?: problem("无法解码这张图片")
    }
}

internal enum class Artwork(val edge: Int) {
    Cover(520), Hero(1080), Preview(368), Strip(156), Reader(3000)
}

internal class Images(private val library: Library, private val catalog: Catalog,private val offline:OfflineStore) {
    private val budget = minOf(64L * ComicArchive.MIB, Runtime.getRuntime().maxMemory() / 5).toInt()
    private fun bitmapCache(bytes:Int) = object : LruCache<String, Bitmap>(bytes) {
        override fun sizeOf(key: String, value: Bitmap) = value.allocationByteCount
    }
    private val covers=bitmapCache(budget/4)
    private val cache=bitmapCache(budget-budget/4)
    private val speculative=Semaphore(2)
    private val decoders = Semaphore(2)
    private val previews = Semaphore(3)
    private val readerPages = Semaphore(3)
    private val warming = Semaphore(2)
    private val readers=java.util.concurrent.ConcurrentHashMap<String,ReaderSession>()

    fun beginReading(id:String):ReaderSession = ReaderSession(id).also { readers[id]=it }

    fun endReading(session:ReaderSession) {
        synchronized(cache) {
            session.closed=true
            readers.remove(session.bookId,session)
            cache.snapshot().keys.filter { it.startsWith(session.prefix) }.forEach { cache.remove(it) }
        }
    }

    suspend fun discardPages(session:ReaderSession)=withContext(Dispatchers.IO) {
        session.closeArchive()
        catalog.media.release(session)
    }
    private val locks = List(257) { Mutex() }

    private val generation = java.util.concurrent.atomic.AtomicLong()

    fun resize(mb:Int) {
        val bytes=minOf(mb.coerceIn(8,96)*ComicArchive.MIB,(Runtime.getRuntime().maxMemory()/5).toInt())
        covers.resize(bytes/4)
        cache.resize(bytes-bytes/4)
    }
    val usage get()=cache.size()+covers.size()
    val limit get()=cache.maxSize()+covers.maxSize()

    fun clear() {
        synchronized(cache) {
            generation.incrementAndGet()
            library.samples.clear()
            cache.evictAll()
            covers.evictAll()
        }
    }

    // Keep a transfer slot available for visible pages even when two neighbors are warming.
    suspend fun warm(volume:Volume,order:List<Int>)=coroutineScope {
        order.forEachIndexed { rank,number ->
            launch(Dispatchers.IO) {
                warmPage(volume,number,rank==0)
            }
        }
    }

    suspend fun warmPage(volume:Volume,number:Int,decode:Boolean)=withContext(Dispatchers.IO) {
        warming.withPermit {
            val index=number-1
            try {
                if(decode && limit>=24*1024*1024) {
                    get(volume,index,Artwork.Reader)
                } else if(volume.book.online && catalog.keepsImages() &&
                    offline.page(volume.book.id,number,false)==null) {
                    val path=volume.pages.getOrNull(index)?.image ?: return@withPermit
                    val session=readers[volume.book.id]
                    readerPages.withPermit {
                        catalog.image(path,false,session=session) { file ->
                            file.inputStream().use(ImageDecoder::bounds)
                        }
                    }
                }
            } catch(e:CancellationException) { throw e }
            catch(_:Exception) { /* A visible page retries on demand. */ }
        }
    }

    private fun coverKey(book:Book)="${book.id}:${book.cover}"
    fun peekCover(book:Book):Bitmap?=if(book.online) covers.get(coverKey(book)) else null

    suspend fun warmCovers(books:List<Book>,hero:Boolean=false,stillNeeded:()->Boolean={true})=coroutineScope {
        if(!catalog.keepsImages() || covers.maxSize()<4*1024*1024) return@coroutineScope
        val ticket=generation.get()
        for(book in books) {
            if(!book.online || (!hero && peekCover(book)!=null)) continue
            launch {
                speculative.withPermit {
                    if(!stillNeeded() || ticket!=generation.get() || !catalog.keepsImages()) return@withPermit
                    try { get(Volume(book),0,if(hero) Artwork.Hero else Artwork.Cover) }
                    catch(e:CancellationException) { throw e }
                    catch(_:Exception) { /* Visible tiles can retry normally. */ }
                }
            }
        }
    }

    suspend fun get(volume: Volume, index: Int, kind: Artwork): Bitmap = withContext(Dispatchers.IO) {
        val ticket = generation.get()
        val book = volume.book
        val remote = volume.pages.getOrNull(index)
        val isPoster = kind == Artwork.Hero || kind == Artwork.Cover
        val local=if(book.online) offline.page(book.id,index+1,isPoster) else null
        val path = when {
            local!=null -> local.name
            !book.online -> ""
            isPoster -> book.cover
            kind == Artwork.Reader -> remote?.image
            else -> remote?.thumb
        } ?: problem("此页没有预览图")
        val cover=kind==Artwork.Cover && book.online && local==null
        val session=if(isPoster) null else readers[book.id]
        val key = if(cover) coverKey(book) else session?.prefix.orEmpty()+"${book.id}:$index:$kind:$path"
        val target=if(cover) covers else cache
        target.get(key)?.let { return@withContext it }
        val lock = locks[(key.hashCode() and Int.MAX_VALUE) % locks.size]
        lock.withLock {
            target.get(key)?.let { return@withLock it }
            val bitmap = try {
                if (book.sample) decoders.withPermit { library.samples.bitmap(book.id,index,kind.edge) }
                else if(local!=null) decoders.withPermit {
                    val size=local.inputStream().use(ImageDecoder::bounds)
                    local.inputStream().use {ImageDecoder.decode(it,size,kind.edge)}
                } else if (book.online) {
                    suspend fun loadRemote()=catalog.image(path,kind!=Artwork.Reader,cover=cover,session=session) { file ->
                            decoders.withPermit {
                                val size = file.inputStream().use(ImageDecoder::bounds)
                                file.inputStream().use { ImageDecoder.decode(it, size, kind.edge) }
                            }
                    }
                    if(cover) loadRemote()
                    else (if(kind==Artwork.Reader) readerPages else previews).withPermit { loadRemote() }
                } else {
                    decoders.withPermit {
                        val job=currentCoroutineContext()
                        library.page(book.id,index,session) { input ->
                            val size=ImageDecoder.bounds(input)
                            job.ensureActive()
                            if (input is java.io.ByteArrayInputStream) {
                                input.reset()
                                ImageDecoder.decode(input,size,kind.edge)
                            } else library.page(book.id,index) { ImageDecoder.decode(it,size,kind.edge) }
                        }
                    }
                }
            } catch (_: OutOfMemoryError) {
                clear()
                problem("内存不足，请关闭其他应用后重试")
            }
            currentCoroutineContext().ensureActive()
            synchronized(cache) {
                if (session?.closed!=true && ticket == generation.get()) target.put(key, bitmap)
            }
            bitmap
        }
    }
}
