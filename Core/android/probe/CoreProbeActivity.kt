package io.github.styxyyc.nhshelf

import android.app.Activity
import android.graphics.BitmapFactory
import android.graphics.Color
import android.os.Bundle
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import java.io.File
import java.io.IOException

/** Standalone fixture only. No network or storage permissions. */
class CoreProbeActivity : Activity() {
    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        val image = ImageView(this)
        val caption = TextView(this).apply { textSize = 20f; gravity = 17 }
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(image, LinearLayout.LayoutParams(-1, 0, 1f))
            addView(caption, -1, 140)
        }
        setContentView(column)
        val file = File(cacheDir, "漫画.cbz")
        fun load(name: String) = assets.open(name).use { input ->
            file.outputStream().use { input.copyTo(it) }
        }
        val body = """[{"id":42},{"id":42},{"id":3,"blacklisted":true}]"""
        check(CorePage.listing(body.encodeToByteArray(), true)?.decodeToString() == """{"result":[{"id":42}]}""")
        val doc = """{"version":1,"profile":"test","records":[]}""".encodeToByteArray()
        check(CorePage.exchange(doc, doc, true)!!.contentEquals(doc))
        load("truncated.cbz")
        check(runCatching { CorePage.read(file, 0) }.exceptionOrNull() is IOException)
        load("catalog.cbz")
        val names = listOf("漫画/1.png", "漫画/2.png", "漫画/10.png")
        val colors = listOf(Color.RED, Color.rgb(0,128,0), Color.BLUE)
        var index = 0
        fun show() {
            val page = CorePage.read(file, index)
            check(page.name == names[index] && page.title == "海 & 风" && page.count == 3)
            val bitmap = BitmapFactory.decodeByteArray(page.bytes, 0, page.bytes.size)
            check(bitmap.getPixel(0,0) == colors[index])
            image.setImageBitmap(bitmap)
            caption.text = "${page.title} · ${page.name} · ${index+1}/3"
            android.util.Log.i("NHCoreProbe", "PASS ${caption.text}")
        }
        image.setOnClickListener { index = (index + 1) % 3; show() }
        show()
    }
}
