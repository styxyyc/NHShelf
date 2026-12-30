package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test

class ShelfRuleTest {
    private val books = listOf(
        Book("007", "未打开", 10),
        Book("本地🌙", "Ｍoon", 12, page = 2, info = Info(author = "青森", language = "ja")),
        Book("back", "回读", 10, notes = Notes(furthest = 7)),
        Book("done", "读完", 10, page = 10),
        Book("zero", "未知页数", 0)
    )

    @Test fun preservesProgressAndMetadata() {
        val rows = ShelfRule().request(books).getJSONArray("items")
        assertEquals(0, rows.getJSONObject(0).getInt("current"))
        assertEquals("青森", rows.getJSONObject(1).getString("author"))
        assertEquals(7, rows.getJSONObject(2).getInt("furthest"))
        assertTrue(rows.getJSONObject(3).getBoolean("finished"))
        assertFalse(rows.getJSONObject(4).getBoolean("finished"))
    }

    @Test fun namedRulesRoundTrip() {
        val rules = mapOf("日文" to ShelfRule("reading","森","ja",12), "新书" to ShelfRule("unread"))
        assertEquals(rules, ShelfRule.decode(ShelfRule.encode(rules)))
        assertTrue(ShelfRule.decode("{}").isEmpty())
        assertTrue(ShelfRule.decode("invalid").isEmpty())
    }

    @Test fun smartMapping() {
        assumeTrue(CorePage.available)
        val rows = listOf(
            Book("again","A",12,page=2,notes=Notes(furthest=12),info=Info(language="translated、Japanese")),
            Book("active","B",12,page=2,notes=Notes(furthest=6),info=Info(language="中文、zh-CN")),
            Book("both","C",12,info=Info(language="English、korean")),
            Book("none","D",12,info=Info(language="translated"))
        )
        fun ids(state:String, lang:String) = DiscoveryCore.smart(rows, ShelfRule(state, language=lang)).map { it.id }
        assertEquals(listOf("again"), ids("finished","ja"))
        assertEquals(listOf("active"), ids("reading","zh"))
        assertEquals(listOf("both"), ids("unread","multi"))
        assertEquals(listOf("none"), ids("unread","und"))
        assertEquals(listOf("again"), ids("finished"," 日文 "))
        assertEquals(listOf("both"), ids("unread","English、korean"))
        assertEquals("translated、Japanese",rows.first().info.language)
    }

    @Test fun completionEvidenceAndUnknownLabels() {
        val day = ReadingDay("2026-01-01",2,finishes=1)
        val rows = ShelfRule().request(listOf(
            Book("day","A",12,page=2,notes=Notes(days=listOf(day)),info=Info(language="Mystery")),
            Book("reset","B",12,notes=Notes(furthest=12,days=listOf(day))),
            Book("partial","C",12,page=2,info=Info(language="Japanese、Mystery"))
        )).getJSONArray("items")
        assertTrue(rows.getJSONObject(0).getBoolean("finished"))
        assertEquals("mystery", rows.getJSONObject(0).getString("language"))
        assertFalse(rows.getJSONObject(1).getBoolean("finished"))
        assertFalse(rows.getJSONObject(2).getBoolean("finished"))
        assertNotEquals("multi", rows.getJSONObject(2).getString("language"))
        val rule = ShelfRule(language="日文")
        assertEquals("日文",rule.json().getString("language"))
        assertEquals("ja",rule.request(emptyList()).getJSONObject("rule").getString("language"))
    }

    @Test fun nativeFilter() {
        assumeTrue(CorePage.available)
        fun ids(rule: ShelfRule) = DiscoveryCore.smart(books, rule).map { it.id }
        assertEquals(listOf("007","zero"), ids(ShelfRule("unread")))
        assertEquals(listOf("本地🌙","back"), ids(ShelfRule("reading")))
        assertEquals(listOf("done"), ids(ShelfRule("finished")))
        assertEquals(listOf("本地🌙"), ids(ShelfRule("reading","moon","JA",12)))
        assertEquals(listOf("本地🌙"), ids(ShelfRule(query = "森")))
        assertTrue(ids(ShelfRule(minPages = 13)).isEmpty())
    }
}
