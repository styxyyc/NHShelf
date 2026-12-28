package io.github.styxyyc.nhshelf

import okhttp3.HttpUrl.Companion.toHttpUrl
import org.junit.Assert.*
import org.junit.Test
import okhttp3.Dns
import java.net.UnknownHostException
import java.net.InetAddress

class DirectTest {
    @Test fun restrictedHosts() {
        assertEquals("mirror.example.org",mirrorHost("https://Mirror.example.org/"))
        for(value in listOf("http://mirror.org","127.0.0.1","user@mirror.org","mirror.org/path","nhentai.net","mirror.org:80","mirror..org"))
            assertNull(mirrorHost(value))
        for(ip in listOf("127.0.0.1","169.254.169.254","192.168.0.1","10.0.0.1","172.16.0.1","100.64.0.1","localhost","::1","999.0.0.1"))
            assertNull(publicAddress(ip))
        assertNotNull(publicAddress("104.26.4.188"))
    }

    @Test fun onlyPublicReads() {
        val root="https://nhentai.net/api/v2/"
        val search=(root+"search?query=test").toHttpUrl()
        assertTrue(mirrorAllowed(search,"GET",null))
        assertFalse(mirrorAllowed(search,"GET","secret"))
        assertFalse(mirrorAllowed(search,"POST",null))
        for(route in listOf("user","favorites","galleries/1/download","galleries/1/favorite"))
            assertFalse(mirrorAllowed((root+route).toHttpUrl(),"GET",null))
        assertTrue(mirrorAllowed("https://i1.nhentai.net/galleries/1/2.webp".toHttpUrl(),"GET",null))
    }

    @Test fun fallbackOrder() {
        val events=mutableListOf<String>()
        fun fail(name:String)=object:Dns {
            override fun lookup(hostname:String):List<InetAddress> {
                events.add("$name/$hostname")
                throw UnknownHostException()
            }
        }
        var enabled=true
        val net=SiteNetwork({enabled},{"mirror.example.org"},fail("system"),fail("alternate"),line={-1})
        fun run(key:String?) {
            events.clear()
            assertThrows(UnknownHostException::class.java) {
                net.open("https://nhentai.net/api/v2/cdn","GET",key,true,true)
            }
        }
        run(null)
        assertEquals(listOf("system/nhentai.net","alternate/nhentai.net","system/mirror.example.org"),events)
        enabled=false
        run("secret")
        assertEquals(listOf("system/nhentai.net"),events)
    }
}
