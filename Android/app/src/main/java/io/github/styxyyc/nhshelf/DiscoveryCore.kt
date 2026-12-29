package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

internal object DiscoveryCore {
    private fun call(request:JSONObject):String =
        checkNotNull(CorePage.discovery(request.toString().encodeToByteArray())).decodeToString()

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

    fun explore(pool:List<Book>,seed:Book?):List<Book> {
        val books=pool.distinctBy {it.id}.filter {it.id!=seed?.id}
        if(seed==null) return books
        if(!CorePage.available) return books.sortedByDescending {it.info.tags.intersect(seed.info.tags.toSet()).size}
        fun traits(book:Book):JSONArray {
            val info=book.info
            val fields=List(5){JSONArray()}
            info.tags.forEach {tag->
                val i=when(tag.substringBefore(':',"")) {
                    "character"->1
                    "parody"->2
                    "artist"->3
                    "group"->4
                    else->0
                }
                fields[i].put(tag)
            }
            if(info.author.isNotBlank()) fields[3].put(info.author)
            if(info.series.isNotBlank()) fields[2].put(info.series)
            return JSONArray(fields)
        }
        val batch=JSONObject().put("op","score").put("mode",2).put("seed",traits(seed))
            .put("rows",JSONArray(books.map {JSONObject().put("terms",traits(it)).put("likes",it.info.favorites.coerceAtLeast(0))}))
        val scores=JSONArray(call(batch))
        return books.indices.sortedByDescending {scores.getJSONObject(it).getDouble("score")}.map(books::get)
    }
}
