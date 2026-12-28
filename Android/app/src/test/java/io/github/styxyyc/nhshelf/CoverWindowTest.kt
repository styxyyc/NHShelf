package io.github.styxyyc.nhshelf

import org.junit.Assert.assertEquals
import org.junit.Test

class CoverWindowTest {
    @Test fun directionAndEdges() {
        assertEquals(listOf(6,7,8,9),coverWindow(2,5,20,2,true))
        assertEquals(listOf(1,0),coverWindow(2,5,20,2,false))
        assertEquals(listOf(7),coverWindow(1,6,8,3,true))
        assertEquals(emptyList<Int>(),coverWindow(0,5,6,4,true))
        assertEquals(emptyList<Int>(),coverWindow(-1,5,6,4,false))
        assertEquals(6,coverWindow(0,7,100,4,true).size)
    }
}
