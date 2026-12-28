package io.github.styxyyc.nhshelf

import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.runBlocking
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File
import java.util.UUID

class UpdateRouteTest {
    @Test fun interruptedCatalog() {
        val dir=File(InstrumentationRegistry.getInstrumentation().targetContext.cacheDir,UUID.randomUUID().toString())
        dir.mkdirs()
        try {
            val c=Catalog(dir,connected={false},retainMedia={true})
            File(dir,"guest-latest-v1.json").writeText("""{"result":[{"id":1,"num_pages":2,"thumbnail":"galleries/1/cover.jpg"}],"num_pages":1}""")
            runBlocking {
                assertTrue(c.listing(Feed.Latest,"",1).cached)
                assertTrue(runCatching { c.listing(Feed.Search,"test",1) }.isFailure)
                c.clearLatest()
                assertTrue(runCatching { c.listing(Feed.Latest,"",1) }.isFailure)
            }
        } finally { dir.deleteRecursively() }
    }

    @Test fun liveRace() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("race")=="true")
        val app=InstrumentationRegistry.getInstrumentation().targetContext
        requireDirectNetwork(app)
        val update=Updates.checkRelease()
        val file=File.createTempFile("test-update-",".tmp",app.cacheDir)
        try {
            val winner=java.util.concurrent.atomic.AtomicReference<String?>()
            runBlocking {
                raceDownload(okhttp3.OkHttpClient(),Updates.sources(update,true),update.bytes,file,winner) {}
            }
            Updates.verify(app,file,update,0)
            android.util.Log.i("UpdateRoute","winner="+java.net.URI(winner.get()).host+" bytes="+file.length())
        } finally { file.delete() }
    }
}
