package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.junit.Test
import org.junit.Assert.*

class UpdateTest {
    @Test fun recoveryIsBoundToThePublishedBundle() {
        val rows=JSONArray("""[{"tag_name":"android-v1.3.11","assets":[
            {"name":"NHShelf-Android-1.3.11.apk","state":"uploaded"},
            {"name":"NHShelf-Android-1.3.9-compat-1.3.11.apk","state":"uploaded"},
            {"name":"NHShelf-Android-1.3.8-compat-1.3.10.apk","state":"uploaded"},
            {"name":"NHShelf-Android-1.3.12-compat-1.3.11.apk","state":"uploaded"}]}]""")
        val options=Updates.choices(rows)
        assertEquals(listOf("1.3.11","1.3.9"),options.map { it.version })
        assertTrue(options.last().recovery)
        assertTrue(options.last().url.endsWith("/android-v1.3.11/NHShelf-Android-1.3.9-compat-1.3.11.apk"))
    }

    @Test fun androidOnly() {
        fun entry(v:String)="""{"tag_name":"android-v$v","assets":[{"name":"NHShelf-Android-$v.apk","state":"uploaded"}]}"""
        val rows=JSONArray("""[${entry("1.3.9")},${entry("1.3.10")},{"tag_name":"ios-v3.0.0"},${entry("9.0.0").replace("uploaded","new")}]""")
        assertEquals("1.3.10",Updates.latest(rows)?.version)
        val preview=entry("5.0.0").replaceFirst("{","{\"prerelease\":true,")
        assertNull(Updates.latest(JSONArray("[$preview]")))
        val release=checkNotNull(Updates.latest(rows))
        assertTrue(release.url.endsWith("NHShelf-Android-1.3.10.apk"))
        assertTrue(Updates.sources(release.copy(asset=42),false).first().endsWith("/assets/42"))
        val mirror="https://gh-proxy.com/"+release.url
        assertEquals(listOf(mirror,release.url),Updates.sources(release,true))
        assertEquals(listOf(release.url,mirror),Updates.sources(release,false))
        val paths=Updates.sources(release.copy(asset=42),true)
        assertEquals(3,paths.size)
        assertEquals(mirror,paths.first())
        assertTrue(paths[1].endsWith("/assets/42"))
        assertEquals(release.url,paths.last())
        assertFalse(Updates.newer(BuildConfig.VERSION_NAME))
        assertTrue(Updates.newer("10.0.0"))
        assertNull(Updates.latest(JSONArray("[]")))
    }
}
