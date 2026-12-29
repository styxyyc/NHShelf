package io.github.styxyyc.nhshelf

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import android.net.Uri
import android.os.StatFs
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import java.io.File
import java.io.FileOutputStream
import java.security.DigestInputStream
import java.security.MessageDigest

/** One row per local archive or visited gallery. All writes run on one IO dispatcher. */
internal class ShelfDatabase(context: Context, name: String = "shelf.db") : SQLiteOpenHelper(context, name, null, 2) {
    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("""
            CREATE TABLE books(
                id TEXT PRIMARY KEY NOT NULL, title TEXT NOT NULL, count INTEGER NOT NULL,
                subtitle TEXT NOT NULL, cover TEXT NOT NULL,
                page INTEGER NOT NULL CHECK(page BETWEEN 0 AND count),
                opened INTEGER NOT NULL, bytes INTEGER NOT NULL, added INTEGER NOT NULL,
                data TEXT NOT NULL DEFAULT '{}'
            )
        """.trimIndent())
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) {
        if (oldVersion < 2) db.execSQL("ALTER TABLE books ADD COLUMN data TEXT NOT NULL DEFAULT '{}'")
    }

    fun books(): List<Book> = readableDatabase.rawQuery(
        "SELECT id,title,count,subtitle,cover,page,opened,bytes,data FROM books ORDER BY added DESC", null
    ).use { cursor ->
        buildList {
            while (cursor.moveToNext()) {
                add(Records.attach(Book(cursor.getString(0), cursor.getString(1), cursor.getInt(2),
                    cursor.getString(3), cursor.getString(4), cursor.getInt(5),
                    cursor.getLong(6), cursor.getLong(7)), org.json.JSONObject(cursor.getString(8))))
            }
        }
    }

    private fun fields(book: Book) = ContentValues().apply {
        put("id", book.id)
        put("title", book.title)
        put("count", book.count)
        put("subtitle", book.subtitle)
        put("cover", book.cover)
        put("page", book.page)
        put("opened", book.opened)
        put("bytes", book.bytes)
        put("data", Records.attributes(book).toString())
    }

    fun add(book: Book) {
        writableDatabase.insertOrThrow("books", null, fields(book).apply { put("added", System.currentTimeMillis()) })
    }

    fun mark(book: Book) {
        if (writableDatabase.update("books", fields(book), "id=?", arrayOf(book.id)) == 0) add(book)
    }

    fun saveAll(books: List<Book>) {
        val db = writableDatabase
        db.beginTransaction()
        try {
            books.forEach(::mark)
            db.setTransactionSuccessful()
        } finally { db.endTransaction() }
    }

    fun remove(id: String) {
        writableDatabase.delete("books", "id=?", arrayOf(id))
    }
}

internal data class ImportStatus(val note: String, val progress: Float? = null)

internal class Library(private val context: Context, private val root: File = context.filesDir, cache: File = context.cacheDir) {
    val samples = SampleArt(context.assets)
    private val folder = File(root, "archives")
    val mounts = Mounts(context,File(cache,"mounted"))
    private val resolver = context.contentResolver
    private val indexes = android.util.LruCache<String, ComicArchive.Index>(6)
    private val keyFormat = Regex("local-[0-9a-f]{64}")

    fun archive(id: String): File {
        require(keyFormat.matches(id))
        return File(folder, "$id.cbz")
    }

    fun cleanup(books: List<Book>) {
        mounts.track(books)
        mounts.clear()
        val owned = books.mapTo(hashSetOf()) { it.id }
        folder.listFiles()?.forEach { file ->
            if (file.name.endsWith(".part") || (file.extension == "cbz" &&
                    keyFormat.matches(file.nameWithoutExtension) && file.nameWithoutExtension !in owned))
                file.delete()
        }
        context.cacheDir.listFiles()?.filter { it.name.startsWith("media-") && it.extension == "tmp" }
            ?.forEach { it.delete() }
    }

    fun discard(id: String) {
        indexes.remove(id)
        if(id.startsWith("mount-")) mounts.forget(id) else archive(id).delete()
    }

    fun <T> page(id:String, index:Int, decode:(java.io.InputStream)->T):T = page(id,index,null,decode)

    fun <T> page(id:String,index:Int,session:ReaderSession?,decode:(java.io.InputStream)->T):T {
        if (id.startsWith("demo-")) return samples.read(id,index,decode)
        fun from(file:File):T {
            val directory=indexes.get(id) ?: ComicArchive.scan(file).also {indexes.put(id,it)}
            val entry=directory.names.getOrNull(index) ?: problem("未找到这一页，请刷新文件")
            // Only content-addressed copies can outlive a single file grant.
            if (session!=null && id.startsWith("local-") && session.bookId==id && CorePage.available) {
                session.localPage(file,directory.ordinals[index],entry)?.let { return it.inputStream().use(decode) }
            }
            return ComicArchive.page(file,entry,decode)
        }
        if(id.startsWith("mount-")) return mounts.use(id,block=::from)
        val file=archive(id)
        if(!file.isFile) problem("本机副本丢失，请到文件管理重新关联原文件")
        return from(file)
    }

