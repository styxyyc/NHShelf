package io.github.styxyyc.nhshelf

import android.os.SystemClock.elapsedRealtime
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.*
import org.junit.Test
import org.junit.Assume.assumeTrue
import java.io.File
import java.util.UUID

class CoverSpeedTest {
    @Test fun scroll() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("covers")=="true")
        val app=InstrumentationRegistry.getInstrumentation().targetContext
        requireDirectNetwork(app)
        val root=File(app.cacheDir,"covers-"+UUID.randomUUID()).apply { mkdirs() }
        val catalog=Catalog(root,retainMedia={true})
        val images=Images(Library(app,root,root),catalog,OfflineStore(File(root,"offline")))
        val times=mutableListOf<String>()
        try {
            runBlocking {
                val books=catalog.listing(Feed.Latest,"",1).books.take(8)
                check(books.size==8)
                suspend fun batch(start:Int,name:String) = coroutineScope {
                    val begin=elapsedRealtime()
                    val values=books.subList(start,start+4).map { book -> async(Dispatchers.IO) {
                        check(images.get(Volume(book),0,Artwork.Cover).width>0)
                        elapsedRealtime()-begin
                    } }.awaitAll()
                    times.add("$name=${values.min()}/${values.max()}")
                }
                batch(0,"cold")
                val prefetch=launch { images.warmCovers(books.drop(4)) }
                delay(2000)
                times.add("ready="+books.drop(4).count { images.peekCover(it)!=null })
                batch(4,"scroll")
                prefetch.join()
                batch(0,"back")
                images.clear()
                batch(0,"disk")
                requireDirectNetwork(app)
            }
        } finally {
            android.util.Log.i("CoverQA",times.joinToString(" "))
            root.deleteRecursively()
        }
    }
}
