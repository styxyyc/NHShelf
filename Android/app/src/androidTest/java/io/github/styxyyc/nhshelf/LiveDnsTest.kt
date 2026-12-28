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
    @Test fun officialMetadata() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("live")=="true")
        val broken=object:Dns {
            override fun lookup(hostname:String):List<InetAddress> {
                if(hostname=="nhentai.net") throw UnknownHostException()
                return Dns.SYSTEM.lookup(hostname)
            }
        }
        SiteNetwork(system=broken).open("https://nhentai.net/api/v2/cdn","GET",null,true,true).use {
            assertEquals(200,it.code)
            assertTrue(JSONObject(it.body!!.string()).getJSONArray("image_servers").length()>0)
        }
    }
}
