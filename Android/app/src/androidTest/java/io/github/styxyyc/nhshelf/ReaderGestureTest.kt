package io.github.styxyyc.nhshelf

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import androidx.test.core.app.ActivityScenario
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.Configurator
import org.junit.After
import org.junit.Before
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

    // Re-query while the pager settles. A single accessibility idle wait can otherwise
    // consume the entire assertion deadline even after the expected node appeared.
    @Suppress("DEPRECATION")
    private val config = Configurator.getInstance()
    private val previousIdle = config.waitForIdleTimeout

    @Before fun boundIdleWait() { config.waitForIdleTimeout = 600L }
    @After fun restoreIdleWait() { config.waitForIdleTimeout = previousIdle }

    private fun waitFor(selector: BySelector) =
        checkNotNull(device.wait(Until.findObject(selector), 8000)) {
            val count = device.findObjects(By.textContains("/ 10")).map { it.text }
            val anchors = device.findObjects(By.textContains("返回第")).map { it.text }
            "Missing $selector, page=$count, return=$anchors"
        }

    // API 34 can cache a TextView selector across Compose updates. Compare the displayed
    // text of the counter itself so that page 1 and page 10 cannot satisfy each other.
    private fun checkCounter(number: Int) {
        val until = android.os.SystemClock.elapsedRealtime() + 8000
        var counters: List<String?>
        do {
            counters = device.findObjects(By.textContains("/ 10")).map { it.text }
            if ("$number / 10" in counters) return
            android.os.SystemClock.sleep(80)
        } while (android.os.SystemClock.elapsedRealtime() < until)
        error("Expected $number / 10, found $counters")
    }

    // SQLite writes are dispatched off the UI thread. An idle UI doesn't guarantee the
    // database executor has completed. Check the actual persisted page, with a deadline.
    private fun awaitSaved(target: Int, page: () -> Int) {
        val until = android.os.SystemClock.elapsedRealtime() + 3500
        while (page() != target && android.os.SystemClock.elapsedRealtime() < until) {
            android.os.SystemClock.sleep(40)
        }
        assertEquals(target, page())
    }

    private fun makeBook(context: Context, id: String): File {
        val file = File(ShelfSpace(context,null,Accounts(context).demo).files, "archives/$id.cbz")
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

    private fun withBook(run: (ActivityScenario<MainActivity>, () -> Int) -> Unit) {
        val ctx = instrumentation.targetContext
        val uuid = UUID.randomUUID().toString().replace("-", "")
        val id = "local-$uuid$uuid"
        val title = "QA-" + uuid.take(5)
        val database = ShelfDatabase(ctx,ShelfSpace(ctx,null,Accounts(ctx).demo).database)
        val file = makeBook(ctx, id)
        try {
            database.add(Book(id, title, 10))
            ActivityScenario.launch(MainActivity::class.java).use { activity ->
                waitFor(By.text("书架")).click()
                waitFor(By.text("本机")).click()
                waitFor(By.text(title)).click()
                waitFor(By.text("预览"))
                run(activity) { database.books().single { it.id == id }.page }
            }
        } finally {
            database.remove(id)
            database.close()
            file.delete()
        }
    }

    private fun turnForward() {
        val y = device.displayHeight / 2
        device.swipe(device.displayWidth * 4 / 5, y, device.displayWidth / 5, y, 30)
    }

    private fun preview(n: Int) {
        val target = By.desc("试读第 $n 页")
        if (!device.hasObject(target) || device.findObject(target).visibleBounds.height() < 70) {
            val x = device.displayWidth / 2
            device.swipe(x, device.displayHeight * 3 / 4, x, device.displayHeight / 3, 35)
            device.waitForIdle(700)
        }
        waitFor(target).click()
        waitFor(By.desc("第 $n 页"))
        waitFor(By.text("从此页开始阅读"))
    }

    @Test fun previewConfirmJumpAndReturn() = withBook { activity, page ->
        preview(2)
        turnForward()
        checkCounter(3)
        // Recreating an activity must not change a trial into a real reading session.
        activity.recreate()
        waitFor(By.text("从此页开始阅读"))
        checkCounter(3)
        assertEquals(0, page())
        waitFor(By.desc("退出试读")).click()
        waitFor(By.text("开始阅读"))
        preview(2)
        waitFor(By.text("从此页开始阅读")).click()
        waitFor(By.desc("退出阅读"))
        awaitSaved(2, page)
        waitFor(By.desc("预览第 5 页")).click()
        waitFor(By.text("返回第 2 页"))
        checkCounter(5)
        assertEquals(2, page())
        activity.recreate()
        waitFor(By.text("返回第 2 页")).click()
        checkCounter(2)
        assertEquals(2, page())
        waitFor(By.desc("预览第 5 页")).click()
        waitFor(By.text("从此页继续")).click()
        device.waitForIdle(800)
        awaitSaved(5, page)
        waitFor(By.desc("预览第 7 页")).click()
        waitFor(By.text("返回第 5 页"))
        turnForward()
        checkCounter(8)
        device.waitForIdle(900)
        awaitSaved(8, page)
    }

    @Test fun privateReadLeavesNoCheckpoint() = withBook { activity, page ->
        waitFor(By.desc("更多操作")).click()
        waitFor(By.text("无痕阅读")).click()
        waitFor(By.desc("第 1 页"))
        turnForward()
        checkCounter(2)
        activity.onActivity {
            assertTrue(it.window.attributes.flags and android.view.WindowManager.LayoutParams.FLAG_SECURE != 0)
        }
        waitFor(By.desc("预览第 4 页")).click()
        waitFor(By.text("留在此页")).click()
        checkCounter(4)
        device.waitForIdle(800)
        assertEquals(0, page())
        waitFor(By.desc("退出阅读")).click()
        waitFor(By.text("开始阅读"))
        device.waitForIdle(900)
        if (android.os.Build.VERSION.SDK_INT >= 33) activity.onActivity {
            assertEquals(0, it.window.attributes.flags and android.view.WindowManager.LayoutParams.FLAG_SECURE)
        }
        assertEquals(0, page())
    }

    @Test fun pinchPanBackTapAndSwipe() = withBook { _, progress ->
        val ctx = instrumentation.targetContext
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
        check(device.wait(Until.gone(By.desc("恢复原比例")),5000))

        val slider = waitFor(By.desc("阅读进度")).visibleBounds
        // Material adds 10 dp of accessibility padding on each side. Aim at the
        // center of the 17 dp thumb at each endpoint of the visible track.
        val inset = (18.5f * ctx.resources.displayMetrics.density).toInt()
        device.click(slider.right - inset, slider.centerY())
        waitFor(By.desc("第 10 页"))
        waitFor(By.text("返回第 1 页"))
        checkCounter(10)
        val track = waitFor(By.desc("阅读进度")).visibleBounds
        device.swipe(track.right - inset, track.centerY(), track.left + inset / 2, track.centerY(), 65)
        waitFor(By.desc("第 1 页"))
        checkCounter(1)
        device.swipe(device.displayWidth * 4 / 5, y, device.displayWidth / 5, y, 28)
        waitFor(By.desc("第 2 页"))
        checkCounter(2)
        device.waitForIdle(1200)
        awaitSaved(2, progress)
    }
}
