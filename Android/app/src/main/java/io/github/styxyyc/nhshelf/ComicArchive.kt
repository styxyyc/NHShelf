package io.github.styxyyc.nhshelf

import java.io.ByteArrayOutputStream
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.io.RandomAccessFile
import java.util.zip.CRC32
import java.util.zip.ZipEntry
import java.util.zip.ZipFile

/** Compare runs of decimal digits by magnitude without ever parsing a large integer. */
internal object PageOrder : Comparator<String> {
    override fun compare(a: String, b: String): Int {
        var i = 0
        var j = 0
        var tie = 0
        while (i < a.length && j < b.length) {
            if (a[i] in '0'..'9' && b[j] in '0'..'9') {
                val left = i
                val right = j
                while (i < a.length && a[i] == '0') i++
                while (j < b.length && b[j] == '0') j++
                val x = i
                val y = j
                while (i < a.length && a[i] in '0'..'9') i++
                while (j < b.length && b[j] in '0'..'9') j++
                val size = (i - x) - (j - y)
                if (size != 0) return size
                for (n in 0 until (i - x)) {
                    val digit = a[x + n] - b[y + n]
                    if (digit != 0) return digit
                }
                if (tie == 0) tie = (i - left) - (j - right)
            } else {
                val c = a[i++].lowercaseChar().compareTo(b[j++].lowercaseChar())
                if (c != 0) return c
            }
        }
        val rest = (a.length - i) - (b.length - j)
        return if (rest != 0) rest else if (tie != 0) tie else a.compareTo(b)
    }
}

internal object ComicArchive {
    const val MIB = 1024 * 1024
    const val ARCHIVE = 1024L * MIB
    const val IMAGE = 32L * MIB
    const val MAX_PAGES = 4096
    private const val MAX_ENTRIES = 8192
    private const val METADATA = 256 * 1024
    val extensions = setOf("png", "jpg", "jpeg", "webp", "gif", "bmp", "avif", "heif", "heic")
    private const val corrupt = "压缩包已损坏，请检查文件后重新导入"
    private const val limited = "压缩包超出限制，最多 4096 页、单图 32 MB、图片合计 1 GB"

    data class Index(val names: List<String>, val info: String?, val fingerprint:String, val ordinals:IntArray)

    // Bound the directory before ZipFile allocates its index. Support single-disk ZIP32 only.
    private fun preflight(file: File): Int = RandomAccessFile(file, "r").use { f ->
        val length = f.length()
        if (length > ARCHIVE) problem(limited)
        if (length < 22) problem(corrupt)
        val tail = ByteArray(minOf(length, 65557L).toInt())
        f.seek(length - tail.size)
        f.readFully(tail)
        fun u16(at: Int) = (tail[at].toInt() and 255) or ((tail[at + 1].toInt() and 255) shl 8)
        fun u32(at: Int) = u16(at) + (u16(at + 2).toLong() shl 16)
        val pos = (tail.size - 22 downTo 0).firstOrNull {
            u32(it) == 0x06054b50L && it + 22 + u16(it + 20) == tail.size
        } ?: problem(corrupt)
        val count = u16(pos + 10)
        if (u32(pos + 4) != 0L || u16(pos + 8) != count || count == 65535)
            problem("暂不支持分卷压缩包或 ZIP64")
        if (count > MAX_ENTRIES || u32(pos + 12) > 8L * MIB) problem(limited)
        if (u32(pos + 16) + u32(pos + 12) != length - tail.size + pos) problem(corrupt)
        count
    }

