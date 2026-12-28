package io.github.styxyyc.nhshelf

import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Test
import org.junit.Assume.assumeTrue
import org.junit.Assert.*
import java.io.File

class LiveUpdateTest {
    @Test fun release() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("live")=="true")
        requireDirectNetwork(InstrumentationRegistry.getInstrumentation().targetContext)
        val update=Updates.checkRelease()
        assertTrue(update.bytes>0)
        assertTrue(update.digest.startsWith("sha256:"))
    }
    @Test fun verifyApk() {
        val app=InstrumentationRegistry.getInstrumentation().targetContext
        val file=File(app.cacheDir,"test133.apk")
        assumeTrue(file.exists())
        val update=Upgrade("1.3.3",file.length(),"sha256:5e54fc2b60e9f0bec1c48815f976a5891e17de69adea8ef72c05074009497411","")
        Updates.verify(app,file,update,6)
        assertTrue(runCatching { Updates.verify(app,file,update) }.isFailure)
        assertTrue(runCatching { Updates.verify(app,file,update.copy(digest="bad"),6) }.isFailure)
    }
}
