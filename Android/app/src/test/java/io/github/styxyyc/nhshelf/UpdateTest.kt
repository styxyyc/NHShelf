package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.junit.Test
import org.junit.Assert.*

class UpdateTest {
    @Test fun androidOnly() {
        fun entry(v:String)="""{"tag_name":"android-v$v","assets":[{"name":"NHShelf-Android-$v-debug.apk","state":"uploaded"}]}"""
        val rows=JSONArray("""[${entry("1.3.9")},${entry("1.3.10")},{"tag_name":"ios-v3.0.0"},${entry("9.0.0").replace("uploaded","new")}]""")
        assertEquals("1.3.10",Updates.latest(rows)?.version)
        assertFalse(Updates.newer(BuildConfig.VERSION_NAME))
        assertTrue(Updates.newer("10.0.0"))
        assertNull(Updates.latest(JSONArray("[]")))
    }
}
