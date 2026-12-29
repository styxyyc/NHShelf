package io.github.styxyyc.nhshelf

import android.graphics.BitmapFactory
import androidx.test.platform.app.InstrumentationRegistry
import org.json.JSONObject
import org.junit.Test
import java.io.File
import java.net.Socket

class InteropTest {
    private val runner = InstrumentationRegistry.getInstrumentation()
    private val app = runner.targetContext

    @Test fun filtersAndCrc() {
        val book=Book("local-example","Ａ-B",3,info=Info(language="ja-JP"))
        check(book.matches("ab") && Narrow(language="日文").accepts(book,null))
        check(!Narrow(language="英文").accepts(book,null))
        check(CorePage.cover(3,2)==1)
        val crc=CorePage.crc(0,"1234".toByteArray(),4)
        check(CorePage.crc(crc,"56789".toByteArray(),5)==0xcbf43926.toInt())
    }

    @Test fun encryptedExchange() {
        val input=File(app.cacheDir,"desktop.nhbackup")
        org.junit.Assume.assumeTrue(input.exists())
        val key=File(app.cacheDir,"interop.code").readText().trim()
        fun read()=input.inputStream().buffered().use { Backup.openExchange(it,key) {}!! }
        val exchange=ShelfExchange("account-77","android")
        val books=listOf(Book("site-42","Sample",10),Book("site-43","Second",10))
        val (changed,base)=exchange.receive(books,null,read())
        val first=changed.single { it.id=="site-42" }
        check(first.page==9 && first.notes.furthest==9 && !first.notes.favorite)
        val reread=changed.map { if (it.id==first.id) it.visit(3,100) else it }
        val packet=exchange.capture(reread,base)
        val info=Backup.manifest(reread,"","{}",packet)
        File(app.cacheDir,"NHShelf-${sha256(info)}.nhrecords").writeBytes(info)
        File(app.cacheDir,"encrypted.zip").outputStream().use {
            Backup.export(it,reread,key.replace('+','-').replace('/','_'),exchange=packet) { error("No copies") }
        }
        val corrupt=input.readBytes()
        corrupt[corrupt.lastIndex]=(corrupt.last().toInt() xor 1).toByte()
        check(runCatching { Backup.openExchange(corrupt.inputStream().buffered(),key) {} }.exceptionOrNull() is ReadingError)
    }

    @Test fun desktopSync() {
        val args=InstrumentationRegistry.getArguments()
        org.junit.Assume.assumeTrue(args.containsKey("port"))
        val scope="peer-"+System.nanoTime()
        val dbName="$scope.db"
        fun device()=LanDevice(app,scope,"guest")
        val peer=device()
        val id="site-820003"
        try {
            kotlinx.coroutines.runBlocking {
                ShelfDatabase(app,dbName).use { db ->
                    db.add(Book(id,"Demo",22,cover="galleries/820003/thumb.png"))
                    fun current()=db.books().single()
                    suspend fun sync()=device().sync(db.books()) { db.saveAll(it) }
                    peer.pair("127.0.0.1:"+args.getString("port"),args.getString("code")!!,false)
                    check(sync()==0 && current().page==4) { "initial pull" }
                    val book=current().visit(8,101)
                    db.mark(book.copy(notes=book.notes.copy(favorite=true,later=true)))
                    check(sync()==0)
                    db.mark(current().visit(6,102))
                    kotlinx.coroutines.delay(600)
                    check(sync()==1 && current().page==10) { "stale write" }
                    val reread=current().visit(2,103)
                    db.mark(reread.copy(notes=reread.notes.copy(favorite=false,later=false)))
                    check(sync()==0 && current().notes.furthest==10)
                    check(sync()==0 && current().page==2)
                    check(peer.unpair())
                    check(device().address==null && runCatching { sync() }.isFailure)
                }
            }
        } finally {
            if (peer.address!=null) peer.forget()
            app.deleteDatabase(dbName)
        }
    }

