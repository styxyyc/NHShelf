package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.LruCache
import kotlinx.coroutines.Dispatchers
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
    private val cache = object : LruCache<String, Bitmap>(budget) {
        override fun sizeOf(key: String, value: Bitmap) = value.allocationByteCount
    }
    private val decoders = Semaphore(2)
    private val previews = Semaphore(3)
    private val readerPages = Semaphore(2)
    private val locks = List(37) { Mutex() }

    private val generation = java.util.concurrent.atomic.AtomicLong()

    fun resize(mb:Int) {
        cache.resize(minOf(mb.coerceIn(8,96)*ComicArchive.MIB,(Runtime.getRuntime().maxMemory()/5).toInt()))
    }
    val usage get()=cache.size()
    val limit get()=cache.maxSize()

    fun clear() {
        synchronized(cache) {
            generation.incrementAndGet()
            library.samples.clear()
            cache.evictAll()
        }
    }

    // Only decode the nearest page. More distant pages stay compressed on disk.
    suspend fun warm(volume:Volume,order:List<Int>)=withContext(Dispatchers.IO) {
        for((rank,number) in order.withIndex()) {
            currentCoroutineContext().ensureActive()
            val index=number-1
            try {
                if(rank==0) {
                    if(limit>=24*1024*1024) {
                        get(volume,index,Artwork.Reader)
                        continue
                    }
                }
                if(!volume.book.online || !catalog.keepsImages()) break
                if(offline.page(volume.book.id,number,false)!=null) continue
                val path=volume.pages.getOrNull(index)?.image ?: continue
                readerPages.withPermit {
                    catalog.image(path,false) { file -> file.inputStream().use(ImageDecoder::bounds) }
                }
            } catch(e:kotlinx.coroutines.CancellationException) { throw e }
            catch(_:Exception) { break }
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
        val key = "${book.id}:$index:$kind:$path"
        cache.get(key)?.let { return@withContext it }
        val lock = locks[(key.hashCode() and Int.MAX_VALUE) % locks.size]
        lock.withLock {
            cache.get(key)?.let { return@withLock it }
            val bitmap = try {
                if (book.sample) decoders.withPermit { library.samples.bitmap(book.id,index,kind.edge) }
                else if(local!=null) decoders.withPermit {
                    val size=local.inputStream().use(ImageDecoder::bounds)
                    local.inputStream().use {ImageDecoder.decode(it,size,kind.edge)}
                } else if (book.online) {
                    (if(kind==Artwork.Reader) readerPages else previews).withPermit {
                        catalog.image(path, kind != Artwork.Reader) { file ->
                            decoders.withPermit {
                                val size = file.inputStream().use(ImageDecoder::bounds)
                                file.inputStream().use { ImageDecoder.decode(it, size, kind.edge) }
                            }
                        }
                    }
                } else {
                    decoders.withPermit {
                        val size = library.page(book.id, index, ImageDecoder::bounds)
                        currentCoroutineContext().ensureActive()
                        library.page(book.id, index) { ImageDecoder.decode(it, size, kind.edge) }
                    }
                }
            } catch (_: OutOfMemoryError) {
                clear()
                problem("内存不足，请关闭其他应用后重试")
            }
            currentCoroutineContext().ensureActive()
            synchronized(cache) {
                if (ticket == generation.get()) cache.put(key, bitmap)
            }
            bitmap
        }
    }
}
