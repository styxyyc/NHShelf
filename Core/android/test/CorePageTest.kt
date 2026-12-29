package io.github.styxyyc.nhshelf

import android.graphics.BitmapFactory
import android.graphics.Color
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.io.IOException

class CorePageTest {
    @Test fun catalogAndShelf() {
        val body = """[{"id":42},{"id":42},{"id":3,"blacklisted":true}]"""
        assertEquals("""{"result":[{"id":42}]}""", CorePage.listing(body.encodeToByteArray(), true)?.decodeToString())
        val shelf = """{"version":1,"profile":"test","records":[]}""".encodeToByteArray()
        assertArrayEquals(shelf, CorePage.exchange(shelf, shelf, true))
    }

    @Test fun pages() {
        val context = InstrumentationRegistry.getInstrumentation().context
        val file = File.createTempFile("漫画", ".cbz", context.cacheDir)
        try {
            fun load(name: String) = context.assets.open(name).use { input ->
                file.outputStream().use { input.copyTo(it) }
            }
            load("pages.cbz")
            val colors = listOf(Color.RED, Color.rgb(0, 128, 0), Color.BLUE)
            listOf(1, 2, 10).forEachIndexed { i, n ->
                val page = CorePage.read(file, i)
                assertEquals(3, page.count)
                assertEquals("漫画/$n.png", page.name)
                val bitmap = BitmapFactory.decodeByteArray(page.bytes, 0, page.bytes.size)
                try { assertEquals(colors[i], bitmap.getPixel(0, 0)) }
                finally { bitmap.recycle() }
            }
            load("catalog.cbz")
            assertEquals("海 & 风", CorePage.read(file, 0).title)
            load("truncated.cbz")
            assertTrue(runCatching { CorePage.read(file, 0) }.exceptionOrNull() is IOException)
        } finally { file.delete() }
    }
}
