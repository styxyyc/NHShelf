package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import java.io.*
import java.security.DigestInputStream
import java.security.DigestOutputStream
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap
import java.util.zip.ZipEntry
import java.util.zip.ZipFile
import java.util.zip.ZipOutputStream

internal data class Coverage(val id:String,val total:Int,val saved:Set<Int>,val bytes:Long) {
    val complete get()=total>0 && saved.size==total
    val label get()=if(complete) "整本已保存 · $total 页" else "已存 ${saved.size} / $total 页"
    fun first(start:Int) = if(start in saved) start else saved.minOrNull() ?: start
    fun ranges():String {
        val parts=mutableListOf<String>()
        var a=0
        var b=0
        for(n in saved.sorted()) {
            if(a==0) a=n
            else if(n!=b+1) {
                parts+=if(a==b) "$a" else "$a–$b"
                a=n
            }
            b=n
        }
        if(a!=0) parts+=if(a==b) "$a" else "$a–$b"
        return parts.take(6).joinToString("、")+if(parts.size>6) "…" else ""
    }
}

/** Account-scoped pages. An interrupted download never makes a partial file visible to the reader. */
internal class OfflineStore(val root:File) {
    private val validId=Regex("site-[1-9][0-9]{0,9}|demo-(?:[0-9]|10|11)")
    private val filename=Regex("([1-9][0-9]{0,4})-([0-9a-f]{64})[.]img")
    private val index=ConcurrentHashMap<String,ConcurrentHashMap<Int,File>>()
    private val totals=ConcurrentHashMap<String,Int>()
    private fun folder(id:String):File {
        require(validId.matches(id) && id.substringAfter('-').toIntOrNull()!=null)
        return File(root,id)
    }
    private fun manifest(id:String)=File(folder(id),"meta.json")
    fun page(id:String,n:Int,poster:Boolean=false):File? {
        val pages=index[id] ?: return null
        return (pages[n] ?: if(poster) pages.minByOrNull {it.key}?.value else null)?.takeIf {it.isFile}
    }
    fun coverage(id:String):Coverage {
        val items=index[id]?.toMap().orEmpty()
        return Coverage(id,totals[id] ?: 0,items.keys,items.values.sumOf {it.length()})
    }
    fun reload():Map<String,Coverage> {
        val found=linkedMapOf<String,Coverage>()
        root.listFiles()?.filter {it.isFile && it.name.startsWith("archive-") && it.extension=="part"}?.forEach {it.delete()}
        root.listFiles()?.filter {it.isDirectory && validId.matches(it.name)}?.forEach {dir->
            val id=dir.name
            val volume=runCatching {load(id)}.getOrNull()
            val files=ConcurrentHashMap<Int,File>()
            for(file in dir.listFiles().orEmpty()) {
                if(file.extension=="part") {file.delete();continue}
                if(volume==null) continue
                val match=filename.matchEntire(file.name) ?: continue
                val n=match.groupValues[1].toInt()
                if(n in 1..volume.book.count && file.length() in 1..ComicArchive.IMAGE) files[n]=file
            }
            if(volume!=null) {
                totals[id]=volume.book.count
                index[id]=files
                found[id]=coverage(id)
            }
        }
        return found
    }

    fun load(id:String):Volume? {
        val file=manifest(id)
        if(!file.exists()) return null
        if(file.length() !in 1..(12L*ComicArchive.MIB)) problem("离线索引损坏，请重新下载")
        val data=JSONObject(file.readText())
        val book=Records.decode(data.getJSONObject("book"))
        if (book.sample && book.id==id) return Volume(book)
        val source=data.getJSONArray("pages")
        if(book.id!=id || source.length()!=book.count) problem("离线记录不完整")
        val pages=(0 until source.length()).map { i->
            val row=source.getJSONArray(i)
            RemotePage(SiteData.path(row.getString(0)),row.optString(1).takeIf {it.isNotBlank()}?.let(SiteData::path))
        }
        return Volume(book,pages)
    }

    fun prepare(volume:Volume) {
        val book=volume.book
        val id=book.id
        require((book.sample && DemoCatalog.card(id)?.count==book.count && volume.pages.isEmpty()) ||
            (book.online && book.count in 1..20000 && volume.pages.size==book.count))
        val dir=folder(id).apply {mkdirs()}
        val old=runCatching {load(id)}.getOrNull()
        if(old!=null && index[id]?.isNotEmpty()==true &&
            old.pages.map {it.image}!=volume.pages.map {it.image}) problem("站点版本已变化，请先移除旧下载")
        val pages=JSONArray()
        volume.pages.forEach {p->pages.put(JSONArray().put(SiteData.path(p.image))
            .put(p.thumb?.let(SiteData::path).orEmpty()))}
        val data=JSONObject().put("book",Records.encode(book.copy(notes=Notes(),page=0,opened=0))).put("pages",pages)
        val tmp=File.createTempFile("meta-",".part",dir)
        try {
            tmp.writeText(data.toString())
            if(tmp.length()>12L*ComicArchive.MIB || !tmp.renameTo(manifest(id))) problem("无法保存离线索引")
        } finally {tmp.delete()}
        totals[id]=book.count
        index.putIfAbsent(id,ConcurrentHashMap())
    }

