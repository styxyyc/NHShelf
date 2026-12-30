package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import java.io.InputStream
import java.util.UUID

internal data class DavPreview(val changes: List<Book>, val before: Map<String, Book>, val skipped: Int) {
    fun checked(current: List<Book>): List<Book> {
        val books = current.associateBy { it.id }
        if (changes.any { before[it.id] != books[it.id] }) problem("书架已变化，请重新预览")
        return changes
    }
}

/** Standalone account snapshots. Never advance the LAN or two-way sync ledger. */
internal class DavSnapshot(private val owner: Long, private val exchange: ShelfExchange) {
    init { require(owner > 0) }

    fun seal(books: List<Book>, code: String): ByteArray {
        val known = books.filter { it.online && it.count in 1..20000 }.associateBy { it.id }
        // Each standalone export starts at revision one. Never reuse an event ID for different data.
        val source = ShelfExchange("account-$owner", UUID.randomUUID().toString())
        val doc = JSONObject(source.capture(known.values.toList(), null))
        val records = doc.getJSONArray("records")
        val output = JSONArray()
        for (i in 0 until records.length()) {
            val row = records.getJSONObject(i)
            if (row.getString("field") !in listOf("reading", "favorite") || row.isNull("value")) continue
            val book = known.getValue(row.getString("work"))
            val thumbnail = if (book.cover.isBlank()) "" else SiteData.path(book.cover)
            val card = JSONObject().put("title", book.title).put("pages", book.count).put("thumbnail", thumbnail)
            val extensions = row.optJSONObject("extensions") ?: JSONObject()
            output.put(row.put("extensions", extensions.put("winCardV1", card)))
        }
        if (output.length() == 0) problem("当前账号没有可备份的在线作品进度或本地收藏")
        return Backup.sealExchange(doc.put("records", output).toString(), code)
    }

    private fun card(id: String, row: JSONObject): Book? {
        val data = row.optJSONObject("extensions")?.optJSONObject("winCardV1") ?: return null
        val title = data.optString("title").trim()
        val pages = data.optInt("pages")
        if (title.isEmpty() || title.length > 4096 || pages !in 1..20000) return null
        val path = data.optString("thumbnail")
        val cover = if (path.isEmpty()) "" else try { SiteData.path(path) } catch (_: ReadingError) { return null }
        return Book(id, title, pages, cover = cover)
    }

    fun preview(input: InputStream, code: String, books: List<Book>): DavPreview {
        if (code.isBlank()) problem("请填写恢复码")
        val packet = input.buffered().use { Backup.openExchange(it, code) {} } ?: problem("请选择加密书架备份")
        val doc = JSONObject(exchange.validated(packet))
        val known = books.filter { it.online }.associateBy { it.id }
        val candidates = known.toMutableMap()
        val records = doc.getJSONArray("records")
        val accepted = JSONArray()
        val matched = mutableSetOf<String>()
        for (i in 0 until records.length()) {
            val row = records.getJSONObject(i)
            val id = row.getString("work")
            val number = id.removePrefix("site-").toIntOrNull() ?: continue
            if (number <= 0 || id != "site-$number" || row.isNull("value")) continue
            val book = candidates[id] ?: card(id, row) ?: continue
            val edition = row.getString("edition")
            when (row.getString("field")) {
                "reading" -> if (edition != book.exchangeEdition() || row.getJSONObject("value").getInt("total") != book.count) continue
                "favorite" -> if (edition != "work") continue
                else -> continue
            }
            accepted.put(row)
            matched.add(id)
            candidates[id] = book
        }
        val merged = exchange.receive(matched.map { candidates.getValue(it) }, null, doc.put("records", accepted).toString()).first
        return DavPreview(merged.filter { known[it.id] != it }, known, records.length() - accepted.length())
    }
}
