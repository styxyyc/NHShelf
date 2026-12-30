package io.github.styxyyc.nhshelf

import org.json.JSONArray
import org.json.JSONObject
import java.io.*
import java.security.DigestInputStream
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream
import javax.crypto.Cipher
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

internal fun ByteArray.hex() = joinToString("") { "%02x".format(it) }
internal fun sha256(bytes: ByteArray) = MessageDigest.getInstance("SHA-256").digest(bytes).hex()
internal val Book.hasCopy get() = fileBook && !mounted
internal data class RestorePlan(val books: List<Book>, val files: Map<String,File>, val folder: File?,
                                val preferences: String = "{}", val exchange:String? = null) : Closeable {
    override fun close() {
        if (folder!=null && folder.name.startsWith("restore-")) folder.deleteRecursively()
    }
}

/** A manifest and content-addressed CBZs. Never materialize file names supplied by an archive. */
internal object Backup {
    private const val MAX_MANIFEST = 12L * ComicArchive.MIB
    private const val MAX = 12000
    private const val WRONG = "备份格式不正确或内容不完整"
    private val rng = SecureRandom()

    fun newCode(): String = Base64.getUrlEncoder().withoutPadding().encodeToString(ByteArray(32).also(rng::nextBytes))

    fun newExchangeCode(): String = Base64.getEncoder().encodeToString(ByteArray(32).also(rng::nextBytes))

    fun sealExchange(packet: String, code: String): ByteArray {
        val clear = packet.encodeToByteArray()
        if (clear.size > 32 * ComicArchive.MIB - 65) problem("记录容量超出上限")
        val key = Base64.getDecoder().decode(code.trim())
        try {
            val iv = ByteArray(12).also(rng::nextBytes)
            val hash = MessageDigest.getInstance("SHA-256").digest(key)
            return "NHSF1".encodeToByteArray() + hash + iv + cipher(code, iv, Cipher.ENCRYPT_MODE).doFinal(clear)
        } finally {
            key.fill(0)
            clear.fill(0)
        }
    }

    private fun cipher(code: String, iv: ByteArray, mode: Int): Cipher {
        val bytes = Base64.getUrlDecoder().decode(code.trim().replace('+', '-').replace('/', '_'))
        require(bytes.size == 32)
        return Cipher.getInstance("AES/GCM/NoPadding").apply {
            init(mode, SecretKeySpec(bytes, "AES"), GCMParameterSpec(128,iv))
        }
    }

    // Windows and HarmonyOS use NHSF1 + SHA-256(key) + nonce + GCM ciphertext/tag.
    fun openExchange(input:BufferedInputStream, code:String, check:()->Unit):String? {
        input.mark(1)
        val type=input.read()
        input.reset()
        if (type!='N'.code && type!='{'.code) return null
        val bytes=ByteArrayOutputStream()
        copyBounded(input,bytes,32L*ComicArchive.MIB) { check() }
        if (type=='{'.code) {
            if (code.isNotBlank()) problem("未加密的交换文件请留空恢复码")
            return bytes.toString("UTF-8")
        }
        val data=bytes.toByteArray()
        if (data.size<=65 || !data.copyOfRange(0,5).contentEquals("NHSF1".toByteArray())) problem(WRONG)
        val clear=try {
            val key=Base64.getDecoder().decode(code.trim())
            require(MessageDigest.isEqual(MessageDigest.getInstance("SHA-256").digest(key),data.copyOfRange(5,37)))
            cipher(code,data.copyOfRange(37,49),Cipher.DECRYPT_MODE).doFinal(data,49,data.size-49)
        } catch (_:Exception) { problem("请检查恢复码和备份文件") }
        val root=JSONObject(clear.decodeToString())
        return if (root.has("library")) root.getString("exchange") else root.toString()
    }

    fun manifest(books: List<Book>, code: String, preferences: String = "{}", exchange:String? = null): ByteArray {
        if (books.size > MAX) problem("书库过大，请分批备份")
        val body = JSONObject().put("version", 1).put("settings", preferences)
            .put("exchange",exchange?.let { JSONObject(it) })
            .put("books", JSONArray().also { a -> books.forEach { a.put(Records.encode(it)) } })
            .toString().toByteArray()
        if (body.size > MAX_MANIFEST - 32) problem("记录容量超出上限")
        if (code.isBlank()) return byteArrayOf(0) + body
        val iv = ByteArray(12).also(rng::nextBytes)
        return byteArrayOf(1) + iv + cipher(code, iv, Cipher.ENCRYPT_MODE).doFinal(body)
    }

