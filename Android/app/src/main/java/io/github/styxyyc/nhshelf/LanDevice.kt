package io.github.styxyyc.nhshelf

import android.content.Context
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URI

internal class AuthorizationExpired : Exception()

/** MobileHost is HTTP on the selected LAN adapter. Never follow redirects or resolve DNS. */
private class Desktop(address:String) {
    private val uri=URI(address.trim().let { if (it.contains("://")) it else "http://$it" })
    private val ip:InetAddress
    val origin:String
    var cookie=""
    init {
        require(uri.scheme=="http" && uri.port in 1..65535 && uri.userInfo==null &&
            uri.path in listOf("","/") && uri.query==null && uri.fragment==null)
        val octets=uri.host.split('.')
        require(octets.size==4 && octets.all { it.toIntOrNull() in 0..255 })
        ip=InetAddress.getByAddress(octets.map { it.toInt().toByte() }.toByteArray())
        require(ip.isSiteLocalAddress || ip.isLoopbackAddress || ip.isLinkLocalAddress)
        origin="http://${ip.hostAddress}:${uri.port}"
    }

    fun post(path:String,data:JSONObject):JSONObject {
        val body=data.toString().toByteArray()
        // HTTP/1.0 with close uses a single length-delimited or EOF-delimited response.
        Socket().use { socket ->
            socket.connect(InetSocketAddress(ip,uri.port),4000)
            socket.soTimeout=12000
            val head="POST /api/$path HTTP/1.0\r\nHost: ${origin.removePrefix("http://")}\r\nOrigin: $origin\r\n"+
                "User-Agent: NHShelf Android\r\nX-NHShelf: mobile\r\nContent-Type: application/json\r\n"+
                "Connection: close\r\nCookie: $cookie\r\nContent-Length: ${body.size}\r\n\r\n"
            socket.getOutputStream().write(head.toByteArray()+body)
            val buffer=ByteArrayOutputStream()
            copyBounded(socket.getInputStream(),buffer,256*1024L)
            val reply=buffer.toString("UTF-8")
            val headers=reply.substringBefore("\r\n\r\n").lines()
            val status=headers.first().split(' ').getOrNull(1)
            if (status=="401" && path!="pair") throw AuthorizationExpired()
            if (status!="200") {
                if (path=="pair") problem(if (status=="422") "请在电脑允许信任设备，或关闭长期授权" else "配对失败，请检查地址和新配对码")
                problem("电脑未接受同步，请检查书库账号或稍后重试")
            }
            if (path=="pair") {
                cookie=headers.first { it.startsWith("Set-Cookie:",true) }.substringAfter(':').trim().substringBefore(';')
                require(cookie.matches(Regex("nhs_${uri.port}=[A-F0-9]{64}")))
            }
            return JSONObject(reply.substringAfter("\r\n\r\n"))
        }
    }
}

internal class LanDevice(context:Context, scope:String, private val profile:String) {
    private val state=context.getSharedPreferences("$scope.lan",Context.MODE_PRIVATE)
    private val vault=Accounts(context,"$scope.lan.auth")
    private val slot=Profile(1,"Windows")
    val address get()=state.getString("address",null)
    private fun connect():Desktop {
        val desktop=Desktop(address ?: problem("请先配对电脑"))
        val secret=JSONObject(vault.access(slot))
        require(secret.getString("origin")==desktop.origin && secret.getString("profile")==profile)
        desktop.cookie=secret.getString("cookie")
        return desktop
    }
    fun pair(address:String,code:String,remember:Boolean):String {
        val desktop=try { Desktop(address) } catch (_:Exception) { problem("请输入电脑显示的局域网 IPv4 地址和端口") }
        desktop.post("pair",JSONObject().put("code",code.trim()).put("remember",remember))
        try {
            desktop.post("action",request(JSONArray()))
            vault.connect(slot,JSONObject().put("origin",desktop.origin).put("profile",profile).put("cookie",desktop.cookie).toString())
            state.edit().clear().putString("address",desktop.origin).apply()
        } catch (e:Exception) {
            runCatching { desktop.post("logout",JSONObject()) }
            throw e
        }
        return desktop.origin
    }

    fun forget() {
        state.edit().clear().apply()
        vault.forgetCredential(slot)
    }
    fun unpair():Boolean {
        val revoked=runCatching { connect().post("logout",JSONObject()) }.isSuccess
        forget()
        return revoked
    }

    private fun request(items:JSONArray)=JSONObject().put("op","shelfSync").put("version",1)
        .put("profile",profile).put("items",items)
    private fun point(book:Book)=JSONObject().put("page",book.page)
        .put("furthest",maxOf(book.page,book.notes.furthest).coerceAtMost(book.count))
        .put("favorite",book.notes.favorite).put("later",book.notes.later)

    suspend fun sync(books:List<Book>,save:suspend (List<Book>)->Unit):Int {
        val desktop=connect()
        var conflicts=0
        val rows=books.filter { it.online && it.count in 1..20000 && it.number.toIntOrNull() in 1..999999999 }
        val batches=rows.chunked(64).ifEmpty { listOf(emptyList()) }
        for (batch in batches) {
            currentCoroutineContext().ensureActive()
            val items=JSONArray()
            val byId=batch.associateBy { it.number.toInt() }
            for ((id,b) in byId) {
                val edition=b.exchangeEdition()
                val previous=state.getString("$id/$edition",null)?.let { JSONObject(it) }
                val value=point(b)
                val item=JSONObject().put("id",id).put("edition",edition).put("total",b.count).put("base",previous)
                if (previous==null || value.keys().asSequence().any { previous.opt(it)!=value.get(it) }) item.put("value",value)
                items.put(item)
            }
            val reply=desktop.post("action",request(items))
            require(reply.getInt("version")==1)
            val changes=reply.getJSONArray("changes")
            val updated=mutableListOf<Book>()
            val edit=state.edit()
            for (i in 0 until changes.length()) {
                val row=changes.getJSONObject(i)
                val id=row.getInt("id")
                val book=byId.getValue(id)
                val value=row.getJSONObject("value")
                val page=value.getInt("page")
                val high=value.getInt("furthest")
                require(page in 0..high && high<=book.count)
                if (row.getBoolean("conflict")) conflicts++
                val next=book.withShelfPosition(page,maxOf(high,book.notes.furthest),
                    value.getBoolean("favorite"),value.getBoolean("later"))
                if (next!=book) updated.add(next)
                edit.putString("$id/${book.exchangeEdition()}",value.toString())
            }
            currentCoroutineContext().ensureActive()
            if (updated.isNotEmpty()) save(updated)
            edit.apply()
        }
        return conflicts
    }
}
