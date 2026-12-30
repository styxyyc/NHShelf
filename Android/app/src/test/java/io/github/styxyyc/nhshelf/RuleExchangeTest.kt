package io.github.styxyyc.nhshelf

import java.io.File
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class RuleExchangeTest {
    private val sample = File("../../Core/samples/smart/named-rules.json").readText()

    @Test fun previewThenRoundTrip() {
        val old = mapOf("未读作品" to ShelfRule("finished"))
        val plan = RuleExchange.preview(sample, old.keys)
        assertEquals(1, plan.conflicts)
        assertEquals(1, plan.unsupported)
        assertEquals(listOf("日文在读","已读中文"),plan.additions.keys.toList())
        assertEquals(1,old.size)
        val next = old + plan.additions
        assertEquals("finished",next.getValue("未读作品").state)
        assertEquals(ShelfRule("reading","月🌙","ja",12),next["日文在读"])
        val data = RuleExchange.export(next)
        assertEquals(next,RuleExchange.preview(data,emptySet()).additions)
        assertEquals(3,RuleExchange.preview(data,next.keys).conflicts)
    }

    @Test fun unsupportedAndDuplicateRows() {
        val doc = JSONObject(sample)
        val rows = doc.getJSONArray("rules")
        rows.put(rows.getJSONObject(0))
        rows.getJSONObject(1).put("path","synthetic")
        rows.getJSONObject(2).put("minPages",-1)
        val plan = RuleExchange.preview(doc.toString(),emptySet())
        assertEquals(1,plan.conflicts)
        assertEquals(3,plan.unsupported)
        assertEquals(setOf("未读作品"),plan.additions.keys)
        assertThrows(Exception::class.java) { RuleExchange.preview(doc.put("version",2).toString(),emptySet()) }
    }

    @Test fun windowsSample() {
        val data = File("../../Core/samples/smart/windows-rules.json").readText()
        val plan = RuleExchange.preview(data,emptySet())
        assertEquals(mapOf("English" to ShelfRule("unread",language="en",minPages=1)),plan.additions)
        assertEquals(1,plan.unsupported)
        val again = RuleExchange.preview(data,setOf("  eNGLish "))
        assertTrue(again.additions.isEmpty())
        assertEquals(1,again.conflicts)
        val file = JSONObject(data)
        val rows = file.getJSONArray("rules")
        rows.put(JSONObject(rows.getJSONObject(1).toString()).put("name"," english "))
        assertEquals(1,RuleExchange.preview(file.toString(),emptySet()).conflicts)
        val mixed = mapOf("English" to ShelfRule(), " english " to ShelfRule("reading"),
            "invalid" to ShelfRule(minPages=20001), "unknown" to ShelfRule(language="Mystery"))
        assertEquals(setOf("English"),RuleExchange.portable(mixed).keys)
    }

    @Test fun onlyPortableFields() {
        val doc = JSONObject(RuleExchange.export(mapOf("测试" to ShelfRule(language="日文"))))
        assertEquals(setOf("version","rules"),doc.keys().asSequence().toSet())
        val row = doc.getJSONArray("rules").getJSONObject(0)
        assertEquals(setOf("name","state","query","language","minPages","multiOnly"),row.keys().asSequence().toSet())
        assertEquals("ja",row.getString("language"))
        assertFalse(row.getBoolean("multiOnly"))
    }
}
