package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

internal val smartStates = listOf("all", "unread", "reading", "finished")

private fun languageCode(raw: String): String = when (val value = raw.trim().lowercase()) {
    "zh", "zh-cn", "zh-hans", "zh-hant", "zh-tw", "zh-hk", "chinese", "中文", "简体中文", "繁体中文", "繁體中文" -> "zh"
    "ja", "jp", "ja-jp", "jpn", "japanese", "日文", "日本語" -> "ja"
    "en", "eng", "en-us", "en-gb", "english", "英文" -> "en"
    "ko", "ko-kr", "kor", "korean", "韩文" -> "ko"
    "多语言" -> "multi"
    "未知", "unknown", "n/a" -> "und"
    else -> value
}

private fun bookLanguage(raw: String): String {
    val codes = raw.split('、', ',', '，').map(::languageCode)
        .filterNot { it in listOf("", "translated", "translation", "rewrite", "original", "und") }.distinct()
    if (codes.isEmpty()) return "und"
    if (codes.size == 1) return codes.first()
    if ("multi" in codes || codes.count { it in listOf("zh", "ja", "en", "ko") } > 1) return "multi"
    return codes.joinToString("、") // Unrecognized labels cannot establish another language.
}

private fun Book.smartFinished(): Boolean {
    // Batch "mark unread" resets page but can leave old high-water marks and day counts.
    if (page <= 0) return false
    return (count > 0 && (page == count || notes.furthest == count)) ||
        notes.days.any { it.finishes > 0 }
}

internal data class ShelfRule(
    val state: String = "all", val query: String = "", val language: String = "", val minPages: Int = 0
) {
    fun smartLanguage(): String = if (language.any { it in "、,，" }) bookLanguage(language) else languageCode(language)

    fun json(): JSONObject = JSONObject().put("state", state).put("query", query)
        .put("language", language).put("minPages", minPages)

    fun request(books: List<Book>): JSONObject {
        val rows = JSONArray()
        for (book in books) rows.put(JSONObject()
            .put("id", book.id).put("title", book.title).put("author", book.info.author)
            .put("language", bookLanguage(book.info.language)).put("pages", book.count)
            .put("current", book.page).put("furthest", book.notes.furthest)
            .put("finished", book.smartFinished())
            .put("multi", false)) // Android has no edition grouping. Never offer multiOnly.
        return JSONObject().put("op", "smart").put("items", rows).put("rule", json().put("language", smartLanguage()))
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
