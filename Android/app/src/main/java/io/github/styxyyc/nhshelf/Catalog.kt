package io.github.styxyyc.nhshelf

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.net.URL
import java.net.URLEncoder
import javax.net.ssl.HttpsURLConnection

internal data class Listing(val books: List<Book>, val page: Int, val pageCount: Int)

internal object SiteData {
    const val INVALID = "站点返回的数据不完整，请稍后重试"
    private val media = Regex("""/?galleries/[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+\.(webp|png|jpe?g|gif|avif)""",
        RegexOption.IGNORE_CASE)
    private fun String.clean() = trim().takeUnless { it == "null" }.orEmpty().take(500)

    fun path(value: String): String {
        if (value.length > 512 || ".." in value || !media.matches(value)) problem(INVALID)
        return value.removePrefix("/")
    }

    fun servers(array: JSONArray?, thumb: Boolean): List<String> {
        val prefix = if (thumb) "t" else "i"
        val allowed = Regex("""https://$prefix[0-9]*\.nhentai\.net/?""")
        return (0 until minOf(array?.length() ?: 0, 32))
            .map { array!!.optString(it) }
            .filter(allowed::matches).map { it.trimEnd('/') }.distinct()
            .ifEmpty { listOf("https://${prefix}1.nhentai.net") }
    }

    private fun JSONObject.number(key: String): Int =
        optString(key).toIntOrNull()?.takeIf { it > 0 } ?: problem(INVALID)

    fun list(data: JSONObject, page: Int): Listing {
        val result = data.optJSONArray("result") ?: problem(INVALID)
        val total = data.optInt("num_pages", 1)
        if (result.length() > 1000 || total < 0 || (total == 0 && result.length() > 0)) problem(INVALID)
        val rows = buildList {
            for (index in 0 until result.length()) {
                val row = result.getJSONObject(index)
                if (row.optBoolean("blacklisted")) continue
                val number = row.number("id")
                val count = row.optInt("num_pages", 0)
                if (count !in 0..20000) problem(INVALID)
                val title = row.optString("english_title").clean()
                    .ifBlank { row.optString("japanese_title").clean() }.ifBlank { "#$number" }
                add(Book("site-$number", title, count, cover = path(row.getString("thumbnail"))))
            }
        }
        return Listing(rows.distinctBy { it.id }, page, total.coerceAtLeast(1))
    }

    fun detail(data: JSONObject, id: Int): Volume {
        val count = data.number("num_pages")
        val raw = data.getJSONArray("pages")
        if (data.number("id") != id || count !in 1..20000 || raw.length() != count) problem(INVALID)
        val names = data.getJSONObject("title")
        val title = listOf("pretty", "english", "japanese")
            .map { names.optString(it).clean() }.firstOrNull { it.isNotBlank() } ?: "#$id"
        val pages = (0 until count).map { raw.getJSONObject(it) }
            .sortedBy { it.number("number") }.mapIndexed { n, page ->
                if (page.number("number") != n + 1) problem(INVALID)
                RemotePage(path(page.getString("path")),
                    page.optString("thumbnail").clean().takeIf { it.isNotBlank() }?.let { path(it) })
            }
        val cover = data.optJSONObject("thumbnail") ?: data.optJSONObject("cover") ?: problem(INVALID)
        val tags = data.optJSONArray("tags") ?: JSONArray()
        val artist = (0 until minOf(tags.length(), 300)).mapNotNull { tags.optJSONObject(it) }
            .firstOrNull { it.optString("type") == "artist" }?.optString("name")?.clean().orEmpty()
        return Volume(Book("site-$id", title, count, artist, path(cover.getString("path"))), pages)
    }
}

/** Guest access only. No cookies, credentials, user-supplied hosts or redirects. */
internal class Catalog(private val cacheDir: File) {
    private val throttle = Mutex()
    private var nextRequest = 0L
    private val requests = mutableMapOf<String, ArrayDeque<Long>>()
    @Volatile private var limitedUntil = 0L
    private val discovery = Mutex()
    private var hosts: JSONObject? = null
    private var expires = 0L

