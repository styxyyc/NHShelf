package io.github.styxyyc.nhshelf

import android.content.ContentValues
import android.content.Context
import android.database.sqlite.SQLiteDatabase
import android.database.sqlite.SQLiteOpenHelper
import android.net.Uri
import android.os.StatFs
import android.provider.OpenableColumns
import android.util.Xml
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import org.xmlpull.v1.XmlPullParser
import java.io.File
import java.io.FileOutputStream
import java.io.StringReader
import java.security.DigestInputStream
import java.security.MessageDigest

/** One row per local archive or visited gallery. All writes run on one IO dispatcher. */
internal class ShelfDatabase(context: Context) : SQLiteOpenHelper(context, "shelf.db", null, 1) {
    override fun onCreate(db: SQLiteDatabase) {
        db.execSQL("""
            CREATE TABLE books(
                id TEXT PRIMARY KEY NOT NULL, title TEXT NOT NULL, count INTEGER NOT NULL,
                subtitle TEXT NOT NULL, cover TEXT NOT NULL,
                page INTEGER NOT NULL CHECK(page BETWEEN 0 AND count),
                opened INTEGER NOT NULL, bytes INTEGER NOT NULL, added INTEGER NOT NULL
            )
        """.trimIndent())
    }

    override fun onUpgrade(db: SQLiteDatabase, oldVersion: Int, newVersion: Int) = Unit

    fun books(): List<Book> = readableDatabase.rawQuery(
        "SELECT id,title,count,subtitle,cover,page,opened,bytes FROM books ORDER BY added DESC", null
    ).use { cursor ->
        buildList {
            while (cursor.moveToNext()) {
                add(Book(cursor.getString(0), cursor.getString(1), cursor.getInt(2),
                    cursor.getString(3), cursor.getString(4), cursor.getInt(5),
                    cursor.getLong(6), cursor.getLong(7)))
            }
        }
    }

    fun add(book: Book) {
        writableDatabase.insertOrThrow("books", null, ContentValues().apply {
            put("id", book.id)
            put("title", book.title)
            put("count", book.count)
            put("subtitle", book.subtitle)
            put("cover", book.cover)
            put("page", book.page)
            put("opened", book.opened)
            put("bytes", book.bytes)
            put("added", System.currentTimeMillis())
        })
    }

    fun mark(book: Book) {
        val rows = writableDatabase.update("books", ContentValues().apply {
            put("page", book.page)
            put("opened", book.opened)
            if (book.online) {
                put("title", book.title)
                put("count", book.count)
                put("subtitle", book.subtitle)
                put("cover", book.cover)
            }
        }, "id=?", arrayOf(book.id))
        if (rows == 0 && book.online) add(book)
    }

    fun remove(id: String) {
        writableDatabase.delete("books", "id=?", arrayOf(id))
    }
}

internal data class ImportStatus(val note: String, val progress: Float? = null)

internal class Library(private val context: Context) {
    private val folder = File(context.filesDir, "archives")
    private val resolver = context.contentResolver
    private val indexes = android.util.LruCache<String, List<String>>(6)
    private val keyFormat = Regex("local-[0-9a-f]{64}")

    private fun archive(id: String): File {
        require(keyFormat.matches(id))
        return File(folder, "$id.cbz")
    }

    fun cleanup(books: List<Book>) {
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
        archive(id).delete()
    }

    fun <T> page(id: String, index: Int, decode: (java.io.InputStream) -> T): T {
        val file = archive(id)
        if (!file.isFile) problem("本机副本丢失，请移除作品后重新导入")
        val names = indexes.get(id) ?: ComicArchive.scan(file).names.also { indexes.put(id, it) }
        val entry = names.getOrNull(index) ?: problem("未找到这一页，请检查原文件")
        return ComicArchive.page(file, entry, decode)
    }