    @Test fun appleExchange() {
        val json=runner.context.assets.open("AppleShelf-v1.json").bufferedReader().use { it.readText() }
        val books=listOf(Book("site-42","A",10,cover="galleries/314/thumb.png",notes=Notes(favorite=true)),
            Book("site-43","B",12))
        val service=ShelfExchange("fixture","android")
        check(runCatching { ShelfExchange("account-77","android").receive(books,null,json) }.isFailure)
        val (changed,base)=service.receive(books,null,json)
        val a=changed.single { it.id=="site-42" }
        check(a.page==2 && a.notes.furthest==8 && !a.notes.favorite && a.notes.later)
        val wrong=books.first().copy(cover="galleries/315/thumb.png")
        val isolated=service.receive(listOf(wrong),null,json).first.single()
        check(isolated.page==0 && isolated.notes.later && !isolated.notes.favorite)
        val out=service.capture(changed,base)
        val rows=JSONObject(out).getJSONArray("records")
        check((0 until rows.length()).map { rows.getJSONObject(it) }.single {
            it.getString("work")=="site-43" && it.getString("field")=="reading"
        }.getJSONObject("extensions").getBoolean("appleFinished"))
        check(service.receive(changed,out,json).first.isEmpty())
    }

    @Test fun reusedReader() = kotlinx.coroutines.runBlocking {
        val dir=File(app.cacheDir,"read-"+System.nanoTime()).apply { mkdirs() }
        val library=Library(app,dir,dir)
        val images=Images(library,Catalog(dir),OfflineStore(File(dir,"offline")))
        val data=runner.context.assets.open("pages.cbz").use { it.readBytes() }
        val book=Book("local-"+sha256(data),"Test",3)
        val file=library.archive(book.id)
        file.parentFile!!.mkdirs()
        file.writeBytes(data)
        val session=images.beginReading(book.id)
        try {
            val colors=listOf(android.graphics.Color.RED,android.graphics.Color.rgb(0,128,0),android.graphics.Color.BLUE)
            for (index in 0..2) {
                val bitmap=images.get(Volume(book),index,Artwork.Reader)
                check(bitmap.getPixel(0,0)==colors[index])
            }
        } finally {
            images.endReading(session)
            images.discardPages(session)
            dir.deleteRecursively()
        }
    }

    @Test fun automaticSync() {
        val args=InstrumentationRegistry.getArguments()
        org.junit.Assume.assumeTrue(args.containsKey("port"))
        val scope="auto-"+System.nanoTime()
        val root=File(app.cacheDir,scope).apply { mkdirs() }
        val dbName="$scope.db"
        val isolated=object:android.app.Application() {
            init { attachBaseContext(app) }
            override fun getFilesDir()=root
            override fun getCacheDir()=root
            override fun getDatabasePath(name:String)=app.getDatabasePath(dbName)
            override fun getSharedPreferences(name:String,mode:Int)=app.getSharedPreferences("$scope-$name",mode)
        }
        isolated.getSharedPreferences("accounts",0).edit().putBoolean("demo",false).commit()
        ShelfDatabase(app,dbName).use { it.add(Book("site-820003","Demo",22,cover="galleries/820003/thumb.png")) }
        val models=androidx.lifecycle.ViewModelStore()
        try {
            kotlinx.coroutines.runBlocking(kotlinx.coroutines.Dispatchers.Main) {
                val owner=object:androidx.lifecycle.ViewModelStoreOwner { override val viewModelStore=models }
                val model=androidx.lifecycle.ViewModelProvider(owner,
                    androidx.lifecycle.ViewModelProvider.AndroidViewModelFactory(isolated))[ShelfModel::class.java]
                val lan=model.lan
                suspend fun waitFor(label:String,ready:()->Boolean) {
                    repeat(100) {
                        if (ready()) return
                        kotlinx.coroutines.delay(100)
                    }
                    error("$label ${lan.status}")
                }
                waitFor("isolated shelf") { model.books?.singleOrNull()?.id=="site-820003" }
                fun book()=model.books!!.single()
                lan.pair("127.0.0.1:"+args.getString("port"),args.getString("code")!!,false)
                waitFor("pair") { lan.address!=null }
                check(!lan.enabled && book().page==0)
                lan.active(true)
                lan.auto(true)
                waitFor("foreground pull") { !lan.busy && book().page==4 }
                lan.reader(true)
                model.record(book(),7)
                lan.reader(false)
                kotlinx.coroutines.delay(1600)
                lan.active(false)
                lan.active(true)
                waitFor("reader exit") { !lan.busy && book().page==9 }
                lan.auto(false)
                lan.active(false)
                lan.active(true)
                kotlinx.coroutines.delay(1200)
                check(!lan.enabled && book().page==9)
                lan.unpair()
                waitFor("logout") { lan.address==null }
                model.database.close()
            }
        } finally {
            runner.runOnMainSync { models.clear() }
            app.deleteDatabase(dbName)
            root.deleteRecursively()
        }
    }

