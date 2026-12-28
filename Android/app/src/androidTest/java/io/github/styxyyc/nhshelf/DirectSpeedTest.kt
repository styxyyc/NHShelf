package io.github.styxyyc.nhshelf

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.SystemClock.elapsedRealtime
import androidx.test.platform.app.InstrumentationRegistry
import kotlinx.coroutines.*
import org.junit.Test
import org.junit.Assume.assumeTrue
import java.io.File
import java.net.Proxy
import java.net.ProxySelector
import java.net.URI
import java.util.UUID

internal fun requireDirectNetwork(app:Context) {
    val cm=checkNotNull(app.getSystemService(ConnectivityManager::class.java))
    val caps=checkNotNull(cm.getNetworkCapabilities(cm.activeNetwork))
    check(caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN))
    check(!caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN))
    check(cm.defaultProxy==null)
    for(host in listOf("nhentai.net","t1.nhentai.net","i1.nhentai.net","api.github.com","github.com")) {
        check(ProxySelector.getDefault().select(URI("https://$host/")).all { it.type()==Proxy.Type.DIRECT })
    }
}

class DirectSpeedTest {
    @Test fun coldStart() {
        assumeTrue(InstrumentationRegistry.getArguments().getString("speed")=="true")
        val app=InstrumentationRegistry.getInstrumentation().targetContext
        requireDirectNetwork(app)
        val root=File(app.cacheDir,"direct-speed-"+UUID.randomUUID()).apply { mkdirs() }
        val catalog=Catalog(root,retainMedia={true})
        val images=Images(Library(app,root,root),catalog,OfflineStore(File(root,"offline")))
        images.resize(48)
        val metrics=mutableListOf<String>()
        fun report(key:String,ms:Long) { metrics.add("$key=$ms") }
        try {
            runBlocking {
                val start=elapsedRealtime()
                val page=catalog.listing(Feed.Latest,"",1)
                val listTime=elapsedRealtime()
                report("list",listTime-start)
                val covers=page.books.take(4).map { Volume(it) }
                check(covers.size==4)
                val elapsed=covers.map { volume -> async(Dispatchers.IO) {
                    val bitmap=images.get(volume,0,Artwork.Cover)
                    check(bitmap.width>0)
                    elapsedRealtime()-start
                } }.awaitAll()
                report("firstCover",elapsed.min())
                report("fourCovers",elapsed.max())
                val detailStart=elapsedRealtime()
                val item=page.books.first { it.count>=4 }
                val volume=catalog.detail(item.id.removePrefix("site-").toInt())
                val coverBytes=catalog.media.size()
                val coverUsage=images.usage
                val session=images.beginReading(volume.book.id)
                val readerStart=elapsedRealtime()
                report("detail",readerStart-detailStart)
                images.get(volume,0,Artwork.Reader)
                val ready=elapsedRealtime()
                report("firstPage",ready-readerStart)
                images.warm(volume,neighbors(1,1,volume.book.count,ReaderStyle().prefetch,true))
                val warm=elapsedRealtime()
                report("warmThree",warm-ready)
                images.get(volume,1,Artwork.Reader)
                report("warmTurn",elapsedRealtime()-warm)
                check(root.resolve("media-v1").listFiles().orEmpty().count { it.name.startsWith(session.prefix) }==4)
                check(catalog.media.size()>coverBytes)
                val original=images.peekCover(covers.first().book)
                images.endReading(session)
                images.discardPages(session)
                check(catalog.media.size()==coverBytes && images.usage==coverUsage)
                check(original!=null && images.peekCover(covers.first().book)===original)
                report("afterExitReaderBytes",catalog.media.size()-coverBytes)
                val second=images.beginReading(volume.book.id)
                images.get(volume,0,Artwork.Reader)
                images.clear()
                val disk=elapsedRealtime()
                images.get(volume,0,Artwork.Reader)
                report("diskBack",elapsedRealtime()-disk)
                images.endReading(second)
                images.discardPages(second)
                val cache=elapsedRealtime()
                catalog.listing(Feed.Latest,"",1)
                report("cachedList",elapsedRealtime()-cache)
                requireDirectNetwork(app)
            }
        } finally {
            android.util.Log.i("ShelfDirectQA",metrics.joinToString(" "))
            root.deleteRecursively()
        }
    }
}
