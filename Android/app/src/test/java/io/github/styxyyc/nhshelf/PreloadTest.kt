package io.github.styxyyc.nhshelf

import org.junit.Assert.assertEquals
import org.junit.Test

class PreloadTest {
    @Test fun defaultsAndOverrides() {
        assertEquals(3,ReaderStyle().prefetch)
        assertEquals(3,ReaderStyle.parse("").prefetch)
        assertEquals(3,ReaderStyle.parse("""{"layout":1}""").prefetch)
        for(n in 0..3) assertEquals(n,ReaderStyle.parse(ReaderStyle(prefetch=n).encode()).prefetch)
        assertEquals(listOf(2,3,4),neighbors(1,1,8,ReaderStyle().prefetch,true))
    }
}
