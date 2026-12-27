package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.util.zip.CRC32
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class ComicArchiveTest {
    @get:Rule val temp = TemporaryFolder()

    private fun zip(vararg names: String, stored: Boolean = false): File {
        val file = temp.newFile()
        ZipOutputStream(file.outputStream()).use { out ->
            names.forEach { name ->
                val bytes = "test-$name".toByteArray()
                val entry = ZipEntry(name)
                if (stored) {
                    entry.method = ZipEntry.STORED
                    entry.crc = CRC32().apply { update(bytes) }.value
                    entry.size = bytes.size.toLong()
                }
                out.putNextEntry(entry)
                out.write(bytes)
                out.closeEntry()
            }
        }
        return file
    }

    private fun qa(name: String): File {
        val root = System.getProperty("qaDir").orEmpty()
        assumeTrue("Set NHSHELF_QA to the directory with the original QA fixtures", root.isNotBlank())
        return File(root, name).also { assertTrue(it.isFile) }
    }

    @Test fun originalHundredPagesAreInNumericOrder() {
        val file = qa("Pages-100.cbz")
        val index = ComicArchive.scan(file, { assertEquals(137, it.read()) })
        assertEquals((1..100).map { "$it.png" }, index.names)
        assertTrue(index.info!!.contains("页序与续读"))
        assertEquals(410889L, file.length())
    }

    @Test fun originalDemoIncludesOnlyThreePages() {
        val index = ComicArchive.scan(qa("Tide-demo.cbz"), { assertEquals(137, it.read()) })
        assertEquals(listOf("1.png", "2.png", "10.png"), index.names)
    }

    @Test fun nestedDigitsHiddenPathsAndMixedCase() {
        val file = zip("v2/10.png", "v10/2.JPG", "v2/2.png", "v2/01.webp", "__MACOSX/test.png",
            ".private/3.png", "v2/._1.png", "readme.txt", "ComicInfo.xml")
        val index = ComicArchive.scan(file, { assertEquals('t'.code, it.read()) })
        assertEquals(listOf("v2/01.webp", "v2/2.png", "v2/10.png", "v10/2.JPG"), index.names)
        assertEquals("test-v2/10.png", ComicArchive.page(file, index.names[2]) { it.reader().readText() })
    }

    @Test fun numericSortDoesNotOverflowOnLongNumbers() {
        val huge = "1" + "0".repeat(150)
        val smaller = "9".repeat(148)
        assertEquals(listOf("0", "1", "01", "2", "10", smaller, huge),
            listOf(huge, "2", "1", "01", "10", "0", smaller).sortedWith(PageOrder))
    }

    @Test fun invalidPathsAreRejectedBeforeDecode() {
        listOf("../outside.png", "/root/page.jpg", "C:/p.jpg", "a/../b.png", "x\\b.png").forEach { name ->
            val file = zip("safe.jpg", name)
            assertThrows(IOException::class.java) { ComicArchive.scan(file) }
        }
    }

    @Test fun emptyAndCorruptInputsAreRejected() {
        assertThrows(IOException::class.java) { ComicArchive.scan(zip("info.txt", ".thumb.png")) }
        val file = temp.newFile().apply { writeText("not a zip") }
        assertThrows(IOException::class.java) { ComicArchive.scan(file) }
        val truncated = zip("test.png")
        truncated.writeBytes(truncated.readBytes().dropLast(3).toByteArray())
        assertThrows(IOException::class.java) { ComicArchive.scan(truncated) }
    }

    @Test fun wrongPageCRCStopsImport() {
        val file = zip("1.png", "2.png", stored = true)
        val raw = file.readBytes()
        val offset = raw.toString(Charsets.ISO_8859_1).indexOf("test-2.png")
        assertTrue(offset > 0)
        raw[offset] = 0
        file.writeBytes(raw)
        assertThrows(IOException::class.java) { ComicArchive.scan(file, {}) }
    }

    @Test fun directoryCannotClaimOversizedPageOrTooManyEntries() {
        val file = zip("1.jpg", stored = true)
        val raw = file.readBytes()
        val central = raw.toString(Charsets.ISO_8859_1).indexOf("PK\u0001\u0002")
        raw[central + 27] = 4
        file.writeBytes(raw)
        assertThrows(IOException::class.java) { ComicArchive.scan(file) }
        val footer = raw.size - 22
        raw[footer + 9] = 40
        raw[footer + 11] = 40
        file.writeBytes(raw)
        assertThrows(IOException::class.java) { ComicArchive.scan(file) }
    }

    @Test fun cancellationStopsEvenBeforeFirstPage() {
        val file = zip("test.jpg")
        assertThrows(java.util.concurrent.CancellationException::class.java) {
            ComicArchive.scan(file, {}, { throw java.util.concurrent.CancellationException() })
        }
        assertTrue(file.canRead())
    }

    @Test fun insufficientSpaceIsRejectedForBothKnownAndUnknownSizes() {
        val mib = ComicArchive.MIB.toLong()
        ensureSpace(24 * mib, 8 * mib)
        assertThrows(ReadingError::class.java) { ensureSpace(24 * mib, 8 * mib + 1) }
        assertThrows(ReadingError::class.java) { ensureSpace(15 * mib, 0) }
    }

    @Test fun copyStopsBeforeExceedingQuota() {
        val sink = ByteArrayOutputStream()
        assertThrows(IOException::class.java) {
            copyBounded(ByteArray(100_000).inputStream(), sink, 70_000)
        }
        assertTrue(sink.size() <= 70_000)
        val normal = byteArrayOf(1, 2, 3)
        val output = ByteArrayOutputStream()
        assertEquals(3L, copyBounded(normal.inputStream(), output, 3))
        assertArrayEquals(normal, output.toByteArray())
    }

    @Test fun exactPageAndIndependentSources() {
        val a = Book("local-12", "Pages-100", 100, "页序与续读")
        val b = Book("site-12", "Pages-100", 100, page = 68)
        assertFalse(a.online)
        assertTrue(b.online)
        assertEquals(0, a.page)
        assertEquals(1, a.current)
        assertTrue(a.matches("PAGES"))
        assertTrue(a.matches("续读"))
        assertEquals(5, b.copy(page = 5).current)
        assertEquals(68, b.current)
        assertFalse(a.copy(page = 100).inProgress)
        assertTrue(a.copy(page = 6).inProgress)
    }
}
