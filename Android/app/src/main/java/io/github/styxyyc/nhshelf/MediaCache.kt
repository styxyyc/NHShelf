package io.github.styxyyc.nhshelf

import java.io.File
import java.security.MessageDigest
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

internal class ReaderSession(val bookId:String) {
    companion object { val processPrefix="reader-"+java.util.UUID.randomUUID()+"-" }
    val prefix=processPrefix+java.util.UUID.randomUUID()+"-"
    @Volatile var closed=false
    private var archive:Long?=null

    @Synchronized fun localPage(file:File,ordinal:Int,name:String):ByteArray? {
        if (closed) throw CancellationException("Reader closed")
        val handle=archive ?: CorePage.openArchive(file.absolutePath.encodeToByteArray()).also { archive=it }
        return if (handle==0L) null else CorePage.archivePage(handle,ordinal,name.encodeToByteArray())
    }

    @Synchronized fun closeArchive() {
        archive?.takeIf { it!=0L }?.let(CorePage::closeArchive)
        archive=null
    }
}

/** Encoded images only. The directory belongs to one bookshelf, never to offline downloads. */
internal class MediaCache(root:File,private val limit:Long=192L*1024*1024) {
    private val folder=File(root,"media-v1")
    private val locks=List(127) { Mutex() }
    private val entries=LinkedHashMap<File,Long>(64,.75f,true)
    private var initialized=false
    private var bytes=0L
    @Volatile private var generation=0L

    private fun initialize() {
        if(initialized) return
        folder.listFiles()?.filter { it.isFile }?.sortedBy { it.lastModified() }?.forEach {
            if(it.name.startsWith("reader-") && !it.name.startsWith(ReaderSession.processPrefix) && it.delete()) return@forEach
            entries[it]=it.length()
            bytes+=it.length()
        }
        initialized=true
        trim()
    }

    private fun trim() {
        val iterator=entries.iterator()
        while((bytes>limit || entries.size>800) && iterator.hasNext()) {
            val item=iterator.next()
            if(item.key.delete() || !item.key.exists()) {
                bytes-=item.value
                iterator.remove()
            }
        }
    }

    @Synchronized fun size():Long { initialize();return bytes }

    @Synchronized fun release(session:ReaderSession) {
        session.closed=true
        entries.keys.filter { it.name.startsWith(session.prefix) }.forEach(::remove)
    }

    @Synchronized fun clear() {
        generation++
        folder.listFiles()?.forEach { it.delete() }
        entries.clear()
        bytes=0L
        initialized=false
    }

    @Synchronized private fun remove(file:File) {
        bytes-=entries.remove(file) ?: 0L
        file.delete()
    }

    @Synchronized private fun save(ticket:Long,tmp:File,dest:File,session:ReaderSession?) {
        val length=tmp.length()
        if(session?.closed==true || ticket!=generation || length !in 1..limit) return
        folder.mkdirs()
        if(!tmp.renameTo(dest)) return
        bytes+=length-(entries.put(dest,length) ?: 0L)
        trim()
    }

    suspend fun <T> load(key:String,enabled:()->Boolean,fetch:suspend (File)->Unit,decode:suspend (File)->T,session:ReaderSession?=null):T {
        val ticket=generation
        val persist=enabled()
        val hash=MessageDigest.getInstance("SHA-256").digest(key.toByteArray())
        val file=File(folder,session?.prefix.orEmpty()+android.util.Base64.encodeToString(hash,android.util.Base64.NO_WRAP or android.util.Base64.URL_SAFE))
        return locks[(key.hashCode() and Int.MAX_VALUE)%locks.size].withLock {
            if(persist && enabled() && synchronized(this) {
                initialize()
                file.isFile && entries[file]==file.length()
            }) {
                try {
                    val value=decode(file)
                    file.setLastModified(System.currentTimeMillis())
                    return@withLock value
                } catch(e:CancellationException) { throw e }
                catch(_:Exception) { remove(file) }
            }
            val tmp=File.createTempFile("media-",".tmp",folder.parentFile)
            try {
                fetch(tmp)
                currentCoroutineContext().ensureActive()
                val result=decode(tmp)
                currentCoroutineContext().ensureActive()
                if(persist && enabled()) save(ticket,tmp,file,session)
                result
            } finally { tmp.delete() }
        }
    }
}

internal fun neighbors(first:Int,last:Int,count:Int,depth:Int,forward:Boolean):List<Int> = buildList {
    for(step in 1..depth.coerceIn(0,3)) {
        val ahead=last+step
        val behind=first-step
        if(forward && ahead<=count) add(ahead)
        if(behind>=1) add(behind)
        if(!forward && ahead<=count) add(ahead)
    }
}
