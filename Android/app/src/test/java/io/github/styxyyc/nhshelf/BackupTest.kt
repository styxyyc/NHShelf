package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class BackupTest {
    @get:Rule val temp = TemporaryFolder()
    private val sample = Book("site-271", "Example", 5, page = 3, opened = 22L,
        info = Info("Author","Series","中文","271", listOf("a","b"),source = "content://private/file"),
        notes = Notes(bookmarks = setOf(2,4),favorite = true,lists = setOf("collection"),
            days = listOf(ReadingDay("2026-10-10",3,44,0)),offset = .34f, siteOrder = 8))

    @Test fun encryptedManifestNeedsOriginalCodeAndExcludesDeviceReferences() {
        val code = Backup.newCode()
        val bytes = Backup.manifest(listOf(sample),code)
        assertFalse(bytes.toString(Charsets.UTF_8).contains(sample.title))
        assertThrows(ReadingError::class.java) { Backup.readManifest(bytes,Backup.newCode()) }
        val book = Backup.readManifest(bytes,code).first.single()
        assertEquals(sample.copy(info = sample.info.copy(source = ""),notes = sample.notes.copy(siteOrder = -1)), book)
        bytes[bytes.lastIndex] = (bytes.last().toInt() xor 1).toByte()
        assertThrows(ReadingError::class.java) { Backup.readManifest(bytes,code) }
    }

    @Test fun streamingCopyRoundTripAndCleanStaging() {
        val file = temp.newFile("book.cbz")
        ZipOutputStream(file.outputStream()).use { zip ->
            for(i in listOf(10,2)) {
                zip.putNextEntry(ZipEntry("$i.png"))
                zip.write(byteArrayOf(1,2,i.toByte()))
                zip.closeEntry()
            }
        }
        val book = Book("local-"+sha256(file.readBytes()), "sample",2,page=1,bytes=file.length())
        val buffer = ByteArrayOutputStream()
        Backup.export(buffer,listOf(sample,book),"") { file }
        val output = Backup.stage(buffer.toByteArray().inputStream(),temp.root,"")
        output.use {
            assertEquals(book,it.books.last())
            assertArrayEquals(file.readBytes(),it.files.getValue(book.id).readBytes())
        }
        assertFalse(requireNotNull(output.folder).exists())
        assertTrue(file.isFile)
    }

    @Test fun rejectsDuplicateIdsUntrustedPathsAndBrokenProgress() {
        val cases = listOf(listOf(sample,sample),listOf(sample.copy(id="../site-1")),
            listOf(sample.copy(page=6)),listOf(sample.copy(count=0)),listOf(sample.copy(cover="file:///etc/a")))
        cases.forEach { books ->
            assertThrows(ReadingError::class.java) { Backup.readManifest(Backup.manifest(books,""),"") }
        }
    }

    @Test fun corruptOrMissingCopyIsNeverAccepted() {
        val book = Book("local-"+"a".repeat(64),"sample",1,bytes=3L)
        val file = temp.newFile("wrong.cbz").apply { writeBytes(byteArrayOf(1,2,3)) }
        assertThrows(ReadingError::class.java) { Backup.export(ByteArrayOutputStream(),listOf(book),"") { file } }
        val forged = ByteArrayOutputStream()
        ZipOutputStream(forged).use {
            it.putNextEntry(ZipEntry("shelf.dat"))
            it.write(Backup.manifest(listOf(book),""))
            it.closeEntry()
            it.putNextEntry(ZipEntry("../outside"))
            it.write(byteArrayOf(1,2,3))
            it.closeEntry()
        }
        assertThrows(ReadingError::class.java) { Backup.stage(forged.toByteArray().inputStream(),temp.root,"") }
        assertFalse(temp.root.list()!!.any { it.startsWith("restore-") })
    }

    @Test fun datesAccumulateTimeAndCountOnlyTransitionsToLastPage() {
        val once = sample.visit(5,45,"2026-10-12").visit(5,85,"2026-10-12",40)
        val twice = once.visit(2,90,"2026-10-12").visit(5,100,"2026-10-12")
        assertEquals(1,once.notes.days.first().finishes)
        assertEquals(2,twice.notes.days.first().finishes)
        assertEquals(40L,twice.notes.days.first().seconds)
        assertEquals(setOf(2,4),twice.notes.cleanHistory().bookmarks)
    }
}
