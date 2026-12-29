package io.github.styxyyc.nhshelf

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.io.OutputStream

internal data class TreeFile(val name: String, val uri: Uri, val folder: Boolean, val size: Long, val modified: Long = 0)

/** Access is limited to the tree explicitly granted through the Android picker. */
internal class FilesTree(context: Context, val root: Uri) {
    private val resolver = context.contentResolver
    private val parent = DocumentsContract.buildDocumentUriUsingTree(root, DocumentsContract.getTreeDocumentId(root))

    fun label():String=runCatching {
        resolver.query(parent,arrayOf(Document.COLUMN_DISPLAY_NAME),null,null,null)?.use {
            if(it.moveToFirst()) it.getString(0)?.trim()?.take(300) else null
        }
    }.getOrNull().orEmpty()

    fun persist(write: Boolean = false) {
        resolver.takePersistableUriPermission(root, Intent.FLAG_GRANT_READ_URI_PERMISSION or
            if (write) Intent.FLAG_GRANT_WRITE_URI_PERMISSION else 0)
    }

    fun list(directory: Uri = parent): List<TreeFile> {
        val children = DocumentsContract.buildChildDocumentsUriUsingTree(root, DocumentsContract.getDocumentId(directory))
        val fields = arrayOf(Document.COLUMN_DOCUMENT_ID,Document.COLUMN_DISPLAY_NAME,Document.COLUMN_MIME_TYPE,Document.COLUMN_SIZE,Document.COLUMN_LAST_MODIFIED)
        val items = mutableListOf<TreeFile>()
        val cursor = resolver.query(children,fields,null,null,null) ?: problem("无法读取目录，请重新授权")
        cursor.use {
            while (it.moveToNext()) {
                val name = it.getString(1) ?: continue
                if (name.startsWith(".")) continue
                val uri = DocumentsContract.buildDocumentUriUsingTree(root,it.getString(0))
                items += TreeFile(name,uri,it.getString(2) == Document.MIME_TYPE_DIR,it.getLong(3),it.getLong(4))
                if (items.size > 20000) problem("目录内容过多，请选择较小的子目录")
            }
        }
        return items.sortedWith { a,b -> PageOrder.compare(a.name,b.name) }
    }

    private fun create(name: String, write: (OutputStream) -> Unit) {
        val uri = DocumentsContract.createDocument(resolver,parent,"application/octet-stream",name)
            ?: problem("目录不支持写入，请另选位置")
        try {
            val output = resolver.openOutputStream(uri,"w") ?: problem("无法写入备份目录")
            output.use(write)
        } catch (e: Throwable) {
            runCatching { DocumentsContract.deleteDocument(resolver,uri) }
            throw e
        }
    }

    fun incremental(books: List<Book>, settings: String, archive: (String) -> File, exchange:String?, check: () -> Unit) {
        val known = list().associateBy { it.name }
        val info = Backup.manifest(books,"",settings,exchange)
        val token = sha256(info)
        val name = "NHShelf-$token.nhrecords"
        for (book in books.filter { it.hasCopy }) {
            check()
            val file = "NHShelf-${book.id}.cbz"
            val seen = known[file]
            if (seen != null) {
                if (seen.size != 0L && seen.size != book.bytes) problem("备份目录中有不完整的副本，请更换目录")
                continue
            }
            create(file) { out -> archive(book.id).inputStream().use { Backup.transfer(book,it,out,check) } }
        }
        check()
        if (name !in known) create(name) { it.write(info) }
    }

    fun snapshots(): List<TreeFile> = list().filter { it.name.matches(Regex("NHShelf-[0-9a-f]{64}[.]nhrecords")) }.sortedByDescending { it.modified }

    fun preview(cache: File, selected: TreeFile, check: () -> Unit): RestorePlan {
        val files = list().associateBy { it.name }
        fun open(uri: Uri): InputStream = resolver.openInputStream(uri) ?: problem("备份文件丢失")
        val bytes = ByteArrayOutputStream()
        open(selected.uri).use { copyBounded(it,bytes,12L * ComicArchive.MIB) }
        val info = bytes.toByteArray()
        if (selected.name != "NHShelf-${sha256(info)}.nhrecords") problem("记录文件校验失败")
        return Backup.stageFiles(cache,info,"",{ ImageDecoder.bounds(it) },check) { books, accept ->
            for (book in books) {
                val item = files["NHShelf-${book.id}.cbz"] ?: problem("目录中缺少漫画副本")
                open(item.uri).use { accept(book,it) }
            }
        }
    }
}