    @Test fun files() {
        org.junit.Assume.assumeTrue(File(app.cacheDir,"pc.json").exists())
        check(CorePage.available)
        val file=File(app.cacheDir,"interop.cbz")
        runner.context.assets.open("catalog.cbz").use { input -> file.outputStream().use { input.copyTo(it) } }
        val index=ComicArchive.scan(file, { ImageDecoder.bounds(it) })
        check(comicMetadata(index.info)["Title"]=="海 & 风")
        for (name in index.names) ComicArchive.page(file,name) { check(BitmapFactory.decodeStream(it)!=null) }
        check(CorePage.matches("ja-JP","日文",true) && CorePage.matches("Ａ-Ｂ","ab"))
        file.delete()

        val exchange=ShelfExchange("account-77","android")
        val dbName="interop-"+System.nanoTime()+".db"
        try {
            ShelfDatabase(app,dbName).use { db ->
                db.add(Book("site-42","Sample",10))
                db.add(Book("site-43","Second",10))
                val packet=File(app.cacheDir,"pc.json").readText()
                val (updates,base)=exchange.receive(db.books(),null,packet)
                db.saveAll(updates)
                val book=db.books().single { it.id=="site-42" }
                check(book.page==8 && book.notes.favorite)
                db.mark(book.copy(notes=book.notes.copy(favorite=false)).visit(2,100))
                val other=db.books().single { it.id=="site-43" }
                db.mark(other.copy(notes=other.notes.copy(favorite=true)))
                val books=db.books()
                val out=exchange.capture(books,base)
                File(app.cacheDir,"phone.zip").outputStream().use {
                    Backup.export(it,books,"",exchange=out) { error("No private files") }
                }
                val offline=File(app.cacheDir,"offline.json").readText()
                val (changes,merged)=exchange.receive(books,out,offline)
                db.saveAll(changes)
                val result=db.books().single { it.id=="site-42" }
                check(result.page==9 && result.notes.furthest==9 && !result.notes.favorite)
                check(exchange.receive(db.books(),merged,offline).first.isEmpty())
            }
        } finally { app.deleteDatabase(dbName) }
    }

    @Test fun paired() {
        val args=InstrumentationRegistry.getArguments()
        org.junit.Assume.assumeTrue(args.containsKey("port"))
        val port=args.getString("port")!!.toInt()
        var cookie=""
        fun post(path:String,json:String):JSONObject {
            val bytes=json.toByteArray()
            Socket("127.0.0.1",port).use { socket ->
                socket.soTimeout=10000
                val headers="POST /api/$path HTTP/1.1\r\nHost: 127.0.0.1:$port\r\nOrigin: http://127.0.0.1:$port\r\n"+
                    "X-NHShelf: mobile\r\nContent-Type: application/json\r\nCookie: $cookie\r\nConnection: close\r\nContent-Length: ${bytes.size}\r\n\r\n"
                socket.getOutputStream().write(headers.toByteArray()+bytes)
                val reply=socket.getInputStream().bufferedReader().readText()
                check(reply.startsWith("HTTP/1.1 200")) { reply.substringBefore('\n') }
                val head=reply.substringBefore("\r\n\r\n")
                head.lines().firstOrNull { it.startsWith("Set-Cookie:",true) }?.let {
                    cookie=it.substringAfter(':').substringBefore(';').trim()
                }
                val body=reply.substringAfter("\r\n\r\n")
                val data=if(head.contains("chunked",true)) body.substringAfter("\r\n").substringBefore("\r\n") else body
                return if (data.startsWith("{")) JSONObject(data) else JSONObject()
            }
        }
        post("pair",JSONObject().put("code",args.getString("code")).toString())
        fun action(op:String,page:Int=0,base:Int=0)=post("action",JSONObject().put("op",op)
            .put("id",820003).put("page",page).put("basePage",base).toString())
        post("action","""{"op":"read","id":820003}""")
        check(action("progress",8).getInt("page")==8)
        check(action("progress",5,4).getBoolean("conflict"))
        check(action("progress",2,8).getInt("furthest")==8)
    }
}
