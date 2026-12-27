package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Test

class VersionTest {
    private val a=Book("local-1","A",20,page=7)
    private val b=Book("mount-2","B",18,page=3)
    @Test fun separateProgressMappedPreviewAndSplit() {
        val (x,y)=a.linkVersion(b,10)
        assertEquals(7,x.page);assertEquals(3,y.page)
        assertEquals(10,x.alignedPage(y))
        assertEquals(1,y.alignedPage(x))
        assertEquals(18,x.copy(page=20).alignedPage(y))
        val books=listOf(x,y)
        assertEquals(1,books.foldVersions(true).size)
        assertEquals(2,books.foldVersions(false).size)
        assertTrue(x.unlink(books).all {it.notes.group.isEmpty() && it.notes.alignment==0})
    }
    @Test fun alignWithExistingGroup() {
        val (x,y)=a.linkVersion(b,10)
        val z=Book("site-5","C",26,page=4).linkVersion(y,12).single()
        assertEquals(x.notes.group,z.notes.group)
        assertEquals(9,z.alignedPage(x))
        assertEquals(1,y.unlink(listOf(x,y,z)).size)
        assertThrows(IllegalArgumentException::class.java){x.linkVersion(y,19)}
    }
}
