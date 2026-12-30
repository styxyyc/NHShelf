package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject

internal data class RulePreview(val additions: Map<String, ShelfRule>, val conflicts: Int, val unsupported: Int)

internal object RuleExchange {
    const val LIMIT = 4 * 1024 * 1024
    private val fields = setOf("name", "state", "query", "language", "minPages", "multiOnly")

    private fun valid(name: String, rule: ShelfRule): Boolean =
        name.isNotBlank() && name.length <= 28 && name.none { it.isISOControl() } &&
        rule.query.length <= 120 && rule.query.none { it.isISOControl() } &&
        rule.language in setOf("", "zh", "ja", "en", "ko", "multi", "und") &&
        rule.state in smartStates && rule.minPages in 0..20000

    fun portable(rules: Map<String, ShelfRule>): Map<String, ShelfRule> {
        val names = mutableSetOf<String>()
        return rules.filter { (name, rule) ->
            valid(name, rule.copy(language = rule.smartLanguage())) && names.add(name.trim().lowercase())
        }
    }

    fun export(rules: Map<String, ShelfRule>): String {
        val rows = JSONArray()
        portable(rules).forEach { (name, rule) ->
            rows.put(rule.json().put("language", rule.smartLanguage()).put("name", name.trim()).put("multiOnly", false))
        }
        return JSONObject().put("version", 1).put("rules", rows).toString()
    }

    private fun parse(row: JSONObject): ShelfRule? {
        if (row.length() != fields.size || !fields.all(row::has) || row.opt("multiOnly") != false) return null
        val state = row.opt("state") as? String ?: return null
        val query = row.opt("query") as? String ?: return null
        val language = row.opt("language") as? String ?: return null
        val pages = (row.opt("minPages") as? Number)?.toDouble() ?: return null
        if (state !in smartStates || pages !in 0.0..20000.0 || pages % 1 != 0.0) return null
        return ShelfRule(state, query, language, pages.toInt())
    }

    fun preview(text: String, existing: Set<String>): RulePreview {
        val doc = JSONObject(text.removePrefix("\uFEFF"))
        require(doc.length() == 2 && (doc.opt("version") as? Number)?.toDouble() == 1.0)
        val rows = doc.getJSONArray("rules")
        val additions = linkedMapOf<String, ShelfRule>()
        val names = existing.mapTo(mutableSetOf()) { it.trim().lowercase() }
        var conflicts = 0
        var unsupported = 0
        for (i in 0 until rows.length()) {
            val row = rows.optJSONObject(i)
            val raw = row?.opt("name") as? String
            val name = raw?.trim().orEmpty()
            val rule = row?.let(::parse)
            when {
                rule == null || raw == null || !valid(raw, rule) -> unsupported++
                !names.add(name.lowercase()) -> conflicts++
                else -> additions[name] = rule
            }
        }
        return RulePreview(additions, conflicts, unsupported)
    }
}
