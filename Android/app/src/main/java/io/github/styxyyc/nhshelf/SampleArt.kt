package io.github.styxyyc.nhshelf

import android.content.res.AssetManager
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.InputStream

internal class SampleArt(private val assets:AssetManager) {
    // Share the decoded atlas between covers, never decode a whole comic for a thumbnail.
    private var atlas = java.lang.ref.SoftReference<Bitmap>(null)
    @Synchronized fun clear() { atlas.clear() }

    @Synchronized private fun tile(n:Int): Bitmap {
        val original = atlas.get() ?: assets.open("demo/Shelf.png").use {
            BitmapFactory.decodeStream(it) ?: problem("演示图集缺失")
        }.also {atlas=java.lang.ref.SoftReference(it)}
        val w=original.width / 4f
        val h=original.height / 3f
        val x=n%4
        val y=n/4
        val left=(x*w).toInt()+3
        val top=(y*h).toInt()+3
        return Bitmap.createBitmap(original,left,top,
            kotlin.math.ceil((x+1)*w).toInt()-3-left,kotlin.math.ceil((y+1)*h).toInt()-3-top)
    }

    fun bitmap(id:String,index:Int,edge:Int):Bitmap {
        val n = DemoCatalog.image(id,index)
        if(n < 12) return tile(n)
        return assets.open("demo/Tide-${n-11}.png").use {
            ImageDecoder.decode(it,ImageDecoder.Size(1024,1536),edge)
        }
    }

    fun <T> read(id:String,index:Int,consume:(InputStream)->T):T {
        val n=DemoCatalog.image(id,index)
        if(n>=12) return assets.open("demo/Tide-${n-11}.png").use(consume)
        val stream=ByteArrayOutputStream()
        val image=tile(n)
        try {
            if(!image.compress(Bitmap.CompressFormat.PNG,100,stream)) problem("无法导出演示插图")
        } finally { image.recycle() }
        return ByteArrayInputStream(stream.toByteArray()).use(consume)
    }
}
