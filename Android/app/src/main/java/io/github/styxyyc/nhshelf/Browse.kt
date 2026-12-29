package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import java.net.URI
import java.net.URLEncoder

internal data class GalleryLink(val id:Int,val page:Int?) {
    companion object {
        fun parse(raw:String): GalleryLink? {
            val text = raw.trim().removePrefix("#")
            text.toIntOrNull()?.takeIf { it>0 }?.let { return GalleryLink(it,null) }
            val uri = runCatching { URI(if (text.startsWith("nhentai.net/")) "https://$text" else text) }.getOrNull() ?: return null
            if (!uri.scheme.equals("https",true) || !uri.host.equals("nhentai.net",true) ||
                uri.userInfo != null || uri.port !in listOf(-1,443)) return null
            val match = Regex("""/g/([1-9][0-9]{0,9})(?:/([1-9][0-9]{0,4}))?/?""").matchEntire(uri.rawPath) ?: return null
            val id = match.groupValues[1].toIntOrNull() ?: return null
            val target = match.groupValues[2].toIntOrNull()
            if (target!=null && target>20000) return null
            return GalleryLink(id,target)
        }
    }
}

internal val tagGroups = linkedMapOf("tag" to "标签","artist" to "作者","group" to "社团",
    "category" to "类别","parody" to "系列","character" to "角色","language" to "语言")
internal data class SiteTag(val id:Int,val type:String,val name:String) {
    val value get() = "$type:$name"
    companion object {
        fun parse(data: JSONObject): SiteTag? {
            val id=data.optInt("id")
            val type=data.word("type")
            val name=data.word("name")
            return if(id>0 && type in tagGroups && name.isNotEmpty()) SiteTag(id,type,name) else null
        }
    }
}

internal data class TagPage(val tags:List<SiteTag>,val total:Int)

internal enum class Feed(val label:String,val sort:String="") {
    Latest("最新上架"), Search("搜索结果"), Hot("今日热门"), Day("日榜","popular-today"),
    Week("周榜","popular-week"), Month("月榜","popular-month"), All("总榜","popular"),
    Tag("标签作品"), Favorites("官网收藏"), Follow("关注更新");

    val ranked get() = sort.isNotEmpty() || this==Hot
    fun endpoint(keyword:String,page:Int): String {
        require(page in 1..100000 && keyword.length<=512)
        return when (this) {
            Latest -> "galleries?page=$page&per_page=24"
            Search -> "search?query=${URLEncoder.encode(keyword,"UTF-8")}&sort=date&page=$page"
            Hot -> "galleries/popular"
            Tag -> "galleries/tagged?tag_id=${keyword.toInt().also { require(it>0) }}&sort=date&per_page=24&page=$page"
            Favorites -> "favorites?sort=favorited&page=$page"
            Follow -> error("Resolve the subscriptions individually")
            else -> "search?query=pages%3A%3E0&sort=$sort&page=$page"
        }
    }
}

internal data class Narrow(
    val language:String="",val author:String="",val min:Int=0,val max:Int=0,val favorites:Int=0,
    val include:String="",val exclude:String="",val progress:Int=0,val shelf:Int=0,
) {
    val active get()=this!=Narrow()
    val needsTags get()=language.isNotEmpty()||author.isNotEmpty()||include.isNotEmpty()||exclude.isNotEmpty()
    fun accepts(book:Book,saved:Book?,blocked:Set<String> = emptySet()):Boolean {
        val m=book.info
        val languageNames=mapOf("中文" to "chinese","日文" to "japanese","英文" to "english")
        val lang=languageNames[language] ?: language
        if (lang.isNotEmpty() && !m.language.contains(lang,true) && !m.language.contains(language,true) &&
            !CorePage.matches(m.language,lang,true)) return false
        if (author.isNotBlank() && !m.author.contains(author.trim(),true)) return false
        if (book.count<min || (max>0 && book.count>max) || m.favorites<favorites) return false
        val tags=m.tags.map { it.lowercase() }
        fun terms(x:String)=x.split(',','，').map {it.trim().lowercase()}.filter(String::isNotBlank)
        fun found(q:String)=tags.any { it==q || it.substringAfter(':')==q }
        if (!terms(include).all(::found) || terms(exclude).any(::found) || blocked.any {found(it.lowercase())}) return false
        if(progress == 1 && (saved?.page ?: 0)>0 || progress == 2 && saved?.inProgress!=true ||
            progress == 3 && (saved==null || saved.page<saved.count)) return false
        return when(shelf) {
            1 -> saved?.notes?.favorite==true
            2 -> saved?.notes?.later==true
            3 -> saved?.notes?.bookmarks?.isNotEmpty()==true
            4 -> saved==null
            else -> true
        }
    }
    fun json()=JSONObject().put("lang",language).put("by",author).put("min",min).put("max",max)
        .put("likes",favorites).put("include",include).put("exclude",exclude).put("progress",progress).put("shelf",shelf)
    companion object {
        fun parse(j:JSONObject)=Narrow(j.word("lang"),j.word("by"),j.optInt("min"),j.optInt("max"),j.optInt("likes"),
            j.word("include"),j.word("exclude"),j.optInt("progress"),j.optInt("shelf"))
    }
}

internal data class Subscription(val name:String,val keyword:String,val feed:Feed,val filter:Narrow) {
    fun encode()=JSONObject().put("name",name).put("q",keyword).put("feed",feed.name).put("filter",filter.json())
    companion object {
        fun parse(json:JSONObject) = Subscription(json.word("name"),json.word("q",512),
            Feed.valueOf(json.getString("feed")),Narrow.parse(json.getJSONObject("filter")))
    }
}

internal fun Book.withTags(resolved:List<String>):Book {
    val tags=(info.tags+resolved).filter(String::isNotBlank).distinct()
    fun group(type:String)=tags.filter {it.startsWith("$type:")}.joinToString("、"){it.substringAfter(':')}
    return copy(info=info.copy(tags=tags,author=group("artist").ifEmpty {info.author},
        language=group("language").ifEmpty {info.language},series=group("parody").ifEmpty {info.series}))
}

internal data class Listing(
    val books:List<Book>,val page:Int,val pageCount:Int,val ranks:Map<String,Int> = emptyMap(),
    val tagIds:Map<String,List<Int>> = emptyMap(),val cached:Boolean=false
) {
    fun plus(other:Listing)=Listing((books+other.books).distinctBy {it.id},other.page,other.pageCount,
        other.ranks+ranks,tagIds+other.tagIds)
}
