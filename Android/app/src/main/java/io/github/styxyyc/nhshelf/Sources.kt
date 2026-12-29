package io.github.styxyyc.nhshelf

import android.content.ContentResolver
import android.content.Context
import android.net.Uri
import android.os.StatFs
import android.provider.OpenableColumns
import android.util.Xml
import org.xmlpull.v1.XmlPullParser
import java.io.File
import java.io.RandomAccessFile
import java.io.StringReader
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

internal data class Incoming(val uri:Uri,val name:String,val size:Long) {
    val extension get()=name.substringAfterLast('.',"").lowercase()
    val archive get()=extension=="zip" || extension=="cbz"
    val image get()=extension in ComicArchive.extensions
}

internal fun ContentResolver.describe(uri:Uri):Incoming {
    if(uri.scheme!="content" || uri.authority.isNullOrEmpty() || uri.toString().length>4096) problem("请选择可读取的系统文件")
    val fields=arrayOf(OpenableColumns.DISPLAY_NAME,OpenableColumns.SIZE)
    var name=uri.lastPathSegment.orEmpty()
    var size=-1L
    query(uri,fields,null,null,null)?.use { cursor ->
        if(cursor.moveToFirst()) {
            val n=cursor.getColumnIndex(fields[0])
            val s=cursor.getColumnIndex(fields[1])
            if(n>=0) name=cursor.getString(n)?.takeIf(String::isNotBlank) ?: name
            if(s>=0 && !cursor.isNull(s)) size=cursor.getLong(s)
        }
    }
    if(name.substringAfterLast('.',"").lowercase() !in ComicArchive.extensions+setOf("cbz","zip")) {
        val mime=getType(uri).orEmpty()
        if(mime.startsWith("image/")) {
            val ending=mime.substringAfter('/').lowercase()
            if(ending in ComicArchive.extensions) name+=".$ending"
        } else if(mime in setOf("application/zip","application/x-cbz","application/vnd.comicbook+zip")) name+=".cbz"
    }
    return Incoming(uri,name,size)
}

internal fun comicMetadata(xml:String?):Map<String,String> {
    if(xml==null || '\u0000' in xml || "<!DOCTYPE" in xml || "<!ENTITY" in xml) return emptyMap()
    return runCatching {
        val keys=setOf("Title","Series","Writer","Penciller","LanguageISO","Tags","Genre","Number")
        if (CorePage.available) {
            val bytes = CorePage.metadata(xml.encodeToByteArray()) ?: return emptyMap()
            val data = org.json.JSONObject(bytes.decodeToString())
            return keys.filter(data::has).associateWith { data.word(it, if (it=="Tags") 3500 else 300) }
        }
        val values=mutableMapOf<String,String>()
        val parser=Xml.newPullParser().apply { setInput(StringReader(xml)) }
        if(parser.nextTag()!=XmlPullParser.START_TAG || parser.name!="ComicInfo") return emptyMap()
        while(parser.next()!=XmlPullParser.END_DOCUMENT) {
            if(parser.depth>12) return emptyMap()
            if(parser.eventType==XmlPullParser.START_TAG && parser.depth==2 && parser.name in keys) {
                val key=parser.name
                values[key]=parser.nextText().trim().take(if(key=="Tags") 3500 else 300)
            }
        }
        values
    }.getOrDefault(emptyMap())
}

internal fun comicBook(id:String,name:String,bytes:Long,index:ComicArchive.Index,source:String=""):Book {
    val data=comicMetadata(index.info)
    val title=name.substringBeforeLast('.').trim().take(300).ifBlank { "本机作品" }
    val author=data["Writer"].orEmpty().ifBlank {data["Penciller"].orEmpty()}
    val tags=listOfNotNull(data["Tags"],data["Genre"]).flatMap { it.split(',','，',';','；') }
        .map {it.trim().take(100)}.filter(String::isNotEmpty).distinct().take(100)
    val alt=data["Title"]?.takeUnless {it.equals(title,true)}.orEmpty().ifBlank {author}
    return Book(id,title,index.names.size,alt,bytes=bytes,info=Info(author,data["Series"].orEmpty(),
        data["LanguageISO"].orEmpty(),data["Number"].orEmpty(),tags,source=source,fingerprint=index.fingerprint))
}