    fun scan(
        file: File,
        probe: ((InputStream) -> Unit)? = null,
        check: () -> Unit = {},
        progress: (Int, Int) -> Unit = { _, _ -> },
    ): Index {
        val count = preflight(file)
        ZipFile(file).use { zip ->
            if (zip.size() != count) problem(corrupt)
            val names = HashMap<String,Int>()
            val entries = ArrayList<ZipEntry>()
            var metadata: ZipEntry? = null
            var expanded = 0L
            for (item in zip.entries()) {
                check()
                val name = item.name
                if (name.isEmpty() || name.length > 2048 || name.startsWith('/') ||
                    '\\' in name || ':' in name || '\u0000' in name || names.put(name,names.size)!=null)
                    problem("压缩包包含重复或不安全的路径")
                val parts = name.split('/')
                if (".." in parts) problem("压缩包包含不安全的路径")
                if (item.isDirectory || parts.any { it.startsWith(".") || it.equals("__MACOSX", true) }) continue
                if (parts.last().equals("ComicInfo.xml", true)) {
                    if ((metadata == null || parts.size == 1) && item.size in 1..METADATA.toLong() &&
                        item.compressedSize in 1..METADATA.toLong()) metadata = item
                    continue
                }
                if (name.substringAfterLast('.', "").lowercase() !in extensions) continue
                if (item.method != ZipEntry.STORED && item.method != ZipEntry.DEFLATED)
                    problem("暂不支持这种压缩方式，请改用普通 ZIP")
                if (item.size <= 0 || item.compressedSize <= 0) problem(corrupt)
                if (item.size > IMAGE || item.compressedSize > IMAGE + 65536 ||
                    entries.size >= MAX_PAGES) problem(limited)
                expanded += item.size
                if (expanded > ARCHIVE) problem(limited)
                entries.add(item)
            }
            if (entries.isEmpty()) problem("没有找到图片，请选择含 JPG、PNG 或 WebP 的 CBZ 或 ZIP")
            entries.sortWith { a, b -> PageOrder.compare(a.name, b.name) }

            // Validate the actual expanded length and CRC, not just the declared values.
            // Image bounds are inspected without keeping any decoded pages during import.
            val buffer = ByteArray(64 * 1024)
            fun verify(entry: ZipEntry, dest: OutputStream? = null) {
                val fallback = if (CorePage.available) null else CRC32()
                var crc = 0
                var read = 0L
                zip.getInputStream(entry).use { stream ->
                    while (true) {
                        check()
                        val n = stream.read(buffer)
                        if (n < 0) break
                        read += n
                        if (read > entry.size) problem(corrupt)
                        if (fallback!=null) fallback.update(buffer, 0, n)
                        else crc = CorePage.crc(crc,buffer,n)
                        dest?.write(buffer, 0, n)
                    }
                }
                if (read != entry.size || entry.crc != (fallback?.value ?: (crc.toLong() and 0xffffffffL))) problem(corrupt)
            }
            if (probe != null) {
                entries.forEachIndexed { i, entry ->
                    verify(entry)
                    zip.getInputStream(entry).use { probe(it) }
                    progress(i + 1, entries.size)
                }
            }
            val info = if (probe != null) metadata?.let {
                val bytes = ByteArrayOutputStream()
                verify(it, bytes)
                bytes.toString("UTF-8")
            } else null
            // A content hint for duplicate review. Never use CRCs to authorize replacing or deleting a book.
            val fingerprint=sha256(entries.joinToString("|") { "${it.size}:${it.crc}" }.toByteArray())
            return Index(entries.map { it.name }, info, fingerprint,
                IntArray(entries.size) { names.getValue(entries[it].name) })
        }
    }

    /** Original names are only ZIP keys. No caller resolves them against a filesystem path. */
    fun <T> page(file: File, name: String, decode: (InputStream) -> T): T =
        ZipFile(file).use { zip ->
            val entry = zip.getEntry(name) ?: problem(corrupt)
            if (entry.size !in 1..IMAGE) problem(limited)
            val bytes = if (CorePage.available) CorePage.member(file.absolutePath.encodeToByteArray(),
                name.encodeToByteArray(), entry.crc.toInt(), entry.size.toInt()) else null
            (bytes?.inputStream() ?: zip.getInputStream(entry)).use(decode)
        }
}

internal fun ensureSpace(available: Long, incoming: Long) {
    if (available - incoming < 16L * ComicArchive.MIB) problem("手机存储空间不足，请腾出空间后重试")
}

internal fun copyBounded(
    source: InputStream, target: OutputStream, limit: Long,
    onChunk: (Long) -> Unit = {},
): Long {
    val buffer = ByteArray(64 * 1024)
    var size = 0L
    while (true) {
        val n = source.read(buffer)
        if (n < 0) break
        size += n
        if (size > limit) problem("文件过大，超出允许的大小")
        onChunk(size)
        target.write(buffer, 0, n)
    }
    return size
}
