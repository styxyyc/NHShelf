package io.github.styxyyc.nhshelf

import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class SiteRulesTest {
    @Test fun userAndKeyMustHaveExpectedFormat() {
        assertEquals("example",SiteRules.credential(" Authorization: Key example  "))
        assertEquals(50L,SiteRules.profile(JSONObject("""{"id":50,"username":"QA"}""")).id)
        listOf(" ","bad\nkey","a b","x".repeat(513)).forEach {input->
            assertThrows(ReadingError::class.java) {SiteRules.credential(input)}
        }
        assertThrows(ReadingError::class.java) {SiteRules.profile(JSONObject("""{"id":1}"""))}
    }
    @Test fun grantsExpireAndStayOnAllowedHosts() {
        val good="https://file.nhentai.net/book.cbz?test=1"
        val grant=JSONObject().put("url",good).put("expires_at",101)
        assertEquals(good,SiteRules.grant(grant,100))
        assertThrows(ReadingError::class.java) {SiteRules.grant(grant,101)}
        assertEquals("https://nhentai.net/avatar/thumb.jpg",SiteRules.publicFile("/avatar/thumb.jpg",true))
        listOf("https://badnhentai.net/file","https://nhentai.net/api/v2/user","http://cdn.nhentai.net/file",
            "https://nhentai.net/%2e%2e/1","https://nhentai.net@bad.test/book","https://cdn.nhentai.net:8080/file",
            "https://nhentai.net/image#other").forEach {raw->assertThrows(ReadingError::class.java){SiteRules.publicFile(raw)}}
    }
    @Test fun favoriteWritesRequireConfirmation() {
        assertNull(SiteRules.confirmed("",true))
        assertNull(SiteRules.confirmed("""{"success":true}""",false))
        assertEquals(true,SiteRules.confirmed("""{"favorited":true}""",null))
        assertEquals(false,SiteRules.confirmed("""{"is_favorited":false}""",false))
        listOf("""{"favorited":false}""","""{"success":false}""","""{"error":"failed"}""","{}","?").forEach {
            assertThrows(ReadingError::class.java){SiteRules.confirmed(it,true)}
        }
        assertThrows(ReadingError::class.java){SiteRules.confirmed("",null)}
    }
    @Test fun preserveLocalProgressAndSeparateFavorites() {
        val a=Book("site-1","One",10,page=3,notes=Notes(favorite=true,siteOrder=0))
        val b=Book("site-2","Two",15,page=6,notes=Notes(bookmarks=setOf(2),siteOrder=1))
        val c=Book("site-3","Three",3)
        val merged=mergeFavorites(listOf(a,b),listOf(c,b.copy(page=0,notes=Notes())))
        assertEquals(listOf(0,1,-1),merged.map {it.notes.siteOrder})
        assertTrue(merged.last().notes.favorite)
        assertEquals(b,merged[1])
        assertThrows(ReadingError::class.java){mergeFavorites(listOf(a,b),listOf(c,c))}
    }
}
