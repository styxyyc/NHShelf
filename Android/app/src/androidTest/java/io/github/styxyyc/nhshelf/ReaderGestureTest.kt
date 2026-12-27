package io.github.styxyyc.nhshelf

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.UiDevice
import androidx.test.uiautomator.UiSelector
import androidx.test.uiautomator.Until
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.util.UUID
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** Exercises real multi-pointer events and page changes on an isolated generated book. */
@RunWith(AndroidJUnit4::class)
class ReaderGestureTest {
    private val instrumentation = InstrumentationRegistry.getInstrumentation()
    private val device = UiDevice.getInstance(instrumentation)

    private fun waitFor(selector: BySelector) =
        checkNotNull(device.wait(Until.findObject(selector), 8000)) { "Missing $selector" }

    private fun makeBook(context: Context, id: String): File {
        val file = File(context.filesDir, "archives/$id.cbz")
        file.parentFile!!.mkdirs()
        check(file.createNewFile())
        val bmp = Bitmap.createBitmap(340, 480, Bitmap.Config.ARGB_8888)
        try {
            ZipOutputStream(file.outputStream()).use { zip ->
                for (n in 10 downTo 1) {
                    bmp.eraseColor(Color.rgb(10 * n, 100, 180))
                    zip.putNextEntry(ZipEntry("$n.png"))
                    check(bmp.compress(Bitmap.CompressFormat.PNG, 100, zip))
                    zip.closeEntry()
                }
            }
        } finally {
            bmp.recycle()
        }
        return file
    }

    @Test fun pinchPanBackTapAndSwipe() {
        val ctx = instrumentation.targetContext
        val uuid = UUID.randomUUID().toString().replace("-", "")
        val id = "local-$uuid$uuid"
        val title = "QA-" + uuid.take(5)
        val database = ShelfDatabase(ctx)
        val file = makeBook(ctx, id)
        try {
            database.add(Book(id, title, 10))
            ActivityScenario.launch(MainActivity::class.java).use {
                waitFor(By.text(title)).click()
                waitFor(By.text("开始阅读")).click()
                waitFor(By.desc("第 1 页"))
                device.waitForIdle(1000)
                val page = device.findObject(UiSelector().description("第 1 页"))
                assertTrue(page.pinchOut(60, 30))
                waitFor(By.desc("恢复原比例"))
                val y = device.displayHeight / 2
                device.swipe(device.displayWidth * 4 / 5, y, device.displayWidth / 5, y, 35)
                waitFor(By.desc("第 1 页"))
                device.pressBack()
                waitFor(By.desc("放大"))

                val slider = waitFor(By.desc("阅读进度")).visibleBounds
                // Material adds 10 dp of accessibility padding on each side. Aim at the
                // center of the 17 dp thumb at each endpoint of the visible track.
                val inset = (18.5f * ctx.resources.displayMetrics.density).toInt()
                device.click(slider.right - inset, slider.centerY())
                waitFor(By.desc("第 10 页"))
                device.swipe(slider.right - inset, slider.centerY(), slider.left + inset / 2, slider.centerY(), 38)
                waitFor(By.desc("第 1 页"))
                device.swipe(device.displayWidth * 4 / 5, y, device.displayWidth / 5, y, 28)
                waitFor(By.desc("第 2 页"))
                waitFor(By.text("2 / 10"))
                device.waitForIdle(1200)
                assertEquals(2, database.books().single { it.id == id }.page)
            }
        } finally {
            database.remove(id)
            database.close()
            file.delete()
        }
    }
}
