package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test

class BrowseTest {
    @Test fun parseNumberAndPageOnlyOnExpectedHost() {
        assertEquals(GalleryLink(72,null),GalleryLink.parse(" #72 "))
        assertEquals(GalleryLink(9,45),GalleryLink.parse("https://nhentai.net/g/9/45/?ref=app"))
        assertEquals(GalleryLink(9,null),GalleryLink.parse("nhentai.net/g/9/"))
        listOf("http://nhentai.net/g/99","https://nhentai.net.test/g/72/","0","https://name@nhentai.net/g/2",
            "https://nhentai.net/g/9/20001","https://nhentai.net:321/g/42").forEach { assertNull(GalleryLink.parse(it)) }
    }

    @Test fun keepRanksThroughExclusionAndAppend() {
        fun row(i:Int)=JSONObject().put("id",i).put("thumbnail","galleries/701/a.jpg").put("num_pages",20)
        fun page(n:Int,a:JSONArray)=SiteData.list(JSONObject().put("result",a).put("per_page",3).put("num_pages",4),n)
        val list=page(1,JSONArray().put(row(8)).put(row(5).put("blacklisted",true)).put(row(7)))
            .plus(page(2,JSONArray().put(row(7)).put(row(2))))
        assertEquals(listOf("8","7","2"),list.books.map {it.number})
        assertEquals(listOf(1,3,5),list.books.map {list.ranks[it.id]})
    }

    @Test fun mixTagsAndLocalStatus() {
        val b=Book("site-15","Example",13,info=Info(favorites=88))
            .withTags(listOf("artist:test","language:chinese","tag:dawn","tag:blue"))
        val f=Narrow("中文","Test",10,13,88,"dawn,tag:blue","spring",2,2)
        val saved=b.copy(page=3,notes=Notes(later=true))
        assertTrue(f.accepts(b,saved))
        assertFalse(f.accepts(b,null))
        assertFalse(f.accepts(b,saved,setOf("artist:test")))
        assertFalse(f.copy(favorites=89).accepts(b,saved))
        assertFalse(f.copy(exclude="dawn").accepts(b,saved))
        assertFalse(f.copy(progress=3).accepts(b,saved))
        val rule=Subscription("To read","books",Feed.Search,f)
        assertEquals(rule,Subscription.parse(JSONObject(rule.encode().toString())))
    }

    @Test fun resolveDetailTagsFavoriteAndSuggestions() {
        val data=JSONObject("""{"id":8,"title":{"pretty":"Demo"},"num_pages":1,"pages":[{"number":1,"path":"galleries/2/1.jpg"}],
            "cover":{"path":"galleries/2/1.jpg"},"tags":[{"type":"artist","name":"Test"},{"type":"language","name":"chinese"}],
            "is_favorited":true,"related":[{"id":5,"thumbnail":"galleries/9/t.jpg","num_pages":12}]}""")
        val v=SiteData.detail(data,8)
        assertEquals("Test",v.book.info.author)
        assertEquals("chinese",v.book.info.language)
        assertEquals("5",v.related.single().number)
        assertEquals(true,v.siteFavorite)
    }
}
