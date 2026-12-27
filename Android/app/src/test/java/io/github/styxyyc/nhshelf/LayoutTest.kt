package io.github.styxyyc.nhshelf

import org.junit.Assert.*
import org.junit.Test

class LayoutTest {
    @Test fun spreadLocationsStayReversibleAndWidePagesRemainSingle() {
        val wide = setOf(4,7)
        for(count in 1..32) for (cover in listOf(true,false)) for (start in 0..1) {
            val style = ReaderStyle(layout=2,coverAlone=cover,pairStart=start)
            val frames = readingSpreads(count,true,style,wide)
            assertEquals((1..count).toList(),frames.flatMap { it.toList() })
            for(n in 1..count) {
                val frame=frames[frames.positionOf(n)]
                assertTrue(n in frame)
                if(n in wide || (cover && n==1)) assertEquals(n..n,frame)
            }
        }
    }

    @Test fun perBookStylesSurviveAndBadImportsClampToSafeValues() {
        val style=ReaderStyle(layout=3,right=true,brightness=78,dim=15,interval=2,trim=true,prefetch=3)
        assertEquals(style,ReaderStyle.parse(style.encode()))
        assertTrue(style.dual(true))
        assertFalse(style.dual(false))
        val junk=ReaderStyle.parse("""{"layout":500,"pre":-3,"dim":1234}""")
        assertEquals(3,junk.layout)
        assertEquals(0,junk.prefetch)
        assertEquals(70,junk.dim)
        assertEquals(ReaderStyle(),ReaderStyle.parse("bad"))
    }

    @Test fun trimAndPanelOrderingUseOnlyWhiteSpace() {
        fun picture(x:Int,y:Int) = if(x<12 || x>187 || y<18 || y>281 || x in 96..104 || y in 146..154)
            -1 else 0xff555555.toInt()
        val trimmed = panelRegions(200,300,true,false,false,::picture)
        assertEquals(1,trimmed.size)
        assertTrue(trimmed.first().left in 9..12 && trimmed.first().top in 14..18)
        val pages=panelRegions(200,300,true,true,true,::picture)
        assertEquals(4,pages.size)
        assertTrue(pages[0].left>pages[1].left)
        assertTrue(pages[2].top>pages[0].top)
        assertEquals(listOf(Region(0,0,100,400)),panelRegions(100,400,true,true,false){_,_-> -1})
    }
}