    private suspend fun inspect(file:File, notify:(ImportStatus)->Unit):ComicArchive.Index {
        val job=currentCoroutineContext()
        return inspectNow(file,notify) {job.ensureActive()}
    }

    private fun inspectNow(file:File,notify:(ImportStatus)->Unit,check:()->Unit):ComicArchive.Index {
        notify(ImportStatus("正在检查图片"))
        val index=ComicArchive.scan(file,{ImageDecoder.bounds(it)},check) { n,total->
            if(n==total || n%8==0) notify(ImportStatus("正在检查第 $n / $total 页",n.toFloat()/total))
        }
        val size=ComicArchive.page(file,index.names.first(),ImageDecoder::bounds)
        ComicArchive.page(file,index.names.first()) {ImageDecoder.decode(it,size,288).recycle()}
        check()
        return index
    }

    fun storage():Long=folder.listFiles()?.filter {it.extension=="cbz"}?.sumOf {it.length()} ?: 0L

    suspend fun mount(item:Incoming,old:Book?,notify:(ImportStatus)->Unit):Book {
        if(!item.archive) problem("只读挂载支持 CBZ 和 ZIP")
        val id=old?.id ?: "mount-"+sha256(item.uri.toString().toByteArray())
        val job=currentCoroutineContext()
        return mounts.use(id,item.uri,{job.ensureActive()}) {file->
            val index=inspectNow(file,notify) {job.ensureActive()}
            val result=comicBook(id,item.name,file.length(),index,item.uri.toString())
            indexes.put(id,index)
            result.keepReading(old)
        }
    }

    suspend fun check(book:Book):Book {
        if(book.mounted) return mount(resolver.describe(Uri.parse(book.info.source)),book) {}
        val file=archive(book.id)
        if(file.length()!=book.bytes) problem("副本大小有变化")
        val index=inspect(file) {}
        indexes.put(book.id,index)
        val updated=comicBook(book.id,book.title+".cbz",file.length(),index)
        return updated.keepReading(book)
    }

    // An original must match the entire archive digest before it can repair an imported copy.
    suspend fun import(item:Incoming?,photos:List<Incoming> = emptyList(),repair:Book?=null,imageTitle:String="",
                       notify:(ImportStatus)->Unit):Book {
        val job=currentCoroutineContext()
        if(item!=null && !item.archive) problem("请选择 .cbz 或 .zip 文件")
        val size=item?.size ?: photos.sumOf {it.size.coerceAtLeast(0)}
        if(size>ComicArchive.ARCHIVE) problem("文件不能超过 1 GB")
        folder.mkdirs()
        ensureSpace(StatFs(folder.absolutePath).availableBytes,size.coerceAtLeast(0))
        val partial=File.createTempFile("import-",".part",folder)
        try {
            val sha=MessageDigest.getInstance("SHA-256")
            val name=if(item==null) {
                resolver.writeImages(photos,partial,{job.ensureActive()},notify)
                val buffer=ByteArray(65536)
                DigestInputStream(partial.inputStream(),sha).use {while(it.read(buffer)!=-1) job.ensureActive()}
                if(imageTitle.isBlank()) photos.first().name else "$imageTitle.cbz"
            } else {
                val source=resolver.openInputStream(item.uri) ?: problem("无法打开文件，请确认文件已保存到手机")
                DigestInputStream(source,sha).use { input ->
                    FileOutputStream(partial).use { out ->
                        var next=0L
                        val written=copyBounded(input,out,ComicArchive.ARCHIVE) { bytes ->
                            job.ensureActive()
                            if(bytes>=next) {
                                next=bytes+2L*ComicArchive.MIB
                                ensureSpace(StatFs(folder.absolutePath).availableBytes,0)
                                notify(ImportStatus("正在复制文件",if(size>0) (bytes.toFloat()/size).coerceAtMost(1f) else null))
                            }
                        }
                        if(size>0 && written!=size) problem("文件读取不完整，请重新选择")
                        out.fd.sync()
                    }
                }
                item.name
            }
            val key="local-"+sha.digest().hex()
            if(repair!=null && repair.id!=key) problem("原文件与这本书不一致，未替换副本")
            val target=archive(key)
            if(target.exists() && repair==null) problem("这本书已在书架中，原有阅读进度已保留")
            val index=inspect(partial,notify)
            val book=comicBook(key,name,partial.length(),index).keepReading(repair)
            if(!partial.renameTo(target)) problem("无法保存本机副本，请检查可用空间")
            indexes.put(key,index)
            return book
        } finally {partial.delete()}
    }
}
