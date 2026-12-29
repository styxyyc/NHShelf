package io.github.styxyyc.nhshelf

import java.io.IOException

/** Displayed pages are 1-based. Only an unopened book has page 0. */
data class Book(
    val id: String,
    val title: String,
    val count: Int,
    val subtitle: String = "",
    val cover: String = "",
    val page: Int = 0,
    val opened: Long = 0,
    val bytes: Long = 0,
    val info: Info = Info(),
    val notes: Notes = Notes(),
) {
    val sample get() = id.startsWith("demo-")
    val fileBook get() = !online && !sample
    val online get() = id.startsWith("site-")
    val current get() = page.coerceIn(1, count.coerceAtLeast(1))
    val inProgress get() = page in 1 until count
    val progress get() = page.toFloat() / count.coerceAtLeast(1)
    val label get() = when {
        count <= 0 -> "在线作品"
        page == 0 -> "$count 页"
        page >= count -> "已读完 · $count 页"
        else -> "$page / $count 页"
    }
    val mounted get() = id.startsWith("mount-")
    val number get() = if (online) id.removePrefix("site-") else info.number
    fun matches(query: String): Boolean {
        val q = query.trim().removePrefix("#")
        if (q.isEmpty()) return true
        val fields = listOf(title, subtitle, number, info.author, info.series, info.language) +
            info.tags + notes.lists
        return fields.any { it.contains(q, ignoreCase = true) } ||
            (fileBook && CorePage.matches(fields.joinToString("\n"), q))
    }
}

data class RemotePage(val image: String, val thumb: String?)
data class Volume(val book: Book, val pages: List<RemotePage> = emptyList(), val related: List<Book> = emptyList(),
                  val siteFavorite: Boolean? = null)

class ReadingError(message: String) : IOException(message)

fun problem(message: String): Nothing = throw ReadingError(message)
fun Throwable.explain(default: String): String = when (this) {
    is ReadingError -> message ?: default
    is java.net.SocketTimeoutException -> "请求超时，请检查网络后重试"
    is java.net.UnknownHostException, is java.net.ConnectException -> "连接失败，请检查网络后重试"
    is java.util.zip.ZipException, is java.io.EOFException -> "压缩包已损坏或格式不支持，请重新选择"
    is SecurityException -> "没有文件读取权限，请重新选择文件"
    is IOException -> if (message?.contains("ENOSPC") == true || message?.contains("No space") == true)
        "手机存储空间不足，请腾出空间后重试" else default
    else -> default
}
