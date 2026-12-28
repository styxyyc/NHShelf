package io.github.styxyyc.nhshelf

import androidx.test.platform.app.InstrumentationRegistry
import java.io.File
import java.util.UUID
import kotlinx.coroutines.*
import org.junit.After
import org.junit.Assert.*
import org.junit.Test

class MediaCacheTest {
    private val dir=File(InstrumentationRegistry.getInstrumentation().targetContext.cacheDir,
        "cache-test-"+UUID.randomUUID()).apply { mkdirs() }
    private val media=MediaCache(dir,6)
    private var downloads=0
    private suspend fun read(key:String,store:MediaCache=media,save:Boolean=true)=
        store.load(key,{save},{ downloads++;it.writeText(key) },{it.readText()})

    @After fun clean() { dir.deleteRecursively() }

    @Test fun reuseAndEviction()=runBlocking {
        read("aaa");read("bbb");read("aaa");read("ccc")
        assertEquals(6L,media.size())
        assertEquals(3,downloads)
        read("aaa",MediaCache(dir,6))
        assertEquals(3,downloads)
        read("bbb")
        assertEquals(4,downloads)
        media.clear()
        assertEquals(0L,media.size())
    }

    @Test fun sharedFetch()=runBlocking {
        coroutineScope {
            repeat(5) { launch {
                media.load("one",{true},{delay(25);downloads++;it.writeText("one")},{it.readText()})
            } }
        }
        assertEquals(1,downloads)
    }

    @Test fun privacyAndClearDuringFetch()=runBlocking {
        read("one",save=false)
        assertEquals(0L,media.size())
        read("one")
        read("one",save=false)
        assertEquals(3,downloads)
        media.load("two",{true},{it.writeText("two");media.clear()},{it.readText()})
        assertEquals(0L,media.size())
        assertFalse(dir.listFiles().orEmpty().any { it.extension=="tmp" })
    }

    @Test fun corruptAndFailedFetch()=runBlocking {
        read("one")
        File(dir,"media-v1").listFiles()!!.single().writeText("bad")
        val value=media.load("one",{true},{it.writeText("new")},{check(it.readText()!="bad");it.readText()})
        assertEquals("new",value)
        runCatching { media.load("two",{true},{it.writeText("old");error("cancel")},{it.readText()}) }
        assertEquals(3L,media.size())
    }

    @Test fun exitDropsOnlyThisReaderAndRejectsLateWrites()=runBlocking {
        val first=ReaderSession("a")
        val second=ReaderSession("a")
        read("x")
        media.load("p",{true},{it.writeText("a")},{it.readText()},first)
        media.load("p",{true},{it.writeText("b")},{it.readText()},second)
        assertEquals(3L,media.size())
        media.load("q",{true},{it.writeText("q");media.release(first)},{it.readText()},first)
        assertEquals(2L,media.size())
        assertEquals("b",media.load("p",{true},{error("other reader lost")},{it.readText()},second))
        media.release(second)
        assertEquals(1L,media.size())
    }

    @Test fun directionalOrder() {
        assertEquals(listOf(6,3,7,2),neighbors(4,5,8,2,true))
        assertEquals(listOf(3,6,2,7),neighbors(4,5,8,2,false))
        assertEquals(listOf(2,3),neighbors(1,1,3,3,false))
        assertEquals(emptyList<Int>(),neighbors(1,1,9,0,true))
    }
}
