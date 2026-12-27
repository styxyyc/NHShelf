package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class CatalogTest {
    private val data = """
        {"id":"12","media_id":701,"title":{"pretty":"Example"},
         "thumbnail":{"path":"/galleries/701/thumb.webp"},"num_pages":2,
         "pages":[{"number":2,"path":"galleries/701/2.png"},
             {"number":1,"path":"galleries/701/1.png","thumbnail":"galleries/701/1t.jpg"}]}
    """.trimIndent()

    @Test fun parseAndOrderPagesChecksGalleryAndMediaSeparately() {
        val volume = SiteData.detail(JSONObject(data), 12)
        assertEquals("site-12", volume.book.id)
        assertEquals("Example", volume.book.title)
        assertEquals("galleries/701/1.png", volume.pages.first().image)
        assertEquals("galleries/701/1t.jpg", volume.pages.first().thumb)
        assertNull(volume.pages.last().thumb)
        assertEquals("galleries/701/thumb.webp", volume.book.cover)
        assertThrows(ReadingError::class.java) { SiteData.detail(JSONObject(data), 701) }
    }

    @Test fun rejectMismatchOrRepeatedPageNumbers() {
        val invalid = JSONObject(data).put("num_pages", 3)
        assertThrows(ReadingError::class.java) { SiteData.detail(invalid, 12) }
        val duplicate = JSONObject(data)
        duplicate.getJSONArray("pages").getJSONObject(1).put("number", 2)
        assertThrows(ReadingError::class.java) { SiteData.detail(duplicate, 12) }
    }

    @Test fun listFiltersDuplicatesAndBlockedRows() {
        val row = JSONObject("""{"id":"12","english_title":"Title","num_pages":4,"thumbnail":"galleries/701/a.jpg"}""")
        val hidden = JSONObject(row.toString()).put("id", 44).put("blacklisted", true)
        val items = JSONArray().put(row).put(hidden).put(row)
        val result = SiteData.list(JSONObject().put("result", items).put("num_pages", 5), 2)
        assertEquals(1, result.books.size)
        assertEquals("site-12", result.books.single().id)
        assertEquals(2, result.page)
        assertEquals(5, result.pageCount)
    }

    @Test fun mediaRestrictedToGalleryPaths() {
        listOf("https://example.com/img.jpg", "galleries/../1.png", "/galleries/1/a.jpg?test",
            "galleries/%2F/1.jpg", "galleries/71/1.svg", "//galleries/2/1.png").forEach {
            assertThrows(ReadingError::class.java) { SiteData.path(it) }
        }
    }

    @Test fun onlyApprovedHttpsCdnHostsAreUsed() {
        val values = JSONArray().put("http://i1.nhentai.net").put("https://i2.nhentai.net/")
            .put("https://i2.nhentai.net.bad.test").put("https://t3.nhentai.net").put("https://bad.example")
        assertEquals(listOf("https://i2.nhentai.net"), SiteData.servers(values, false))
        assertEquals(listOf("https://t3.nhentai.net"), SiteData.servers(values, true))
    }
}