    fun readManifest(bytes: ByteArray, code: String): Pair<List<Book>, String> {
        if (bytes.size !in 2..MAX_MANIFEST.toInt()) problem(WRONG)
        val contents = when(bytes.first().toInt()) {
            0 -> bytes.copyOfRange(1, bytes.size)
            1 -> try {
                cipher(code, bytes.copyOfRange(1,13), Cipher.DECRYPT_MODE).doFinal(bytes,13,bytes.size-13)
            } catch (_: Exception) { problem("请检查恢复码和备份文件") }
            else -> problem(WRONG)
        }
        val root = JSONObject(contents.toString(Charsets.UTF_8))
        if (root.getInt("version") != 1) problem("不支持这个备份版本")
        val rows = root.getJSONArray("books")
        if (rows.length() > MAX) problem(WRONG)
        val books = (0 until rows.length()).map { Records.decode(rows.getJSONObject(it)) }
        if (books.distinctBy { it.id }.size != books.size) problem(WRONG)
        return books to root.optString("settings", "{}").take(128000)
    }

    fun export(output: OutputStream, books: List<Book>, code: String, preferences: String = "{}",
               check: () -> Unit = {}, exchange:String? = null, source: (String) -> File) {
        ZipOutputStream(output.buffered()).use { zip ->
            zip.setLevel(1)
            zip.putNextEntry(ZipEntry("shelf.dat"))
            zip.write(manifest(books,code,preferences,exchange))
            zip.closeEntry()
            zip.setLevel(0)
            books.filter { it.hasCopy }.forEach { book ->
                check()
                zip.putNextEntry(ZipEntry("books/${book.id}.cbz"))
                source(book.id).inputStream().use { transfer(book, it, zip, check) }
                zip.closeEntry()
            }
        }
    }

    fun transfer(book: Book, input: InputStream, output: OutputStream, check: () -> Unit = {}) {
        val digest = MessageDigest.getInstance("SHA-256")
        val size = copyBounded(DigestInputStream(input, digest),output,ComicArchive.ARCHIVE) { check() }
        if (size != book.bytes || "local-${digest.digest().hex()}" != book.id)
            problem("文件校验失败，请检查原件或重新备份")
    }

    fun stage(input: InputStream, cache: File, code: String, probe: ((InputStream) -> Unit)? = null,
              check: () -> Unit = {}): RestorePlan {
        ZipInputStream(input.buffered()).use { zip ->
            if (zip.nextEntry?.name != "shelf.dat") problem(WRONG)
            val meta = ByteArrayOutputStream()
            copyBounded(zip,meta,MAX_MANIFEST)
            zip.closeEntry()
            return stageFiles(cache,meta.toByteArray(),code,probe,check) { books, accept ->
                for (book in books) {
                    if (zip.nextEntry?.name != "books/${book.id}.cbz") problem(WRONG)
                    accept(book,zip)
                    zip.closeEntry()
                }
                if (zip.nextEntry != null) problem(WRONG)
            }
        }
    }

    // Restore staging also lives in cache. Never count potentially evictable files as free space.
    @android.annotation.SuppressLint("UsableSpace")
    fun stageFiles(cache: File, bytes: ByteArray, code: String, probe: ((InputStream) -> Unit)?,
                   check: () -> Unit, read: (List<Book>, (Book,InputStream) -> Unit) -> Unit): RestorePlan {
        val (books,settings) = readManifest(bytes,code)
        val copies = books.filter { it.hasCopy }
        ensureSpace(cache.usableSpace,copies.sumOf { it.bytes })
        val folder = java.nio.file.Files.createTempDirectory(cache.toPath(),"restore-").toFile()
        val files = linkedMapOf<String,File>()
        val plan = RestorePlan(books,files,folder,settings)
        try {
            read(copies) { book, input ->
                check()
                val part = File(folder, "${book.id}.cbz")
                part.outputStream().use { transfer(book,input,it,check) }
                val index = ComicArchive.scan(part,probe,check)
                if (index.names.size != book.count) problem(WRONG)
                files[book.id] = part
            }
            if (files.size != copies.size) problem(WRONG)
            return plan
        } catch (failure: Throwable) {
            plan.close()
            throw failure
        }
    }
}
