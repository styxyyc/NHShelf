package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import android.graphics.Color
import androidx.core.content.FileProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.*
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.*
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** All images and responses are generated on the test device. No remote account or network required. */
@RunWith(AndroidJUnit4::class)
class OfflineTest {
    private val context=InstrumentationRegistry.getInstrumentation().targetContext
    private val dir=File(context.cacheDir,"outbox/qa-"+UUID.randomUUID()).apply {mkdirs()}
    private val offline=OfflineStore(File(dir,"offline"))
    private val book=Book("site-25","Example",6,cover="galleries/25/a.png")
    private val volume=Volume(book,(1..6).map {RemotePage("galleries/25/$it.png",null)})
    private val source=object:DownloadSource {
        var allowed=true
        var stop=0
        val requested=mutableListOf<Int>()
        var archives=0
        override suspend fun verify() {if(!allowed) problem("denied")}
        override suspend fun volume(number:Int):Volume {
            assertEquals(25,number)
            return this@OfflineTest.volume
        }
        private fun picture(n:Int):File {
            val bitmap=Bitmap.createBitmap(32,52,Bitmap.Config.ARGB_8888)
            bitmap.eraseColor(Color.rgb(n*30,66,80))
            val file=File(dir,"page-$n.png")
            file.outputStream().use {check(bitmap.compress(Bitmap.CompressFormat.PNG,100,it))}
            bitmap.recycle()
            return file
        }
        override suspend fun archive(number:Int,destination:File,check:()->Unit,progress:(Long)->Unit) {
            archives++
            ZipOutputStream(destination.outputStream()).use {zip->
                for(n in 6 downTo 1) {
                    check()
                    zip.putNextEntry(ZipEntry("$n.png"))
                    zip.write(picture(n).readBytes())
                    zip.closeEntry()
                }
            }
            progress(destination.length())
        }
        override suspend fun image(page:RemotePage,save:(File)->Unit) {
            val n=page.image.substringAfterLast('/').substringBefore('.').toInt()
            requested+=n
            if(n==stop) throw CancellationException("interrupted")
            save(picture(n))
        }
    }
    @After fun close() {dir.deleteRecursively()}

    @Test fun offlinePartialRestartCorruptionRepairAndExport()=runBlocking {
        val start=Transfer(book.id,3)
        source.stop=5
        val cancelled=runCatching {start.perform(source,offline,{},{})}.exceptionOrNull()
        assertTrue(cancelled is CancellationException)
        assertEquals(setOf(3,4),offline.coverage(book.id).saved)
        val store=OfflineStore(offline.root)
        val state=store.reload().getValue(book.id)
        assertEquals("3–4",state.ranges())
        assertEquals(3,state.first(1))
        assertEquals(volume,store.load(book.id))
        val lib=Library(context,dir,dir)
        val images=Images(lib,Catalog(dir),store)
        val bmp=images.get(store.load(book.id)!!,2,Artwork.Reader)
        assertEquals(Color.rgb(90,66,80),bmp.getPixel(0,0))
        assertTrue(runCatching {store.export(book.id,ByteArrayOutputStream()) {}}.isFailure)
        source.stop=0;source.requested.clear()
        start.perform(source,store,{},{})
        assertEquals(listOf(5,6),source.requested)
        store.page(book.id,4)!!.writeBytes(byteArrayOf(1,2,3))
        assertFalse(store.validPage(book.id,4) {})
        assertTrue(store.page(book.id,4)!!.exists())
        source.requested.clear()
        Transfer(book.id,1).perform(source,store,{},{})
        assertEquals(listOf(1,2,4),source.requested)
        assertTrue(store.check(book.id) {}.complete)
        val file=File(dir,"example.cbz")
        file.outputStream().use {store.export(book.id,it) {}}
        val uri=FileProvider.getUriForFile(context,context.packageName+".share",file)
        val local=lib.import(context.contentResolver.describe(uri)) {}
        assertEquals(book.count,local.count)
        assertArrayEquals(store.page(book.id,4)!!.readBytes(),lib.page(local.id,3) {it.readBytes()})
        store.remove(book.id)
        assertNull(store.load(book.id))
        assertTrue(lib.archive(local.id).exists())
    }
    @Test fun wholeArchiveRequiresAuthorizationAndRespectsLimits()=runBlocking {
        val job=Transfer(book.id)
        source.allowed=false
        assertTrue(runCatching {job.perform(source,offline,{},{})}.isFailure)
        assertEquals(0,source.archives)
        assertTrue(offline.reload().isEmpty())
        source.allowed=true
        assertTrue(runCatching {job.perform(source,offline,{error("wifi unavailable")},{})}.isFailure)
        assertEquals(0,source.archives)
        job.perform(source,offline,{},{})
        assertEquals(1,source.archives)
        assertTrue(offline.coverage(book.id).complete)
        assertTrue(source.requested.isEmpty())
        val other=volume.copy(pages=volume.pages.reversed())
        assertThrows(ReadingError::class.java){offline.prepare(other)}
        assertTrue(offline.check(book.id) {}.complete)
        assertTrue(offline.root.walk().none {it.extension=="part"})
    }

    @Test fun queuePersistsWithoutInternalErrorDetails() {
        val paused=Transfer("site-85",7,paused=true)
        val failed=Transfer("site-51",1,error="example-sensitive-response")
        val data=Transfer.encode(listOf(paused,failed))
        assertFalse(data.contains(failed.error))
        val queue=Transfer.decode(data)
        assertEquals(paused,queue[0])
        assertFalse(queue[1].runnable)
        assertTrue(queue[1].reload().runnable)
    }
}
