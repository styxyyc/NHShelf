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
