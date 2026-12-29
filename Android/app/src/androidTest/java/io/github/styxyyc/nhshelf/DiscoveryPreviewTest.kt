package io.github.styxyyc.nhshelf

import android.graphics.Bitmap
import android.os.SystemClock
import android.util.LruCache
import androidx.activity.compose.setContent
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.lifecycle.ViewModelProvider
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.*
import kotlinx.coroutines.runBlocking
import org.junit.Test

class DiscoveryPreviewTest {
    @Test fun continuousBrowse() {
        val inst=InstrumentationRegistry.getInstrumentation()
        val app=inst.targetContext
        org.junit.Assume.assumeTrue(app.packageName.endsWith(".preview"))
        Accounts(app).activate(null)
        val device=UiDevice.getInstance(inst)
        val w=device.displayWidth
        val h=device.displayHeight
        fun waitFor(label:String,test:()->Boolean) {
            repeat(80) {
                if(test()) {android.util.Log.i("BrowseQA",label);return}
                Thread.sleep(100)
            }
            android.util.Log.i("BrowseQA",device.findObjects(By.textContains("QA-")).joinToString{it.text})
            error(label)
        }
        val books=(1..48).map {Book("site-$it","QA-$it",10,cover="galleries/$it/cover.png",
            info=Info(tags=listOf("tag:sky","artist:a"+it%4)))}
        check(CorePage.available)
        val seed=books.first()
        check(DiscoveryCore.topics(seed,emptyList(),listOf(SiteTag(42,"tag","sky")),emptySet())==listOf(42))
        val ranked=DiscoveryCore.explore(books+books,seed,listOf(books[1]),books.take(3))
        check(ranked.size==45 && ranked.none {it in books.take(3)})
        check(DiscoveryCore.explore(books,null,listOf(seed)).size==48)
        check(DiscoveryCore.filter(books,emptyMap(),Narrow(include="sky"),emptySet()).size==48)
        val tag=SiteTag(42,"tag","sky")
        val data=org.json.JSONObject("""{"id":1,"num_pages":1,"title":{"pretty":"QA"},"pages":[{"number":1,"path":"galleries/1/p.png"}],"cover":{"path":"galleries/1/c.png"},"tags":[{"type":"tag","name":"sky"}],"related":[{"id":2,"thumbnail":"galleries/2/c.png"},{"id":3,"thumbnail":"galleries/3/c.png","tag_ids":[42]}]}""")
        val volume=SiteData.detail(data,1,mapOf(42 to tag))
        check(DiscoveryCore.related(volume.book,volume.related).first().id=="site-3")
        ActivityScenario.launch(MainActivity::class.java).use { activity ->
            lateinit var model:ShelfModel
            activity.onActivity {
                model=ViewModelProvider(it)[ShelfModel::class.java]
                it.setContent {}
            }
            waitFor("guest ready"){model.books!=null && model.canWarmBrowse()}
            val before=model.visibleBooks
            val bitmap=Bitmap.createBitmap(90,120,Bitmap.Config.ARGB_8888)
            runBlocking {
                for(b in books) model.catalog.media.load("true/"+b.cover,{true},{file->
                    file.outputStream().use {bitmap.compress(Bitmap.CompressFormat.PNG,100,it)}
                },{Unit})
            }
            @Suppress("UNCHECKED_CAST")
            val pages=Catalog::class.java.getDeclaredField("listings").apply{isAccessible=true}
                .get(model.catalog) as LruCache<String,Pair<Long,Listing>>
            for(i in 1..2) pages.put(Feed.Latest.endpoint("",i)+"@"+java.time.LocalDate.now(),
                SystemClock.elapsedRealtime() to Listing(books.chunked(24)[i-1],i,2))
            lateinit var grid:androidx.compose.foundation.lazy.grid.LazyGridState
            var detail by mutableStateOf<Book?>(null)
            var explore by mutableStateOf(false)
            activity.onActivity {
                model.online.search("")
                it.setContent {
                    MaterialTheme {
                        val holder=rememberSaveableStateHolder()
                        val b=detail
                        if(b!=null) Details(model,Volume(b),{detail=null},{},{_,_->},{},{_,_->})
                        else if(explore) Explore(model,{},{_,_->})
                        else holder.SaveableStateProvider("grid"){
                            grid=androidx.compose.foundation.lazy.grid.rememberLazyGridState()
                            Discovery(model,{}, {id->detail=books.first {it.id==id}},{_,_->},grid)
                        }
                    }
                }
            }
            fun visible(n:Int)=device.hasObject(By.text("QA-$n"))
            waitFor("first cover"){visible(1)&&model.images.peekCover(seed)!=null}
            val first=model.images.peekCover(seed)
            waitFor("ahead decoded"){books.take(24).count{model.images.peekCover(it)!=null}>=10}
            val ready=books.take(24).indexOfLast{model.images.peekCover(it)!=null}
            check(!visible(ready+1))
            android.util.Log.i("BrowseQA","ahead="+(ready+1))
            for(i in 1..10) {
                if(model.online.listing?.page==2)break
                device.swipe(w/2,h*3/4,w/2,h/3,42)
                Thread.sleep(480)
            }
            waitFor("page 2 before last tile"){model.online.listing?.page==2 && !visible(24)}
            device.swipe(w/2,h*4/5,w/2,h/5,7)
            Thread.sleep(350)
            device.waitForIdle()
            runBlocking(kotlinx.coroutines.Dispatchers.Main){grid.scrollToItem(3)}
            waitFor("reverse"){visible(5)}
            check(first===model.images.peekCover(seed))
            device.waitForIdle()
            val tile=device.findObject(By.text("QA-5")).visibleBounds
            device.click(tile.centerX(),tile.centerY())
            waitFor("details"){detail!=null && !visible(6)}
            activity.onActivity{detail=null}
            waitFor("retained grid"){visible(5)&&model.online.listing?.page==2}
            activity.onActivity{explore=true}
            waitFor("explore"){visible(1)}
            for(n in 2..3){
                device.swipe(w*4/5,h/2,w/5,h/2,25)
                waitFor("explore $n"){visible(n)}
                Thread.sleep(500)
            }
            check(before==model.visibleBooks)
            android.util.Log.i("BrowseQA","no history writes")
        }
    }
}