    private suspend fun transfer(url: String, limit: Long, block: (InputStream) -> Unit) {
        val job = currentCoroutineContext()
        val api = url.startsWith("https://nhentai.net/api/v2/")
        throttle.withLock {
            val wait = limitedUntil - System.currentTimeMillis()
            if (wait > 0) problem("请求频繁，请在 ${wait / 1000 + 1} 秒后重试")
            delay((nextRequest - System.currentTimeMillis()).coerceAtLeast(0))
            val now = System.currentTimeMillis()
            if (api) {
                val route = url.substringAfter("/api/v2/").substringBefore('?')
                    .replace(Regex("/[0-9]+$"), "/*")
                val max = when (route) {
                    "search" -> 10
                    "galleries/*" -> 20
                    else -> 15
                }
                val times = requests.getOrPut(route) { ArrayDeque() }
                while (times.isNotEmpty() && now - times.first() >= 60_000) times.removeFirst()
                if (times.size >= max) {
                    val seconds = ((times.first() + 60_000 - now) / 1000 + 1).coerceIn(1, 60)
                    problem("请求频繁，请在 $seconds 秒后重试")
                }
                times.addLast(now)
            }
            nextRequest = now + if (api) 250 else 125
        }
        job.ensureActive()
        val connection = URL(url).openConnection() as HttpsURLConnection
        try {
            connection.instanceFollowRedirects = false
            connection.useCaches = false
            connection.connectTimeout = 12_000
            connection.readTimeout = 18_000
            connection.setRequestProperty("User-Agent", "NHShelf/1.0 (native Android reader)")
            connection.setRequestProperty("Accept", if (api) "application/json" else "image/*")
            when (val status = connection.responseCode) {
                200 -> Unit
                401, 403 -> problem("站点暂未允许访客访问，请稍后重试或返回书架")
                404 -> problem("站点没有找到该作品或图片")
                429 -> {
                    val seconds = connection.getHeaderField("Retry-After")?.toIntOrNull()?.coerceIn(1, 86400) ?: 60
                    limitedUntil = System.currentTimeMillis() + seconds * 1000L
                    problem("请求频繁，请在 $seconds 秒后重试")
                }
                else -> problem("站点请求失败（$status），请稍后重试")
            }
            if (connection.contentLengthLong > limit) problem("站点文件过大，已停止加载")
            if (api && connection.contentType?.contains("json", true) != true) problem(SiteData.INVALID)
            job.ensureActive()
            connection.inputStream.use(block)
        } finally {
            connection.disconnect()
        }
    }

    private suspend fun call(endpoint: String): JSONObject {
        val buffer = ByteArrayOutputStream()
        val job = currentCoroutineContext()
        val maxBytes = 6L * ComicArchive.MIB
        transfer("https://nhentai.net/api/v2/$endpoint", maxBytes) {
            copyBounded(it, buffer, maxBytes) { job.ensureActive() }
        }
        return JSONObject(buffer.toString("UTF-8"))
    }

    suspend fun listing(query: String, page: Int): Listing = withContext(Dispatchers.IO) {
        require(page >= 1 && query.length <= 512)
        val route = if (query.isBlank()) "galleries?page=$page&per_page=24"
        else "search?query=${URLEncoder.encode(query, "UTF-8")}&sort=date&page=$page"
        SiteData.list(call(route), page)
    }

    suspend fun detail(id: Int): Volume = withContext(Dispatchers.IO) {
        require(id > 0)
        SiteData.detail(call("galleries/$id?include=related"), id)
    }

    suspend fun <T> image(path: String, thumb: Boolean, decode: suspend (File) -> T): T {
        val relative = SiteData.path(path)
        val config = discovery.withLock {
            if (hosts == null || System.currentTimeMillis() >= expires) {
                hosts = call("cdn")
                expires = System.currentTimeMillis() + 7_200_000L
            }
            checkNotNull(hosts)
        }
        val pool = SiteData.servers(config.optJSONArray(if (thumb) "thumb_servers" else "image_servers"), thumb)
        val server = pool[relative.sumOf { it.code } % pool.size]
        val job = currentCoroutineContext()
        val file = File.createTempFile("media-", ".tmp", cacheDir)
        try {
            transfer("$server/$relative", ComicArchive.IMAGE) { input ->
                file.outputStream().use { out ->
                    copyBounded(input, out, ComicArchive.IMAGE) { job.ensureActive() }
                }
            }
            job.ensureActive()
            return decode(file)
        } finally {
            file.delete()
        }
    }
}
