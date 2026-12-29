package io.github.styxyyc.nhshelf

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.net.URLEncoder
import java.io.IOException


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
        val ranks=mutableMapOf<String,Int>()
        val ids=mutableMapOf<String,List<Int>>()
        val size=data.optInt("per_page",25).coerceIn(1,1000)
        val rows = buildList {
            for (index in 0 until result.length()) {
                val row = result.getJSONObject(index)
                if (row.optBoolean("blacklisted")) continue
                val number = row.number("id")
                val count = row.optInt("num_pages", 0)
                if (count !in 0..20000) problem(INVALID)
                val title = row.optString("english_title").clean()
                    .ifBlank { row.optString("japanese_title").clean() }.ifBlank { "#$number" }
                val id="site-$number"
                if (id in ranks) continue
                ranks[id]=(page-1)*size+index+1
                val raw=row.optJSONArray("tag_ids")
                if (raw!=null) ids[id]=(0 until minOf(500,raw.length())).map {raw.optInt(it)}.filter {it>0}
                add(Book(id,title,count,cover=path(row.getString("thumbnail")),
                    info=Info(favorites=row.optInt("num_favorites").coerceAtLeast(0))))
            }
        }
        return Listing(rows, page, total.coerceIn(1,100000),ranks,ids)
    }

    fun detail(data: JSONObject, id: Int,known:Map<Int,SiteTag> = emptyMap()): Volume {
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
        val resolved=(0 until minOf(tags.length(),500)).mapNotNull { index ->
            val item=tags.optJSONObject(index) ?: return@mapNotNull null
            val type=item.word("type")
            val name=item.word("name")
            if(type in tagGroups && name.isNotEmpty()) "$type:$name" else null
        }
        val related=data.optJSONArray("related")?.let { rows ->
            runCatching {
                val related=list(JSONObject().put("result",rows),1)
                related.books.filterNot {it.id=="site-$id"}.map { b ->
                    b.withTags(related.tagIds[b.id].orEmpty().mapNotNull { known[it]?.value })
                }
            }.getOrDefault(emptyList())
        }.orEmpty()
        val book=Book("site-$id",title,count,artist,path(cover.getString("path")),
            info=Info(favorites=data.optInt("num_favorites").coerceAtLeast(0))).withTags(resolved)
        return Volume(book,pages,related,if(data.has("is_favorited")) data.optBoolean("is_favorited") else null)
    }
}

