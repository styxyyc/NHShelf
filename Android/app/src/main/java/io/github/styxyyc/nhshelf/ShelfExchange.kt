package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

private val galleryCover = Regex("^/?galleries/([^/]+)/[^/]+$")

internal fun Book.exchangeEdition(): String {
    val media = galleryCover.matchEntire(cover)?.groupValues?.get(1) ?: return "pages-$count"
    return if (media.length<=64 && media.all { it in '0'..'9' }) "media-$media-pages-$count" else ""
}

internal fun Book.withShelfPosition(position:Int,high:Int,favorite:Boolean,later:Boolean):Book {
    val next=notes.copy(favorite=favorite,later=later,furthest=high,
        offset=if (position==page) notes.offset else 0f)
    return copy(page=position,notes=next,opened=if (position==page) opened else if (position==0) 0L
        else System.currentTimeMillis())
}

/** Only public site identities are comparable across native libraries. */
internal class ShelfExchange(private val profile:String, private val device:String) {
    private fun empty() = JSONObject().put("version",1).put("profile",profile).put("records",JSONArray())

    private fun merge(a:String, b:String):String =
        CorePage.exchange(a.encodeToByteArray(), b.encodeToByteArray(), false)?.decodeToString()
            ?: problem("书架交换数据或归属不匹配")

    private fun rows(packet:String):Map<Triple<String,String,String>,JSONObject> {
        val list = JSONObject(packet).getJSONArray("records")
        return (0 until list.length()).map(list::getJSONObject).associateBy {
            Triple(it.getString("work"), it.getString("edition"), it.getString("field"))
        }
    }

    fun validated(packet: String): String = merge(empty().toString(), packet)

    fun capture(books:List<Book>, prior:String?):String {
        val base = prior ?: empty().toString()
        val previous = rows(base)
        val packet = empty()
        for (b in books.filter { it.online }) {
            fun set(field:String, edition:String, value:Any?) {
                val old = previous[Triple(b.id,edition,field)]
                val before = old?.opt("value")
                if (before is JSONObject && value is JSONObject) {
                    if (listOf("page","total","furthest").all { before.getInt(it)==value.getInt(it) }) return
                } else if (before.toString()==value.toString()) return
                packet.getJSONArray("records").put(JSONObject()
                    .put("work",b.id).put("edition",edition).put("field",field)
                    .put("device",device).put("revision",(old?.optLong("revision") ?: 0L)+1)
                    .put("value",value ?: JSONObject.NULL).put("extensions",old?.optJSONObject("extensions")))
            }
            set("favorite","work",true.takeIf { b.notes.favorite })
            set("later","work",true.takeIf { b.notes.later })
            val edition=b.exchangeEdition()
            if (edition.isNotEmpty() && b.count in 1..20000) set("reading",edition,if (b.page==0) null else JSONObject()
                .put("page",b.page).put("furthest",maxOf(b.page,b.notes.furthest)).put("total",b.count))
        }
        return merge(base,packet.toString())
    }

    fun receive(books:List<Book>, prior:String?, incoming:String):Pair<List<Book>,String> {
        val local = capture(books,prior)
        val merged = merge(local,incoming)
        val known = books.filter { it.online }.associateBy { it.id }
        val before = rows(prior ?: empty().toString())
        val records = rows(merged).filterKeys { (work,edition,field) ->
            val book = known[work] ?: return@filterKeys false
            edition == if (field=="reading") book.exchangeEdition() else "work"
        }
        val advanced = records.filter { (key,row) -> before[key]?.toString()!=row.toString() }
            .keys.map { it.first }.toSet()
        val changed = books.filter { it.online }.mapNotNull { b ->
            fun flag(key:String, current:Boolean) = records[Triple(b.id,"work",key)]?.optBoolean("value") ?: current
            val reading = records[Triple(b.id,b.exchangeEdition(),"reading")]
            val pos = reading?.optJSONObject("value")
            if (pos!=null && pos.getInt("total")!=b.count) problem("书籍版本不匹配")
            val page = if (reading==null) b.page else pos?.getInt("page") ?: 0
            val high = if (reading==null) b.notes.furthest else pos?.getInt("furthest") ?: 0
            b.withShelfPosition(page,high,flag("favorite",b.notes.favorite),flag("later",b.notes.later))
                .takeIf { it!=b || b.id in advanced }
        }
        return changed to empty().put("records",JSONArray(records.values)).toString()
    }
}
