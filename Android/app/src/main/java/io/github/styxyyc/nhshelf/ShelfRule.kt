package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

internal val smartStates = listOf("all", "unread", "reading", "finished")

internal data class ShelfRule(
    val state: String = "all", val query: String = "", val language: String = "", val minPages: Int = 0
) {
    fun json(): JSONObject = JSONObject().put("state", state).put("query", query)
        .put("language", language).put("minPages", minPages)

    fun request(books: List<Book>): JSONObject {
        val rows = JSONArray()
        for (book in books) rows.put(JSONObject()
            .put("id", book.id).put("title", book.title).put("author", book.info.author)
            .put("language", book.info.language).put("pages", book.count)
            .put("current", book.page).put("furthest", book.notes.furthest)
            .put("finished", book.count > 0 && book.page >= book.count)
            .put("multi", false)) // Android has no edition grouping. Never offer multiOnly.
        return JSONObject().put("op", "smart").put("items", rows).put("rule", json())
    }

    companion object {
        fun encode(rules: Map<String, ShelfRule>): String = JSONObject().apply {
            rules.forEach { (name, rule) -> put(name, rule.json()) }
        }.toString()

        fun decode(raw: String): Map<String, ShelfRule> = runCatching {
            val data = JSONObject(raw)
            buildMap {
                for (name in data.keys()) {
                    val r = data.getJSONObject(name)
                    val state = r.getString("state")
                    if (state in smartStates) put(name, ShelfRule(state, r.getString("query"),
                        r.getString("language"), r.getInt("minPages")))
                }
            }
        }.getOrDefault(emptyMap())
    }
}
