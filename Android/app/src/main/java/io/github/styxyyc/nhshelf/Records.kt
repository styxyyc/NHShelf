package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import java.time.LocalDate

data class Info(
    val author: String = "", val series: String = "", val language: String = "",
    val number: String = "", val tags: List<String> = emptyList(), val favorites: Int = 0,
    val source: String = "", val fingerprint: String = "", val edited: Boolean = false,
)

data class ReadingDay(val date: String, val page: Int, val seconds: Long = 0, val finishes: Int = 0)

data class Notes(
    val bookmarks: Set<Int> = emptySet(), val favorite: Boolean = false, val later: Boolean = false,
    val pinned: Boolean = false, val hidden: Boolean = false, val coverPage: Int = 0,
    val lists: Set<String> = emptySet(), val days: List<ReadingDay> = emptyList(),
    val offset: Float = 0f, val style: String = "", val group: String = "", val alignment: Int = 0,
    val siteOrder: Int = -1, val furthest: Int = 0,
) {
    fun cleanHistory() = copy(furthest = 0, days = emptyList(), offset = 0f)
    fun forPrivateMode() = cleanHistory().copy(hidden = false, pinned = false)
}

internal fun Book.visit(n: Int, now: Long, day: String = LocalDate.now().toString(),
                        seconds: Long = 0, offset: Float = 0f): Book {
    val next = n.coerceIn(1, count)
    val old = notes.days.firstOrNull { it.date == day } ?: ReadingDay(day, next)
    val changed = old.copy(page = next, seconds = old.seconds + seconds.coerceAtLeast(0),
        finishes = old.finishes + if (next == count && page != count) 1 else 0)
    val days = (listOf(changed) + notes.days.filterNot { it.date == day }).take(1500)
    val high = if (CorePage.available) CorePage.progress(page, notes.furthest, next, count)
        else maxOf(page, notes.furthest, next).coerceAtMost(count)
    return copy(page = next, opened = now, notes = notes.copy(furthest = high, days = days, offset = offset.coerceIn(0f, 1f)))
}

internal fun JSONArray?.strings(max: Int = 500): List<String> =
    (0 until minOf(this?.length() ?: 0, max)).mapNotNull {
        this?.optString(it)?.trim()?.take(300)?.takeIf(String::isNotEmpty)
    }.distinct()

internal fun JSONObject.word(key: String, max: Int = 300) =
    optString(key).take(max).trim().takeUnless { it == "null" }.orEmpty()

internal object Records {
    fun attributes(book: Book, portable: Boolean = false): JSONObject = JSONObject().apply {
        with(book.info) {
            put("author", author).put("series", series).put("language", language).put("number", number)
            put("tags", JSONArray(tags)).put("favorites", favorites).put("edited", edited)
            if (!portable) put("source", source)
            put("fingerprint", fingerprint)
        }
        with(book.notes) {
            put("marks", JSONArray(bookmarks.sorted())).put("favorite", favorite).put("later", later)
            put("furthest", furthest).put("pin", pinned).put("hide", hidden).put("coverPage", coverPage)
            put("lists", JSONArray(lists.toList())).put("offset", offset.toDouble()).put("style", style)
            put("group", group).put("alignment", alignment)
            if (!portable) put("siteOrder", siteOrder)
            put("days", JSONArray().also { array ->
                days.forEach { array.put(JSONArray().put(it.date).put(it.page).put(it.seconds).put(it.finishes)) }
            })
        }
    }

    fun attach(book: Book, data: JSONObject, portable: Boolean = false): Book = with(data) {
        val count = book.count
        val marks = optJSONArray("marks")
        val history = optJSONArray("days")
        val days = (0 until minOf(history?.length() ?: 0, 1500)).mapNotNull { i ->
            val row = history?.optJSONArray(i) ?: return@mapNotNull null
            val date = row.optString(0).take(10)
            if (!Regex("""\d{4}-\d{2}-\d{2}""").matches(date)) return@mapNotNull null
            ReadingDay(date, row.optInt(1).coerceIn(1, count), row.optLong(2).coerceIn(0,86400),
                row.optInt(3).coerceIn(0, 100000))
        }
        val notes = Notes(
            bookmarks = (0 until minOf(marks?.length() ?: 0, count))
                .map { marks!!.optInt(it) }.filter { it in 1..count }.toSet(),
            favorite = optBoolean("favorite"), later = optBoolean("later"), pinned = optBoolean("pin"),
            furthest = optInt("furthest").coerceIn(0,count), hidden = optBoolean("hide"), coverPage = optInt("coverPage").coerceIn(0, count),
            lists = optJSONArray("lists").strings(300).toSet(), days = days,
            offset = optDouble("offset",0.0).toFloat().takeIf { it in 0f..1f } ?: 0f,
            style = word("style", 4096), group = word("group",100), alignment = optInt("alignment").coerceIn(-20000,20000),
            siteOrder = if (portable) -1 else optInt("siteOrder", -1)
        )
        book.copy(info = Info(word("author"), word("series"), word("language"), word("number"),
            optJSONArray("tags").strings(), optInt("favorites").coerceAtLeast(0),
            if (portable) "" else word("source", 4096), word("fingerprint", 100), optBoolean("edited")), notes = notes)
    }

    fun encode(book: Book): JSONObject = attributes(book, portable = true)
        .put("id",book.id).put("title",book.title).put("subtitle",book.subtitle).put("count",book.count)
        .put("page",book.page).put("opened",book.opened).put("bytes",book.bytes).put("cover",book.cover)

    fun decode(data: JSONObject): Book = with(data) {
        val id = getString("id")
        val remote = id.matches(Regex("site-[1-9][0-9]{0,9}")) && id.substringAfter('-').toIntOrNull() != null
        val local = id.matches(Regex("local-[0-9a-f]{64}"))
        val mounted = id.matches(Regex("mount-[0-9a-f]{64}"))
        val sample = DemoCatalog.card(id)
        if (!remote && !local && !mounted && sample == null) problem("无效的作品编号")
        val total = getInt("count")
        if (sample != null && total != sample.count) problem("演示书页数不匹配")
        val page = getInt("page")
        val size = optLong("bytes")
        if (total !in 1..(if(remote) 20000 else ComicArchive.MAX_PAGES) || page !in 0..total ||
            size !in 0..ComicArchive.ARCHIVE || (local && size == 0L)) problem("备份中的页码或文件大小不正确")
        val cover = if (remote && word("cover",512).isNotEmpty()) SiteData.path(word("cover",512)) else ""
        val book = Book(id, word("title",500).ifBlank { problem("备份缺少书名") },total,
            word("subtitle",500),cover,page,optLong("opened").coerceAtLeast(0),size)
        attach(book, data, portable = true)
    }
}