    suspend fun import(uri: Uri, notify: (ImportStatus) -> Unit): Book {
        val job = currentCoroutineContext()
        if (uri.scheme != "content") problem("请选择系统文件管理器中的文件")
        val columns = arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE)
        var name = "本机作品.cbz"
        var size = -1L
        resolver.query(uri, columns, null, null, null)?.use {
            if (it.moveToFirst()) {
                val column = it.getColumnIndex(columns[0])
                if (column >= 0) name = it.getString(column)?.takeIf(String::isNotBlank) ?: name
                val length = it.getColumnIndex(columns[1])
                if (length >= 0 && !it.isNull(length)) size = it.getLong(length)
            }
        }
        if (name.substringAfterLast('.', "").lowercase() !in setOf("cbz", "zip"))
            problem("请选择 .cbz 或 .zip 文件")
        if (size > ComicArchive.ARCHIVE) problem("压缩包不能超过 1 GB")
        folder.mkdirs()
        fun space(required: Long) {
            ensureSpace(StatFs(folder.absolutePath).availableBytes, required)
        }
        space(size.coerceAtLeast(0))
        val partial = File.createTempFile("import-", ".part", folder)
        try {
            val sha = MessageDigest.getInstance("SHA-256")
            val source = resolver.openInputStream(uri) ?: problem("无法打开文件，请确认文件已保存到手机")
            val copied = DigestInputStream(source, sha).use { input ->
                FileOutputStream(partial).use { out ->
                    var next = 0L
                    val written = copyBounded(input, out, ComicArchive.ARCHIVE) { bytes ->
                        job.ensureActive()
                        if (bytes >= next) {
                            next = bytes + 2L * ComicArchive.MIB
                            space(0)
                            notify(ImportStatus("正在复制文件", if (size > 0) (bytes.toFloat() / size).coerceAtMost(1f) else null))
                        }
                    }
                    out.fd.sync()
                    written
                }
            }
            if (size > 0 && copied != size) problem("文件读取不完整，请重新选择")
            val key = "local-" + sha.digest().joinToString("") { "%02x".format(it) }
            val target = archive(key)
            if (target.exists()) problem("这本书已在书架中，原有阅读进度已保留")
            notify(ImportStatus("正在检查图片"))
            val index = ComicArchive.scan(partial, { ImageDecoder.bounds(it) }, { job.ensureActive() }) { n, total ->
                if (n == total || n % 8 == 0) notify(ImportStatus("正在检查第 $n / $total 页", n.toFloat() / total))
            }
            // Decode a real thumbnail before committing the book, even for plausible but damaged headers.
            val sizeHint = ComicArchive.page(partial, index.names.first(), ImageDecoder::bounds)
            ComicArchive.page(partial, index.names.first()) { input ->
                ImageDecoder.decode(input, sizeHint, 288).recycle()
            }
            job.ensureActive()
            val title = name.substringBeforeLast('.').trim().take(300).ifBlank { "本机作品" }
            val alt = comicTitle(index.info)?.takeUnless { it.equals(title, true) }.orEmpty()
            val book = Book(key, title, index.names.size, subtitle = alt, bytes = copied)
            if (!partial.renameTo(target)) problem("无法保存本机副本，请检查可用空间")
            indexes.put(key, index.names)
            return book
        } finally {
            partial.delete()
        }
    }

    // ComicInfo is optional. Do not resolve URLs, DTDs, or external entities.
    private fun comicTitle(xml: String?): String? {
        if (xml == null || '\u0000' in xml || "<!DOCTYPE" in xml || "<!ENTITY" in xml) return null
        return try {
            val parser = Xml.newPullParser().apply { setInput(StringReader(xml)) }
            if (parser.nextTag() != XmlPullParser.START_TAG || parser.name != "ComicInfo") return null
            while (parser.next() != XmlPullParser.END_DOCUMENT) {
                if (parser.depth > 12) return null
                if (parser.eventType == XmlPullParser.START_TAG && parser.depth == 2 && parser.name == "Title")
                    return parser.nextText().trim().take(300)
            }
            null
        } catch (_: Exception) { null }
    }
}
