package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

internal object DiscoveryCore {
    private fun call(request:JSONObject):String =
        checkNotNull(CorePage.discovery(request.toString().encodeToByteArray())).decodeToString()

    fun smart(books: List<Book>, rule: ShelfRule): List<Book> {
        check(CorePage.available)
        val ids = JSONArray(call(rule.request(books)))
        val byId = books.associateBy { it.id }
        return List(ids.length()) { byId.getValue(ids.getString(it)) }
    }

    fun window(first:Int,last:Int,total:Int,reverse:Boolean=false,explore:Boolean=false):Pair<List<Int>,Boolean> {
        if(first<0 || last !in first until total) return emptyList<Int>() to false
        if(!CorePage.available) return coverWindow(first,last,total,2,!reverse) to false
        val plan=JSONObject(call(JSONObject().put("op","prefetch").put("first",first).put("last",last)
            .put("total",total).put("reverse",reverse).put("explore",explore)))
        val indices=plan.getJSONArray("indices")
        return List(indices.length()){indices.getInt(it)} to plan.getBoolean("more")
    }

    fun filter(books:List<Book>,saved:Map<String,Book>,rule:Narrow,blocked:Set<String>):List<Book> {
        if(!CorePage.available || (rule.include.isBlank() && rule.exclude.isBlank() && blocked.isEmpty()))
            return books.filter { rule.accepts(it,saved[it.id],blocked) }
        fun terms(s:String)=s.split(',','，').map {it.trim().lowercase()}.filter(String::isNotBlank)
        val local=rule.copy(include="",exclude="")
        val rows=books.filter {local.accepts(it,saved[it.id])}
        val query=JSONObject().put("op","page").put("include",JSONArray(terms(rule.include)))
            .put("exclude",JSONArray(terms(rule.exclude)+blocked.map {it.lowercase()}))
            .put("rows",JSONArray(rows.map {book->JSONObject().put("tags",JSONArray(book.info.tags.map {it.lowercase()}))}))
        val kept=JSONArray(call(query))
        return List(kept.length()){rows[kept.getJSONArray(it).getInt(0)]}
    }

    private val kinds=listOf("tag","character","parody","artist","group")

    private fun traits(book:Book):JSONArray {
        val fields=List(5){JSONArray()}
        for(tag in book.info.tags) {
            val kind=kinds.indexOf(tag.substringBefore(':'))
            if(kind>=0 || ':' !in tag) fields[kind.coerceAtLeast(0)].put(tag.substringAfter(':').lowercase())
        }
        if(book.info.author.isNotBlank() && fields[3].length()==0) fields[3].put(book.info.author.lowercase())
        if(book.info.series.isNotBlank() && fields[2].length()==0) fields[2].put(book.info.series.lowercase())
        return JSONArray(fields)
    }

    fun topics(seed:Book?,favorites:List<Book>,known:Collection<SiteTag>,blocked:Set<String>):List<Int> {
        if(!CorePage.available || known.isEmpty()) return emptyList()
        val tags=known.associateBy {it.value}
        val rows=JSONArray()
        for(b in seed?.let {listOf(it)}?:favorites) {
            if(!b.online) continue
            val ids=JSONArray()
            for(value in b.info.tags.distinct()) {
                val tag=tags[value]?:continue
                val kind=kinds.indexOf(tag.type)
                if(kind>=0 && value.lowercase() !in blocked && tag.name.lowercase() !in blocked)
                    ids.put(JSONArray(listOf(tag.id,kind,500)))
            }
            rows.put(JSONObject().put("id",b.id).put("tags",ids).put("weight",1)
                .put("source",if(seed==null)"favorite" else "seed"))
        }
        if(rows.length()==0) return emptyList()
        val result=JSONArray(call(JSONObject().put("op","topics").put("mode",if(seed==null)1 else 2)
            .put("day",java.time.LocalDate.now().toEpochDay()).put("round",0).put("rows",rows)))
        return List(result.length()){result.getInt(it)}
    }

    fun explore(pool:List<Book>,seed:Book?,favorites:List<Book> = emptyList(),prefix:List<Book> = emptyList()):List<Book> {
        val seen=prefix.mapTo(hashSetOf()){it.id}
        val books=pool.distinctBy {it.id}.filter {it.id!=seed?.id && it.id !in seen}
        if(books.isEmpty() || seed==null && favorites.isEmpty()) return books
        if(!CorePage.available) return if(seed==null) books else books.sortedByDescending {it.info.tags.intersect(seed.info.tags.toSet()).size}
        fun row(b:Book)=JSONObject().put("id",b.id).put("terms",traits(b)).put("pages",b.count)
            .put("likes",b.info.favorites.coerceAtLeast(0))
        val batch=JSONObject().put("op","rank").put("mode",if(seed==null)1 else 2)
            .put("day",java.time.LocalDate.now().toEpochDay()).put("limit",minOf(books.size,24))
            .put("rows",JSONArray(books.map(::row))).put("favorites",JSONArray(favorites.map(::row)))
            .put("prefix",JSONArray(prefix.map(::traits)))
        if(seed!=null) batch.put("seed",traits(seed)).put("origin",seed.id)
        val selected=JSONArray(call(batch))
        val ordered=List(selected.length()){books[selected.getJSONObject(it).getInt("index")]}
        return (ordered+books).distinctBy {it.id}
    }

    fun related(book:Book,books:List<Book>):List<Book> {
        if(!CorePage.available || books.none {it.info.tags.isNotEmpty()}) return books
        val batch=JSONObject().put("op","score").put("mode",2).put("seed",traits(book))
            .put("rows",JSONArray(books.map {JSONObject().put("terms",traits(it)).put("related",true)}))
        val scores=JSONArray(call(batch))
        return books.indices.sortedByDescending {scores.getJSONObject(it).getDouble("score")}.map(books::get)
    }
}