internal fun Book.keepReading(old:Book?):Book {
    if(old==null) return this
    val updated=copy(page=old.page.coerceIn(0,count),opened=old.opened,notes=old.notes.copy(
        bookmarks=old.notes.bookmarks.filter {it in 1..count}.toSet(),
        coverPage=old.notes.coverPage.takeIf {it in 1..count} ?: 0))
    return if(old.info.edited) updated.copy(title=old.title,subtitle=old.subtitle,
        info=old.info.copy(source=info.source,fingerprint=info.fingerprint)) else updated
}

internal fun ContentResolver.writeImages(files:List<Incoming>,to:File,check:()->Unit,notify:(ImportStatus)->Unit) {
    if(files.size !in 1..ComicArchive.MAX_PAGES) problem("请选择 1 至 4096 张图片")
    val sorted=files.sortedWith {a,b->PageOrder.compare(a.name,b.name)}
    var bytes=0L
    ZipOutputStream(to.outputStream().buffered()).use { zip ->
        zip.setLevel(0)
        sorted.forEachIndexed { i,item ->
            check()
            if(item.size>ComicArchive.IMAGE || !item.image) problem("选择的图片过大或格式不支持")
            ensureSpace(StatFs(to.absolutePath).availableBytes,item.size.coerceAtLeast(0))
            notify(ImportStatus("正在整理第 ${i+1} / ${files.size} 张",i.toFloat()/files.size))
            val key=(i+1).toString().padStart(4,'0')+"."+item.extension
            zip.putNextEntry(ZipEntry(key).apply {time=315532800000L})
            val input=openInputStream(item.uri) ?: problem("无法读取所选图片")
            val count=input.use {copyBounded(it,zip,minOf(ComicArchive.IMAGE,ComicArchive.ARCHIVE-bytes)) {check()} }
            if(item.size>0 && item.size!=count) problem("有图片未能完整读取")
            bytes+=count
            zip.closeEntry()
        }
    }
    if(to.length()>ComicArchive.ARCHIVE) problem("图片合计超过 1 GB，请分批导入")
}

/** Prefer a seekable descriptor. Providers with pipes need a temporary random access copy. */
internal class Mounts(context:Context,private val cache:File) {
    private val resolver=context.contentResolver
    @Volatile private var sources: Map<String,String> = emptyMap()
    fun track(books:List<Book>) {
        sources=books.filter {it.mounted}.associate {it.id to it.info.source}
    }
    fun forget(id:String) {
        sources=sources-id
        if(id.matches(Regex("mount-[0-9a-f]{64}"))) File(cache,id).delete()
    }
    fun clear() {cache.listFiles()?.forEach {it.delete()} }
    fun size()=cache.listFiles()?.sumOf {it.length()} ?: 0L
    fun <T> use(id:String, uri:Uri?=null, check:()->Unit={}, block:(File)->T):T {
        require(id.matches(Regex("mount-[0-9a-f]{64}")))
        val source=uri ?: sources[id]?.let(Uri::parse)
        if(source==null || source.scheme!="content") problem("文件未连接，请重新授权")
        resolver.openFileDescriptor(source,"r")?.use { fd ->
            val handle=File("/proc/self/fd/${fd.fd}")
            if(fd.statSize>0L && runCatching {RandomAccessFile(handle,"r").use {it.length()==fd.statSize}}.getOrDefault(false))
                return block(handle)
        }
        val path=File(cache,id)
        synchronized(this) {
            cache.mkdirs()
            if(uri!=null || !path.isFile) {
                val tmp=File.createTempFile("mount-",".part",cache)
                try {
                    val input=resolver.openInputStream(source) ?: problem("无法读取文件，请重新授权")
                    input.use { src -> tmp.outputStream().use {out ->
                        copyBounded(src,out,ComicArchive.ARCHIVE) {check();ensureSpace(StatFs(cache.path).availableBytes,0)}
                    }}
                    if(!tmp.renameTo(path)) problem("临时空间不足，请清理缓存")
                } finally { tmp.delete() }
            }
            val result=block(path)
            cache.listFiles()?.filter {it!=path}?.sortedByDescending {it.lastModified()}?.drop(1)?.forEach {it.delete()}
            return result
        }
    }
}