    private fun probe(file:File) {
        val size=file.inputStream().use(ImageDecoder::bounds)
        file.inputStream().use {ImageDecoder.decode(it,size,320).recycle()}
    }

    fun save(id:String,n:Int,src:InputStream,check:()->Unit) {
        require(n in 1..(totals[id] ?: 0))
        val dir=folder(id)
        ensureSpace(android.os.StatFs(dir.absolutePath).availableBytes,0)
        val temp=File.createTempFile("image-",".part",dir)
        try {
            val sha=MessageDigest.getInstance("SHA-256")
            DigestOutputStream(temp.outputStream(),sha).use { copyBounded(src,it,ComicArchive.IMAGE) {check()} }
            probe(temp)
            check()
            val result=File(dir,"$n-${sha.digest().hex()}.img")
            if(!temp.renameTo(result)) problem("本页保存失败，请检查存储空间")
            index.getValue(id).put(n,result)?.takeIf {it!=result}?.delete()
        } finally {temp.delete()}
    }

    fun unpack(volume:Volume,file:File,check:()->Unit,progress:(Int)->Unit) {
        val verified=ComicArchive.scan(file,{ImageDecoder.bounds(it)},check)
        if(verified.names.size!=volume.book.count) problem("下载文件的页数与作品不匹配")
        prepare(volume)
        ZipFile(file).use { zip->
            verified.names.forEachIndexed {i,name->
                check()
                zip.getInputStream(zip.getEntry(name)).use {save(volume.book.id,i+1,it,check)}
                progress(i+1)
            }
        }
    }
    private fun verifiedCopy(file:File,out:OutputStream,check:()->Unit) {
        val sha=MessageDigest.getInstance("SHA-256")
        DigestInputStream(file.inputStream(),sha).use {copyBounded(it,out,ComicArchive.IMAGE) {check()}}
        if(file.nameWithoutExtension.substringAfter('-')!=sha.digest().hex()) problem("离线图片损坏，请检查并补齐")
    }
    // Keep the old copy until save() atomically replaces it. I/O and cancellation propagate.
    fun validPage(id:String,n:Int,check:()->Unit):Boolean {
        val file=page(id,n) ?: return false
        return try {
            verifiedCopy(file,OutputStream.nullOutputStream(),check)
            true
        } catch (_:ReadingError) { false }
    }

    fun check(id:String,check:()->Unit):Coverage {
        val files=index[id] ?: problem("没有离线副本")
        for((n,file) in files) {
            check()
            try {
                verifiedCopy(file,OutputStream.nullOutputStream(),check)
                probe(file)
            } catch(e:kotlinx.coroutines.CancellationException){throw e}
            catch(_:Exception){files.remove(n,file);file.delete()}
        }
        return coverage(id)
    }
    fun export(id:String,output:OutputStream,check:()->Unit) {
        val state=coverage(id)
        if(!state.complete) problem("请先补齐所有页面再导出")
        if(state.total>ComicArchive.MAX_PAGES || state.bytes>ComicArchive.ARCHIVE-2L*ComicArchive.MIB)
            problem("这本书超过本机 CBZ 上限")
        ZipOutputStream(output.buffered()).use {zip->
            zip.setLevel(0)
            for(n in 1..state.total) {
                check()
                val file=page(id,n) ?: problem("有缺失页，请先补齐")
                val options=android.graphics.BitmapFactory.Options().apply {inJustDecodeBounds=true}
                file.inputStream().use {android.graphics.BitmapFactory.decodeStream(it,null,options)}
                val ext=options.outMimeType?.substringAfter('/')?.takeIf {it in ComicArchive.extensions} ?: problem("图片格式不支持")
                zip.putNextEntry(ZipEntry(n.toString().padStart(4,'0')+"."+ext))
                verifiedCopy(file,zip,check)
                zip.closeEntry()
            }
        }
    }
    fun remove(id:String) {
        val dir=folder(id)
        val files=dir.listFiles().orEmpty().sortedBy {it.name=="meta.json"}
        for(file in files) if(file.isFile && !file.delete()) problem("文件暂时被占用，请稍后重试")
        dir.delete()
        totals.remove(id)
        index.remove(id)
    }
}
