package io.github.styxyyc.nhshelf

import okhttp3.*
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONObject
import java.io.IOException
import java.net.InetAddress
import java.net.UnknownHostException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit.SECONDS

internal class CatalogConnectionFailure(message:String,cause:IOException):IOException(message,cause)

internal fun publicAddress(raw:String):InetAddress? {
    val bytes=raw.split('.').map { part ->
        if(!part.matches(Regex("0|[1-9][0-9]{0,2}"))) return null
        part.toInt().takeIf { it<=255 } ?: return null
    }
    if(bytes.size!=4) return null
    val (a,b)=bytes
    if(a in listOf(0,10,127) || a>=224 || a==100 && b in 64..127 ||
        a==169 && b==254 || a==172 && b in 16..31 || a==192 && b in listOf(0,168) ||
        a==198 && b in 18..19) return null
    return InetAddress.getByAddress(bytes.map { it.toByte() }.toByteArray())
}

internal fun mirrorHost(value:String):String? {
    val host=value.trim().lowercase().removePrefix("https://").removeSuffix("/")
    if(!host.matches(Regex("""[a-z0-9.-]+\.[a-z]{2,63}""")) || host.length>253 ||
        host.split('.').any { it.isBlank() || it.length>63 || it.startsWith('-') || it.endsWith('-') } ||
        host=="nhentai.net" || host.endsWith(".nhentai.net")) return null
    return host.takeIf { "https://$it/".toHttpUrlOrNull()?.host==it }
}

internal fun mirrorAllowed(url:HttpUrl,method:String,key:String?):Boolean {
    if(key!=null || method!="GET" || !url.isHttps || url.port!=443) return false
    return if(url.host=="nhentai.net")
        url.encodedPath.matches(Regex("""/api/v2/(cdn|galleries(/([0-9]+|popular|tagged))?|search|tags/[a-z]+)"""))
    else url.host.matches(Regex("""[it][0-9]*\.nhentai\.net""")) &&
        url.query==null && runCatching { SiteData.path(url.encodedPath) }.isSuccess
}

internal class PublicDns(private val client:OkHttpClient):Dns {
    private val cache=ConcurrentHashMap<String,Pair<Long,List<InetAddress>>>()
    override fun lookup(hostname:String):List<InetAddress> {
        if(!hostname.matches(Regex("""([it][0-9]*\.)?nhentai\.net"""))) throw UnknownHostException()
        val now=System.nanoTime()
        return cache.compute(hostname) { _,old ->
            if(old!=null && old.first>now) return@compute old
            val request=Request.Builder().url("https://doh.pub/resolve?name=$hostname&type=A").build()
            val answers=client.newCall(request).execute().use {
                val source=it.body?.source() ?: throw UnknownHostException()
                if(it.code!=200 || source.request(16385)) throw UnknownHostException()
                runCatching { JSONObject(source.readUtf8()).optJSONArray("Answer") }.getOrNull()
                    ?: throw UnknownHostException()
            }
            var ttl=300
            val addresses=(0 until minOf(answers.length(),32)).mapNotNull {
                val row=answers.optJSONObject(it) ?: return@mapNotNull null
                if(row.optInt("type")!=1) return@mapNotNull null
                ttl=minOf(ttl,row.optInt("TTL",60).coerceAtLeast(1))
                publicAddress(row.optString("data"))
            }.distinct().take(4)
            if(addresses.isEmpty()) throw UnknownHostException()
            (now+SECONDS.toNanos(ttl.toLong())) to addresses
        }!!.second
    }
}

