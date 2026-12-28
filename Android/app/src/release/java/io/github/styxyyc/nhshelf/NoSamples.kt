package io.github.styxyyc.nhshelf

import android.content.res.AssetManager
import android.graphics.Bitmap
import java.io.InputStream

/** Release builds contain no sample data or sample artwork. */
@Suppress("UNUSED_PARAMETER")
internal object DemoCatalog {
    val all=emptyList<Book>()
    val directory=emptyList<SiteTag>()
    fun card(id:String):Book?=null
    fun initial(now:Long)=all
    fun listing(feed:Feed,phrase:String):Listing=error("Unavailable")
}

@Suppress("UNUSED_PARAMETER")
internal class SampleArt(assets:AssetManager) {
    fun clear()=Unit
    fun bitmap(id:String,index:Int,edge:Int):Bitmap=error("Unavailable")
    fun <T> read(id:String,index:Int,consume:(InputStream)->T):T=error("Unavailable")
}