/** Credentials are restricted to the site's API. Never send them to media hosts or redirects. */
internal class Catalog(private val cacheDir: File, private val connected:()->Boolean = {true},
                       private val retainMedia:()->Boolean={false},
                       private val network:SiteNetwork=SiteNetwork(),
                       private val accessKey:()->String? = {null}) {
    val media=MediaCache(cacheDir)
    fun keepsImages()=retainMedia()
    private val latestFile=File(cacheDir,"guest-latest-v1.json")
    suspend fun previewLatest():Listing?=withContext(Dispatchers.IO) {
        if(accessKey()!=null || !retainMedia() || !latestFile.isFile ||
            System.currentTimeMillis()-latestFile.lastModified() !in 0..86400000L) return@withContext null
        runCatching { SiteData.list(JSONObject(latestFile.readText()),1).copy(cached=true) }.getOrNull()
    }
    fun clearLatest() { latestFile.delete() }
    private val tags = java.util.concurrent.ConcurrentHashMap<Int,SiteTag>()
    private val listings = android.util.LruCache<String,Pair<Long,Listing>>(24)
    fun knownTags()=tags.values.toList()
    fun forget() { listings.evictAll(); tags.clear() }
    private val throttle = Mutex()
    private val mediaThrottle = Mutex()
    private var nextMedia = 0L
    private var nextRequest = 0L
    private var nextFavorites = 0L
    fun cooldown()=(limitedUntil-System.currentTimeMillis()).coerceAtLeast(0L)
    private val requests = mutableMapOf<String, ArrayDeque<Long>>()
    @Volatile private var limitedUntil = 0L
    private val discovery = Mutex()
    private var hosts: JSONObject? = null
    private var expires = 0L

    private suspend fun transfer(url: String, limit: Long, method:String="GET", credential:String?=null,
                                 allowMirror:Boolean=true, block: (InputStream) -> Unit) {
        val job = currentCoroutineContext()
        if(!connected()) problem("当前没有网络连接，请联网后重试")
        val api = url.startsWith("https://nhentai.net/api/v2/")
        (if(api) throttle else mediaThrottle).withLock {
            val wait = limitedUntil - System.currentTimeMillis()
            if (wait > 0) problem("请求频繁，请在 ${wait / 1000 + 1} 秒后重试")
            val favoriteList=url.startsWith("https://nhentai.net/api/v2/favorites?")
            val start=if(!api) nextMedia else if(favoriteList) maxOf(nextRequest,nextFavorites) else nextRequest
            delay((start - System.currentTimeMillis()).coerceAtLeast(0))
            val now = System.currentTimeMillis()
            if (api) {
                val route = url.substringAfter("/api/v2/").substringBefore('?')
                    .replace(Regex("/[0-9]+(?=/|$)"), "/*")
                val window=if(route=="galleries/*/download") 301000L else 60000L
                if(favoriteList) nextFavorites=now+1200L
                val max = when (route) {
                    "search" -> 10
                    "galleries/*" -> 20
                    "galleries/*/download" -> 7
                    "favorites" -> 25
                    "user" -> 45
                    else -> 15
                }
                val times = requests.getOrPut(route) { ArrayDeque() }
                while (times.isNotEmpty() && now - times.first() >= window) times.removeFirst()
                if (times.size >= max) {
                    val seconds = ((times.first() + window - now) / 1000 + 1).coerceIn(1, 301)
                    problem("请求频繁，请在 $seconds 秒后重试")
                }
                times.addLast(now)
            }
            if(api) nextRequest=now+250 else nextMedia=now+125
        }
        job.ensureActive()
        require(method in listOf("GET","POST","DELETE"))
        if(credential!=null) require(api && credential.length in 1..1024 && credential.all { it.code in 33..126 })
        fun consume(track:(okhttp3.Call)->Unit) {
            network.open(url,method,credential,api,allowMirror,track).use { connection ->
                when (val status = connection.code) {
                    200, 201 -> Unit
                    204 -> if(method!="GET") return else problem(SiteData.INVALID)
                    401, 403 -> problem(if(credential!=null) "账号未获授权，请检查访问密钥和站点权限" else "站点暂未允许访客访问，请稍后重试或返回书架")
                    404 -> problem("站点没有找到该作品或图片")
                    429 -> {
                        val seconds = connection.header("Retry-After")?.toIntOrNull()?.coerceIn(1, 86400) ?: 60
                        limitedUntil = System.currentTimeMillis() + seconds * 1000L
                        problem("请求频繁，请在 $seconds 秒后重试")
                    }
                    else -> problem("站点请求失败（$status），请稍后重试")
                }
                if ((connection.body?.contentLength() ?: -1L) > limit) problem("站点文件过大，已停止加载")
                if (api && method=="GET" && connection.header("Content-Type")?.contains("json", true) != true) problem(SiteData.INVALID)
                job.ensureActive()
                (connection.body ?: problem(SiteData.INVALID)).byteStream().use(block)
            }
        }
        if(api || method!="GET") return consume {}
        kotlinx.coroutines.suspendCancellableCoroutine<Unit> { continuation ->
            val active=java.util.concurrent.atomic.AtomicReference<okhttp3.Call>()
            continuation.invokeOnCancellation { active.get()?.cancel() }
            continuation.resumeWith(runCatching {
                consume { call ->
                    active.set(call)
                    if(!continuation.isActive) call.cancel()
                }
            })
        }
    }

    private suspend fun body(endpoint: String, method:String = "GET", key:String? = accessKey()):String {
        if(!endpoint.matches(Regex("[a-z0-9/-]+(?:[?][^#]*)?"))) problem("请求地址无效")
        val buffer = ByteArrayOutputStream()
        val job = currentCoroutineContext()
        val maxBytes = 6L * ComicArchive.MIB
        transfer("https://nhentai.net/api/v2/$endpoint", maxBytes,method,key) {
            copyBounded(it, buffer, maxBytes) { job.ensureActive() }
        }
        return buffer.toString("UTF-8")
    }

    suspend fun listing(feed: Feed, query:String, page:Int, refresh:Boolean=false):Listing = withContext(Dispatchers.IO) {
        val route=feed.endpoint(query,page)
        val now=android.os.SystemClock.elapsedRealtime()
        val key=route+"@"+java.time.LocalDate.now()
        if(!refresh && feed!=Feed.Favorites) {
            listings.get(key)?.takeIf { now-it.first < 180000L }?.let { return@withContext it.second }
        }
        if(feed==Feed.Favorites && accessKey()==null) problem("请先连接站点账号")
        val saveLatest=feed==Feed.Latest && page==1 && query.isBlank() && accessKey()==null && retainMedia()
        val raw:String
        val json:JSONObject
        val result:Listing
        try {
            raw=body(route)
            // Ranked lists and account reconciliation need original row positions and counts.
            val parsed = if (CorePage.available && feed!=Feed.Favorites && (!feed.ranked || feed==Feed.Hot))
                CorePage.listing(raw.encodeToByteArray(),feed==Feed.Hot) else null
            json=if(parsed!=null) JSONObject(parsed.decodeToString())
                else if(feed==Feed.Hot) JSONObject().put("result",JSONArray(raw)) else JSONObject(raw)
            result=SiteData.list(json,page)
        } catch(e:Exception) {
            currentCoroutineContext().ensureActive()
            if(e is ReadingError && e.message!=SiteData.INVALID && connected()) throw e
            if(saveLatest && retainMedia() && latestFile.isFile &&
                System.currentTimeMillis()-latestFile.lastModified() in 0..86400000L) {
                val cached=runCatching { SiteData.list(JSONObject(latestFile.readText()),1) }.getOrNull()
                if(cached!=null) return@withContext cached.copy(cached=true)
            }
            throw e
        }
        if(saveLatest && result.books.isNotEmpty() && retainMedia()) runCatching {
            val tmp=File.createTempFile("latest-",".tmp",cacheDir)
            try {
                tmp.writeText(raw)
                if(retainMedia()) tmp.renameTo(latestFile)
            } finally { tmp.delete() }
        }
        if(feed==Feed.Favorites) {
            if(!json.has("num_pages") || page>result.pageCount || result.books.size!=json.getJSONArray("result").length() ||
                (result.pageCount>1 && result.books.isEmpty())) problem("站点收藏列表不完整，已保留原记录")
        } else listings.put(key,now to result)
        result
    }

    suspend fun enriched(rows:Listing):Listing = withContext(Dispatchers.IO) {
        val missing=rows.tagIds.values.flatten().distinct().filterNot { tags.containsKey(it) }
        missing.chunked(100).forEach { batch ->
            val data=JSONArray(body("tags/ids?ids="+batch.joinToString(","),key=null))
            for (i in 0 until minOf(data.length(),1000)) {
                val tag=data.optJSONObject(i)?.let(SiteTag::parse) ?: continue
                if(tag.id in batch) tags[tag.id]=tag
            }
        }
        rows.copy(books=rows.books.map { b -> b.withTags(rows.tagIds[b.id].orEmpty().mapNotNull { tags[it]?.value }) })
    }

    suspend fun directory(type:String,page:Int): TagPage = withContext(Dispatchers.IO) {
        require(type in tagGroups && page in 1..100000)
        val json = JSONObject(body("tags/$type?sort=popular&page=$page&per_page=36",key=null))
        val raw=json.getJSONArray("result")
        if(raw.length()>1000) problem(SiteData.INVALID)
        val entries=(0 until raw.length()).mapNotNull { index ->
            val item=raw.getJSONObject(index)
            if(!item.has("type")) item.put("type",type)
            SiteTag.parse(item)?.also {tags[it.id]=it}
        }
        TagPage(entries.distinctBy {it.id},json.optInt("num_pages",1).coerceIn(1,100000))
    }

    suspend fun detail(id: Int): Volume = withContext(Dispatchers.IO) {
        require(id > 0)
        val key=accessKey()
        val include=if(key!=null) "related,favorite" else "related"
        val data=JSONObject(body("galleries/$id?include=$include",key=key))
        data.optJSONArray("tags")?.let { rows ->
            for(i in 0 until minOf(rows.length(),500))
                rows.optJSONObject(i)?.let(SiteTag::parse)?.also { tags[it.id]=it }
        }
        SiteData.detail(data,id,tags)
    }

    suspend fun profile(key:String?=null):Profile=withContext(Dispatchers.IO) {
        val token=key ?: accessKey() ?: problem("请先连接站点账号")
        SiteRules.profile(JSONObject(body("user",key=token)))
    }

    suspend fun avatar(profile:Profile,dest:File)=withContext(Dispatchers.IO) {
        if(profile.avatar.isBlank()) return@withContext
        val tmp=File.createTempFile("avatar-",".tmp",cacheDir)
        try {
            val limit=4L*ComicArchive.MIB
            transfer(SiteRules.publicFile(profile.avatar,relative=true),limit) {input->
                tmp.outputStream().use {copyBounded(input,it,limit)}
            }
            val dimensions=tmp.inputStream().use(ImageDecoder::bounds)
            val bitmap=tmp.inputStream().use {ImageDecoder.decode(it,dimensions,240)}
            try {dest.outputStream().use {bitmap.compress(android.graphics.Bitmap.CompressFormat.PNG,95,it)}}
            finally {bitmap.recycle()}
        } finally {tmp.delete()}
    }

    suspend fun favorite(id:Int,desired:Boolean?=null):Boolean=withContext(Dispatchers.IO) {
        require(id>0)
        val key=accessKey() ?: problem("请先连接站点账号")
        val path="galleries/$id/favorite"
        val method=when(desired){true->"POST";false->"DELETE";null->"GET"}
        val response=SiteRules.confirmed(body(path,method,key),desired)
        if(response!=null) response else {
            val state=SiteRules.confirmed(body(path,"GET",key),null)
            if(state!=desired || state==null) problem("站点未确认收藏状态，请重新检查")
            state
        }
    }

    suspend fun download(id:Int,target:File,check:()->Unit,progress:(Long)->Unit)=withContext(Dispatchers.IO) {
        require(id>0)
        val key=accessKey() ?: problem("请先连接站点账号")
        check()
        val grant=JSONObject(body("galleries/$id/download?format=cbz","POST",key))
        val file=SiteRules.grant(grant,System.currentTimeMillis()/1000)
        val job=currentCoroutineContext()
        check()
        transfer(file,ComicArchive.ARCHIVE) {input->
            target.outputStream().use { out->
                copyBounded(input,out,ComicArchive.ARCHIVE) {bytes->job.ensureActive();check();progress(bytes)}
            }
        }
    }

    private val coverTransfers=Semaphore(5)

    suspend fun <T> image(path: String, thumb: Boolean, cover:Boolean=false, session:ReaderSession?=null, decode: suspend (File) -> T): T {
        val relative = SiteData.path(path)
        return media.load("$thumb/$relative",retainMedia,{ file ->
            if(cover) coverTransfers.withPermit { fetchImage(relative,thumb,file) }
            else fetchImage(relative,thumb,file)
        },decode,session)
    }

    private suspend fun fetchImage(relative:String,thumb:Boolean,file:File) {
        val builtIn = network.builtInMedia(thumb)
        val pool = builtIn ?: discovery.withLock {
            if (hosts == null || System.currentTimeMillis() >= expires) {
                hosts = JSONObject(body("cdn",key=null))
                expires = System.currentTimeMillis() + 7_200_000L
            }
            SiteData.servers(checkNotNull(hosts).optJSONArray(if (thumb) "thumb_servers" else "image_servers"), thumb)
        }
        val start = if(builtIn!=null) 0 else relative.sumOf { it.code } % pool.size
        val job = currentCoroutineContext()
        val attempts=minOf(pool.size,3)
        for(index in 0 until attempts) {
            job.ensureActive()
            val server=pool[(start+index)%pool.size]
            try {
                transfer("$server/$relative", ComicArchive.IMAGE,allowMirror=index==attempts-1) { input ->
                    file.outputStream().use { out ->
                        copyBounded(input, out, ComicArchive.IMAGE) { job.ensureActive() }
                    }
                }
                break
            } catch(e:IOException) {
                if(index==attempts-1) throw e
            }
        }

    }
}