internal class SiteNetwork(private val smart:()->Boolean={true},private val mirror:()->String?={null},
                           system:Dns=Dns.SYSTEM,alternate:Dns?=null,private val line:()->Int={0}) {
    private val base=OkHttpClient.Builder().followRedirects(false).followSslRedirects(false)
        .retryOnConnectionFailure(false).connectTimeout(3,SECONDS).readTimeout(18,SECONDS).dns(system).build()
    private val direct=base.newBuilder().dns(alternate ?: PublicDns(base.newBuilder().callTimeout(6,SECONDS).build()))
        .connectionPool(ConnectionPool()).retryOnConnectionFailure(true).build()
    private val backup=base.newBuilder().dns(object:Dns {
        override fun lookup(hostname:String)=system.lookup(hostname).filter {
            publicAddress(it.hostAddress.orEmpty())!=null
        }.ifEmpty { throw UnknownHostException() }
    }).build()
    // Override address resolution only. Host, SNI and certificate checks stay unchanged.
    private val routes=listOf(
        listOf("104.26.4.188","213.152.165.54","213.152.165.53"),
        listOf("172.67.74.203","109.202.100.218","213.152.165.54"),
        listOf("104.26.5.188","77.247.178.1","77.247.178.1")
    ).map { ips ->
        base.newBuilder().connectionPool(ConnectionPool()).connectTimeout(2300,java.util.concurrent.TimeUnit.MILLISECONDS)
            .dns(object:Dns {
                override fun lookup(hostname:String):List<InetAddress> {
                    val slot=when {
                        hostname=="nhentai.net" -> 0
                        hostname.matches(Regex("""t[0-9]*\.nhentai\.net""")) -> 1
                        hostname.matches(Regex("""i[0-9]*\.nhentai\.net""")) -> 2
                        else -> throw UnknownHostException()
                    }
                    return listOf(checkNotNull(publicAddress(ips[slot])))
                }
            }).build()
    }
    private val compatible by lazy {
        routes.map { route ->
            route.newBuilder().connectionPool(ConnectionPool()).protocols(listOf(Protocol.HTTP_1_1))
                .connectionSpecs(listOf(ConnectionSpec.Builder(ConnectionSpec.MODERN_TLS)
                    .tlsVersions(TlsVersion.TLS_1_2).build())).callTimeout(5,SECONDS).build()
        }
    }
    private val v6=base.newBuilder().connectionPool(ConnectionPool()).dns(object:Dns {
        override fun lookup(hostname:String)=system.lookup(hostname).filter {
            it is java.net.Inet6Address && !it.isAnyLocalAddress && !it.isLinkLocalAddress &&
                !it.isLoopbackAddress && !it.isSiteLocalAddress && !it.isMulticastAddress &&
                (it.address[0].toInt() and 0xfe)!=0xfc
        }.ifEmpty { throw UnknownHostException() }
    }).connectTimeout(3,SECONDS).build()
    private val learned=ConcurrentHashMap<String,OkHttpClient>()
    private val generation=java.util.concurrent.atomic.AtomicLong()
    private val good=ConcurrentHashMap<Char,Int>()
    private val preferred=ConcurrentHashMap<String,Long>()
    fun builtInMedia(thumb:Boolean):List<String>? {
        if(!smart() || line()<0) return null
        val prefix=if(thumb) "t" else "i"
        return (1..4).map { "https://$prefix$it.nhentai.net" }
    }
    fun reset() { generation.incrementAndGet(); learned.clear(); good.clear(); preferred.clear()
        (routes+compatible+listOf(base,direct,v6)).forEach { it.connectionPool.evictAll() } }

    fun open(url:String,method:String,key:String?,api:Boolean,allowMirror:Boolean,track:(Call)->Unit={}):Response {
        val request=Request.Builder().url(url).method(method,if(method=="POST") ByteArray(0).toRequestBody() else null)
            .header("User-Agent","NHShelf/${BuildConfig.VERSION_NAME} (native Android reader)")
            .header("Accept",if(api) "application/json" else "image/*")
            .apply { if(key!=null) header("Authorization","Key $key") }.build()
        val host=request.url.host
        val useDns=smart() && host.matches(Regex("""([it][0-9]*\.)?nhentai\.net"""))
        val fast=useDns && (preferred[host] ?: Long.MIN_VALUE)>System.nanoTime()
        val fallback=when { fast->listOf(direct,base); useDns->listOf(base,direct); else->listOf(base) }
        val selected=line()
        val slot=host.first()
        val first=if(selected==0) good[slot] ?: 0 else (selected-1).coerceIn(0,1)
        val normal=if(useDns && selected>=0 && method in listOf("GET","HEAD"))
            listOf(routes[first])+routes.filterIndexed { index,_ -> index!=first }+fallback else fallback
        val publicRead=useDns && key==null && method in listOf("GET","HEAD") &&
            (api || mirrorAllowed(request.url,"GET",null))
        val initial=if(publicRead && api && selected>=0)
            normal.take(1)+compatible[(first+1)%routes.size]+normal.drop(1) else normal
        // An HTTPS DNS answer can still point at an unreachable server.
        // Keep a final independent, certificate-checked route for guest API reads.
        val options=if(publicRead && api && method=="GET") initial+compatible[first] else initial
        val epoch=generation.get()
        val group=if(api && request.url.encodedPath.substringAfterLast('/').toIntOrNull()!=null) "detail" else slot.toString()
        val auto=publicRead && selected==0 && method=="GET"
        val known=if(auto) learned[group] else null
        val clients=if(known==null) options else (listOf(known)+options).distinct()
        val attempts=mutableListOf<String>()
        var failure:IOException?=null
        for(client in clients) {
            if(failure is UnknownHostException && client===compatible[first]) continue
            var sent=false
            var stage="连接"
            val label=when(client) {
                v6 -> "IPv6"
                base -> "系统"
                direct -> "备用解析"
                in routes -> "直连${routes.indexOf(client)+1}"
                else -> "兼容"
            }
            val builder=client.newBuilder().apply { if(publicRead && client in routes) readTimeout(6,SECONDS) }.retryOnConnectionFailure(client===direct && method=="GET")
                .eventListener(object:EventListener(){
                    override fun dnsStart(call:Call,domainName:String) { stage="解析" }
                    override fun connectStart(call:Call,inetSocketAddress:java.net.InetSocketAddress,proxy:java.net.Proxy) { stage="连接" }
                    override fun secureConnectStart(call:Call) { stage="握手" }
                    override fun requestHeadersStart(call:Call) { sent=true; stage="响应" }
                }).build()
            var call=builder.newCall(request)
            try {
                val (winner,result)=if(auto && known==null && client===clients.first())
                    raceConnection(builder,v6,request) { call=it; track(it) }.let { (c,r) -> (if(c===v6) v6 else client) to r }
                else {
                    track(call)
                    client to call.execute()
                }
                stage="读取"
                if(publicRead && client!==base && client!==direct && result.code in 502..504) {
                    result.close()
                    attempts.add("$label HTTP ${result.code}")
                    failure=IOException("Upstream unavailable")
                    continue
                }
                // A valid response header does not guarantee a complete catalog body.
                if(api && method=="GET" && result.isSuccessful && result.code==200) {
                    try {
                        val source=result.body?.source() ?: throw java.io.EOFException()
                        if(source.request(6L*1024*1024+1)) problem("站点文件过大，已停止加载")
                        if(source.buffer.size==0L) throw java.io.EOFException()
                    } catch(e:Exception) {
                        result.close()
                        throw e
                    }
                }
                if(generation.get()!=epoch) return result
                if(auto && result.isSuccessful) learned[group]=winner
                if(winner in routes && result.isSuccessful) good[slot]=routes.indexOf(winner)
                if(winner===direct) preferred[host]=System.nanoTime()+SECONDS.toNanos(300)
                else preferred.remove(host)
                return result
            } catch(e:IOException) {
                if(e is ReadingError) throw e
                if((call.isCanceled() && !api) || sent && !publicRead) throw e
                if(known===client) learned.remove(group,client)
                val reason=networkReason(e)
                attempts.add("$label ${if(reason=="解析失败") reason else stage+reason}")
                failure=e
            }
        }
        if(allowMirror && mirrorAllowed(request.url,method,key)) {
            val target=mirror()?.let(::mirrorHost)
            if(target!=null) {
                val address=request.url.newBuilder().host(target).build()
                return backup.newCall(request.newBuilder().url(address).build()).also(track).execute()
            }
        }
        if(publicRead && api && attempts.isNotEmpty())
            throw CatalogConnectionFailure("目录连接失败 · ${BuildConfig.VERSION_NAME}\n"+attempts.joinToString(" · "),checkNotNull(failure))
        throw checkNotNull(failure)
    }
}
