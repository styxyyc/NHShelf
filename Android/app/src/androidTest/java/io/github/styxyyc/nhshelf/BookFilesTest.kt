package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import android.graphics.Color
import androidx.core.content.FileProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

@RunWith(AndroidJUnit4::class)
class BookFilesTest {
    private val context=InstrumentationRegistry.getInstrumentation().targetContext
    private val dir=File(context.cacheDir,"outbox/qa-"+UUID.randomUUID()).apply {mkdirs()}
    private val lib=Library(context,dir,dir)
    private fun incoming(file:File)=context.contentResolver.describe(
        FileProvider.getUriForFile(context,context.packageName+".share",file))
    private fun page(name:String,color:Int):File {
        val file=File(dir,name)
        val b=Bitmap.createBitmap(24,44,Bitmap.Config.ARGB_8888)
        b.eraseColor(color)
        file.outputStream().use {check(b.compress(Bitmap.CompressFormat.PNG,100,it))}
        b.recycle()
        return file
    }
    private fun archive(count:Int,name:String="test.cbz"):File {
        val data=page("source.png",Color.BLUE).readBytes()
        val zip=File(dir,name)
        ZipOutputStream(zip.outputStream().buffered()).use {out->
            for(i in 1..count) {
                out.putNextEntry(ZipEntry("$i.png"));out.write(data);out.closeEntry()
            }
            out.putNextEntry(ZipEntry("ComicInfo.xml"))
            out.write(("<ComicInfo><Title>Sample</Title><Writer>One</Writer><LanguageISO>zh</LanguageISO>"+
                "<Number>15</Number><Series>Demo</Series><Tags>day,night</Tags></ComicInfo>").toByteArray())
            out.closeEntry()
        }
        return zip
    }
    @After fun close() {dir.deleteRecursively()}

    @Test fun sortedImagesAndMountRetainData()=runBlocking {
        val two=page("02.png",Color.BLUE)
        val ten=page("10.png",Color.WHITE)
        val book=lib.import(null,listOf(incoming(ten),incoming(two))) {}
        assertEquals(2,book.count)
        assertArrayEquals(two.readBytes(),lib.page(book.id,0){it.readBytes()})
        assertArrayEquals(ten.readBytes(),lib.page(book.id,1){it.readBytes()})
        val source=lib.archive(book.id)
        val original=source.readBytes()
        val mount=lib.mount(incoming(source),null) {}
        lib.mounts.track(listOf(mount))
        assertTrue(mount.mounted)
        assertEquals(book.info.fingerprint,mount.info.fingerprint)
        assertArrayEquals(two.readBytes(),lib.page(mount.id,0){it.readBytes()})
        val previous=mount.copy(page=2,notes=Notes(later=true))
        val renewed=lib.mount(incoming(source),previous) {}
        assertEquals(2,renewed.page);assertTrue(renewed.notes.later)
        lib.discard(mount.id)
        assertArrayEquals(original,source.readBytes())
    }

    @Test fun readMetadataAndValidateRepair()=runBlocking {
        assertTrue(comicMetadata("<!DOCTYPE foo><ComicInfo><Title>Bad</Title></ComicInfo>").isEmpty())
        val original=archive(3)
        val item=incoming(original)
        val book=lib.import(item) {}.copy(page=2,notes=Notes(bookmarks=setOf(3)))
        assertEquals("One",book.info.author)
        assertEquals("Sample",book.subtitle)
        assertTrue(book.matches("night"));assertTrue(book.matches("#15"));assertTrue(book.matches("demo"))
        val other=incoming(archive(5,"other.cbz"))
        assertTrue(runCatching {lib.import(other,repair=book) {}}.isFailure)
        assertArrayEquals(original.readBytes(),lib.archive(book.id).readBytes())
        lib.discard(book.id)
        val restored=lib.import(item,repair=book) {}
        assertEquals(2,restored.page);assertEquals(setOf(3),restored.notes.bookmarks)
        assertArrayEquals(original.readBytes(),lib.archive(book.id).readBytes())
    }

    @Test fun accept4096PagesAndReject4097()=runBlocking {
        val book=lib.import(incoming(archive(4096))) {}
        assertEquals(4096,book.count)
        assertEquals(44,lib.page(book.id,4095,ImageDecoder::bounds).height)
        val error=runCatching {lib.import(incoming(archive(4097,"large.cbz"))) {}}.exceptionOrNull()
        assertTrue(error is ReadingError && error.message.orEmpty().contains("4096"))
        assertTrue(lib.archive(book.id).isFile)
    }
}
