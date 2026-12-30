package io.github.styxyyc.nhshelf

import okhttp3.Credentials
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.ResponseBody
import org.w3c.dom.Element
import org.xml.sax.InputSource
import java.io.ByteArrayOutputStream
import java.io.StringReader
import java.time.Instant
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.UUID
import java.util.concurrent.TimeUnit
import javax.xml.parsers.DocumentBuilderFactory

internal class WebDavBackup(folder: String, user: String, password: String) {
    private val directory = run {
        val url = folder.trim().toHttpUrlOrNull() ?: problem("请填写 HTTPS 目录地址")
        if (!url.isHttps || url.username.isNotEmpty() || url.password.isNotEmpty() ||
            url.query != null || url.fragment != null || '@' in folder.substringAfter("://").substringBefore('/'))
            problem("仅支持不含凭据、查询和片段的 HTTPS 目录")
        if (url.encodedPath.endsWith('/')) url else url.newBuilder().addPathSegment("").build()
    }
    private val authorization = if (user.isBlank() || ':' in user || password.isEmpty())
        problem("请填写 WebDAV 用户名和应用密码") else Credentials.basic(user, password, Charsets.UTF_8)

    private fun valid(name: String) = name.length in 10..255 && !name.startsWith('.') &&
        name.endsWith(".nhbackup", true) && name.all { it.isLetterOrDigit() || it in " -_.()" }

    private fun request(name: String? = null): Request.Builder {
        if (name != null && !valid(name)) problem("请选择当前目录中的备份")
        val url = if (name == null) directory else directory.newBuilder().addPathSegment(name).build()
        return Request.Builder().url(url).header("Authorization", authorization)
    }

    private fun <T> send(request: Request.Builder, expected: Int, read: (ResponseBody) -> T): T {
        client.newCall(request.build()).execute().use { response ->
            when (response.code) {
                expected -> return read(checkNotNull(response.body))
                401, 403 -> problem("请检查 WebDAV 凭据和目录权限")
                412 -> problem("同名文件已存在，未覆盖")
                in 300..399 -> problem("不跟随重定向，请填写最终 HTTPS 目录")
                else -> problem("WebDAV 请求失败（HTTP ${response.code}）")
            }
        }
    }

    fun list(): List<String> {
        val query = """<propfind xmlns="DAV:"><prop><resourcetype/></prop></propfind>"""
        val req = request().header("Depth", "1").method("PROPFIND", query.toRequestBody("application/xml".toMediaType()))
        return send(req, 207) { body ->
            val bytes = ByteArrayOutputStream()
            copyBounded(body.byteStream(), bytes, 2L * ComicArchive.MIB)
            val xml = bytes.toByteArray().decodeToString(throwOnInvalidSequence = true).removePrefix("\uFEFF")
            if (xml.contains("<!DOCTYPE", true)) problem("无效的 WebDAV 目录")
            val factory = DocumentBuilderFactory.newInstance().apply { isNamespaceAware = true }
            val root = factory.newDocumentBuilder().parse(InputSource(StringReader(xml))).documentElement
            if (root.namespaceURI != "DAV:" || root.localName != "multistatus") problem("无效的 WebDAV 目录")
            val rows = root.getElementsByTagNameNS("DAV:", "response")
            val names = sortedSetOf<String>(reverseOrder())
            for (i in 0 until rows.length) {
                val row = rows.item(i) as Element
                val href = row.getElementsByTagNameNS("DAV:", "href").item(0)?.textContent?.trim() ?: continue
                val url = directory.resolve(href) ?: continue
                val name = url.pathSegments.last()
                if (!valid(name) || url != directory.newBuilder().addPathSegment(name).build()) continue
                val props = row.getElementsByTagNameNS("DAV:", "propstat")
                for (j in 0 until props.length) {
                    val prop = props.item(j) as Element
                    val status = prop.getElementsByTagNameNS("DAV:", "status").item(0)?.textContent ?: continue
                    if (" 200" in status && prop.getElementsByTagNameNS("DAV:", "resourcetype").length > 0 &&
                        prop.getElementsByTagNameNS("DAV:", "collection").length == 0) names.add(name)
                }
            }
            names.toList()
        }
    }

    fun upload(snapshot: DavSnapshot, books: List<Book>, code: String): String {
        val encrypted = snapshot.seal(books, code)
        val stamp = DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss").withZone(ZoneOffset.UTC).format(Instant.now())
        val name = "NHShelf-$stamp-${UUID.randomUUID().toString().replace("-", "")}.nhbackup"
        val req = request(name).header("If-None-Match", "*")
            .put(encrypted.toRequestBody("application/octet-stream".toMediaType()))
        return send(req, 201) { name }
    }

    fun preview(name: String, code: String, snapshot: DavSnapshot, books: List<Book>): DavPreview =
        send(request(name).get(), 200) { snapshot.preview(it.byteStream(), code, books) }

    companion object {
        // Separate from site transport, cookies and credential handling.
        private val client by lazy {
            OkHttpClient.Builder().followRedirects(false).followSslRedirects(false)
                .retryOnConnectionFailure(false).callTimeout(45, TimeUnit.SECONDS).build()
        }
    }
}
