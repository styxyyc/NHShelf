package io.github.styxyyc.nhshelf

import kotlin.concurrent.thread
import java.net.InetAddress
import java.io.File
import okio.buffer
import okio.source
import java.security.KeyStore
import java.util.Base64
import java.util.concurrent.CopyOnWriteArrayList
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test

class WebDavBackupTest {
    private val fixture = System.getenv("NHSHELF_DAV_PROBE")
    private val book = Book("site-42","Synthetic",50,cover="galleries/71/thumb.jpg",page=11,
        info=Info(source="private-path"),notes=Notes(favorite=true,furthest=30,later=true))
    private val snapshot = DavSnapshot(7, ShelfExchange("account-7","android-test"))

    @Test fun endpointRestrictions() {
        for (url in listOf("http://127.0.0.1/", "https://user:pass@localhost/",
            "https://localhost/?token=secret","https://localhost/#fragment")) {
            assertThrows(ReadingError::class.java) { WebDavBackup(url,"user","test") }
        }
        assertThrows(ReadingError::class.java) {
            WebDavBackup("https://localhost/","user","test").preview("../a.nhbackup","key",snapshot,emptyList())
        }
    }

    @Test fun encryptedOnlyAndPreviewGuards() {
        assumeTrue(CorePage.available)
        val code = Backup.newExchangeCode()
        val bytes = snapshot.seal(listOf(book, Book("local-synthetic","Private",10)),code)
        val clear = Backup.openExchange(bytes.inputStream().buffered(),code) {}!!
        assertFalse(clear.contains("private-path") || clear.contains("Private") || clear.contains("later"))
        assertThrows(ReadingError::class.java) { snapshot.preview(clear.byteInputStream(),code,emptyList()) }
        assertThrows(ReadingError::class.java) { snapshot.preview(bytes.inputStream(),Backup.newExchangeCode(),emptyList()) }
        assertThrows(ReadingError::class.java) { DavSnapshot(8, ShelfExchange("account-8","another-test")).preview(bytes.inputStream(),code,emptyList()) }
        val plan = snapshot.preview(bytes.inputStream(),code,emptyList())
        assertEquals(11,plan.checked(emptyList()).single().page)
        assertThrows(ReadingError::class.java) { plan.checked(listOf(book)) }
        val reread = book.copy(page=2)
        assertEquals(snapshot.preview(bytes.inputStream(),code,listOf(reread)).changes.map { it.page },
            snapshot.preview(bytes.inputStream(),code,listOf(reread)).changes.map { it.page })
        val other = book.copy(cover="galleries/999/thumb.jpg")
        assertEquals(1,snapshot.preview(bytes.inputStream(),code,listOf(other)).skipped)
        bytes[bytes.lastIndex] = (bytes.last().toInt() xor 1).toByte()
        assertThrows(ReadingError::class.java) { snapshot.preview(bytes.inputStream(),code,emptyList()) }
    }

    private fun windows(code: String, payload: ByteArray? = null): String {
        val proc = ProcessBuilder("dotnet", File(fixture,"host/Probe.dll").absolutePath,
            if (payload == null) "export" else "import").redirectError(ProcessBuilder.Redirect.INHERIT).start()
        proc.outputStream.bufferedWriter().use {
            it.appendLine(code)
            if (payload != null) it.appendLine(Base64.getEncoder().encodeToString(payload))
        }
        val output = proc.inputStream.bufferedReader().use { it.readText().trim() }
        assertEquals(0,proc.waitFor())
        return output
    }

    @Test fun loopbackAndWindows() {
        assumeTrue(fixture != null)
        assertTrue(CorePage.available)
        val pin = "synthetic".toCharArray()
        val keys = KeyStore.getInstance("PKCS12")
        File(fixture,"test.p12").inputStream().use { keys.load(it,pin) }
        val km = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
        km.init(keys,pin)
        val tls = SSLContext.getInstance("TLS").apply { init(km.keyManagers,null,null) }
        val server = tls.serverSocketFactory.createServerSocket(0, 4, InetAddress.getByName("127.0.0.1"))
        val origin = "https://127.0.0.1:${server.localPort}"
        val calls = CopyOnWriteArrayList<String>()
        val code = Backup.newExchangeCode()
        val original = Base64.getDecoder().decode(windows(code))
        var uploaded = byteArrayOf()
        val listener = thread(isDaemon = true) {
            repeat(5) {
                server.accept().use { socket ->
                    val input = socket.getInputStream().source().buffer()
                    val (method, path) = input.readUtf8LineStrict().split(' ')
                    val headers = mutableMapOf<String,String>()
                    while (true) {
                        val line = input.readUtf8LineStrict()
                        if (line.isEmpty()) break
                        headers[line.substringBefore(':').lowercase()] = line.substringAfter(':').trim()
                    }
                    val data = input.readByteArray(headers["content-length"]?.toLong() ?: 0L)
                    calls.add("$method $path")
                    var location = ""
                    var status = 403
                    var body = byteArrayOf()
                    if (headers["authorization"] == "Basic dGVzdDp0ZXN0") {
                        when {
                            path == "/redirect/" -> {
                                location = "Location: $origin/other/\r\n"
                                status = 307
                            }
                            method == "PUT" && headers["if-none-match"] == "*" -> {
                                if (uploaded.isEmpty()) { uploaded = data; status = 201 } else status = 412
                            }
                            method == "PROPFIND" && headers["depth"] == "1" -> {
                                status = 207
                                val paths = listOf("/dav/win.nhbackup","/dav/sub/x.nhbackup","/other/file.nhbackup",
                                    "/dav/junk.zip","https://127.0.0.1:1/dav/foreign.nhbackup")
                                body = ("""<multistatus xmlns="DAV:">""" + paths.joinToString("") {
                                    "<response><href>$it</href><propstat><prop><resourcetype/></prop>" +
                                    "<status>HTTP/1.1 200 OK</status></propstat></response>"
                                } + "</multistatus>").encodeToByteArray()
                            }
                            method == "GET" && path == "/dav/win.nhbackup" -> { status = 200; body = original }
                        }
                    }
                    val out = socket.getOutputStream()
                    out.write("HTTP/1.1 $status Test\r\n${location}Content-Length: ${body.size}\r\nConnection: close\r\n\r\n".encodeToByteArray())
                    out.write(body)
                    out.flush()
                }
            }
        }
        try {
            val dav = WebDavBackup("$origin/dav","test","test")
            assertEquals(listOf("win.nhbackup"),dav.list())
            val incoming = dav.preview("win.nhbackup",code,snapshot,emptyList()).changes.single()
            assertEquals(book.id,incoming.id)
            assertEquals(11,incoming.page)
            assertEquals(30,incoming.notes.furthest)
            assertTrue(incoming.notes.favorite)
            val name = dav.upload(snapshot,listOf(book),code)
            assertTrue(name.endsWith(".nhbackup") && calls.contains("PUT /dav/$name"))
            assertTrue(uploaded.take(5).toByteArray().decodeToString()=="NHSF1")
            assertEquals("OK",windows(code,uploaded))
            val error = assertThrows(ReadingError::class.java) { dav.upload(snapshot,listOf(book),code) }
            assertTrue(error.message!!.contains("未覆盖"))
            assertThrows(ReadingError::class.java) { WebDavBackup("$origin/redirect","test","test").list() }
            assertEquals(5,calls.size)
            assertFalse(calls.any { it.contains("/other/") })
        } finally { server.close(); listener.join(2000) }
    }
}
