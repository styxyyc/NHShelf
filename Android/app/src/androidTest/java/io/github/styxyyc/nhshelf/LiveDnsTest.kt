package io.github.styxyyc.nhshelf

import androidx.test.platform.app.InstrumentationRegistry
import okhttp3.Dns
import org.junit.Test
import org.junit.Assume.assumeTrue
import org.junit.Assert.*
import java.net.InetAddress
import java.net.UnknownHostException
import org.json.JSONObject

class LiveDnsTest {
    @Test fun guestDefault() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("live")=="true")
        requireDirectNetwork(InstrumentationRegistry.getInstrumentation().targetContext)
        val app=InstrumentationRegistry.getInstrumentation().targetContext
        val catalog=Catalog(app.cacheDir)
        kotlinx.coroutines.runBlocking {
            val rows=catalog.listing(Feed.Latest,"",1)
            assertTrue(rows.books.isNotEmpty())
            val item=rows.books.first()
            val volume=catalog.detail(item.id.removePrefix("site-").toInt())
            assertTrue(volume.pages.isNotEmpty())
            for((path,thumb) in listOf(item.cover to true,volume.pages.first().image to false)) {
                catalog.image(checkNotNull(path),thumb) { file ->
                    val bounds=file.inputStream().use(ImageDecoder::bounds)
                    assertTrue(bounds.width>0 && bounds.height>0)
                }
            }
        }
    }

    @Test fun builtInRoutes() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("live")=="true")
        requireDirectNetwork(InstrumentationRegistry.getInstrumentation().targetContext)
        val blocked=object:Dns {
            override fun lookup(hostname:String):List<InetAddress> = throw UnknownHostException()
        }
        for(line in 1..2) {
            val net=SiteNetwork(system=blocked,alternate=blocked,line={line})
            fun json(path:String)=net.open("https://nhentai.net/api/v2/$path","GET",null,true,true).use {
                assertEquals(200,it.code)
                JSONObject(it.body!!.string())
            }
            val row=json("galleries?page=1&per_page=1").getJSONArray("result").getJSONObject(0)
            val page=json("galleries/"+row.getInt("id")).getJSONArray("pages").getJSONObject(0)
            for((host,path) in listOf("t1" to row.getString("thumbnail"),"i1" to page.getString("path"))) {
                net.open("https://$host.nhentai.net/"+SiteData.path(path),"HEAD",null,false,false).use {
                    assertEquals(200,it.code)
                    assertTrue(it.header("Content-Type").orEmpty().startsWith("image/"))
                }
            }
        }
    }

    @Test fun officialMetadata() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("live")=="true")
        requireDirectNetwork(InstrumentationRegistry.getInstrumentation().targetContext)
        val broken=object:Dns {
            override fun lookup(hostname:String):List<InetAddress> {
                if(hostname=="nhentai.net") throw UnknownHostException()
                return Dns.SYSTEM.lookup(hostname)
            }
        }
        SiteNetwork(system=broken,line={-1}).open("https://nhentai.net/api/v2/cdn","GET",null,true,true).use {
            assertEquals(200,it.code)
            assertTrue(JSONObject(it.body!!.string()).getJSONArray("image_servers").length()>0)
        }
    }
}
